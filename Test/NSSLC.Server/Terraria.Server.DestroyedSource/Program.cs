using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;

// 唯一受屏障侧影响场景的实测（验证类型：chain）。
//
// 影响面已缩到"同 tick 命中且同 tick 被销毁的源实体"。本探针真的构造它，
// 验证 PhysicsContactReceiptSystem 在源实体消失时的行为：
//
//   1. 源实体被销毁后，Settle 提前 return，不抛异常；
//   2. 不把"找不到源"记成 UnknownSettlements —— 那是"回执链路丢东西"的信号，
//      不该被正常的实体销毁污染；
//   3. 因此屏障把该键放到销毁之后，不会产生假告警。
//
// 注意：这里只依赖公开 API。CombatDamageResultQueue 是 internal，所以通过 world 上的
// 单例组件直接投递结果，而不是走它的 Require 入口。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

using ArchWorld world = ArchWorld.Create();

EntityRuntimeRegistry registry = new(worldScope: 1);
EntityRuntimeHandle sourceHandle = registry.Allocate(EntityUuid.Create());
ArchEntity source = world.Create();
registry.Register(sourceHandle, source);
world.Add(source, new InteractionBudgetComponent(remaining: 3));

// 结果队列挂在独立的世界级单例实体上，不是源实体上 —— 源被销毁时队列必须还在。
ArchEntity queueEntity = world.Create(new CombatDamageResultQueueComponent());
CombatDamageResultQueueComponent results = world.Get<CombatDamageResultQueueComponent>(queueEntity);
results.BeginResultTick(10);
results.Publish(
    new DamageRequest(
        sourceHandle,
        target: registry.Allocate(EntityUuid.Create()),
        payload: default,
        expectedTargetLife: new LifeComponent(100, 100),
        tick: 10,
        cause: DamageCause.Projectile,
        requestId: 1),
    DamageProcessResult.Rejected(DamageRejectionReason.TargetImmune));

int beforeCount = results.Count;

// 模拟"屏障已播放，源实体被销毁"
world.Destroy(source);
bool aliveAfterDestroy = world.IsAlive(source);

PhysicsContactReceiptSystem receipt = new(world, registry, registry);
bool threw = false;
try
{
  receipt.Update(new EcsServerTickContext(world, 10, 1f / 60f));
}
catch (Exception exception)
{
  threw = true;
  Console.WriteLine("  threw: " + exception.GetType().Name + ": " + exception.Message);
}

Check(
    "a-destroyed-source-does-not-throw",
    !threw && !aliveAfterDestroy,
    "source destroyed before the receipt ran; Update completed without an exception");

Check(
    "a-destroyed-source-is-not-counted-as-an-unknown-settlement",
    receipt.UnknownSettlements == 0,
    "UnknownSettlements=" + receipt.UnknownSettlements +
    "; a normal entity destruction must not look like a lost receipt chain");

Check(
    "the-receipt-does-not-confirm-or-roll-back-anything-for-a-gone-source",
    receipt.Confirmed == 0 && receipt.RolledBack == 0,
    "confirmed=" + receipt.Confirmed + " rolledBack=" + receipt.RolledBack);

Console.WriteLine();
Console.WriteLine("  source alive after destroy: " + aliveAfterDestroy);
Console.WriteLine("  queue before=" + beforeCount + " after=" + results.Count);
Console.WriteLine("  unknown=" + receipt.UnknownSettlements +
    " confirmed=" + receipt.Confirmed + " rolledBack=" + receipt.RolledBack +
    " exhausted=" + receipt.Exhausted);

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: when the damage source is destroyed at the playback before the receipt runs, the " +
      "receipt returns early, throws nothing, settles nothing, and does not pollute the " +
      "unknown-settlement counter that exists to detect a broken receipt chain.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
