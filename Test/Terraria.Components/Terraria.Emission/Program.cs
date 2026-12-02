using System.Numerics;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Emission;
using Terraria.Share.Entities;
using Terraria.Share.Items;
using Terraria.Share.Player;
using Terraria.Share.Relationships;

// 验证类型：chain。固定六件事：
//   1. 只有 Applied 的物品使用事实才产生发射意图，被拒的事实一条都不产生。
//   2. 发射意图的三个字段（发射者、内容 id、绝对世界坐标）与原链路一致：
//      坐标 = 持有者位置 + 内容声明的出生偏移。
//   3. 每条事实都留下一条可观测路由结果，缺使用定义 / 无射击配置 / 持有者不可用各自可辨。
//   4. 队列按 tick 排空，跨 tick 的请求不会被排空方取走。
//   5. 通用 Emission 系统不依赖投射物域类型，只产出发射意图。
//   6. 排空接缝用只读内容端口把意图翻成通用 EntitySpawnRequest：定义、归属、坐标、阵营、
//      tick、归因逐项落地；内容缺失与发射者失效各自可辨且不入队。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

using ArchWorld world = ArchWorld.Create();
_ = world.Create(new PlayerItemUseFactQueueComponent());
_ = world.Create(new EmissionQueueComponent());

ItemUseCatalog itemUses = new();
itemUses.Register(new ItemUse(
    ItemId.CopperBow, UseTime: 25, UseAnimation: 25, AutoReuse: false, Channel: false,
    UseAmmo: ItemId.WoodenArrow, ConsumeAmmo: true, ManaCost: 0)
{
  Shoot = new ItemShootProfile("probe.arrow", new Vector2(6f, 0f), new Vector2(4f, -8f)),
});
itemUses.Register(new ItemUse(
    ItemId.Torch, UseTime: 15, UseAnimation: 15, AutoReuse: true, Channel: false,
    UseAmmo: ItemId.None, ConsumeAmmo: false, ManaCost: 0));
// 内容侧漏项：射击配置指向不存在的使用定义，由 UseUnknown 暴露。
itemUses.Seal();

EntityRuntimeRegistry registry = new(worldScope: 1);
EntityRuntimeHandle ownerHandle = registry.Allocate(EntityUuid.Create());
ArchEntity owner = world.Create();
registry.Register(ownerHandle, owner);
world.Add(owner, new LocationComponent(new Vector2(100f, 200f)));

// 只有位置、没有登记句柄的持有者：用来验证 OwnerUnavailable。
EntityRuntimeHandle unregisteredOwner = registry.Allocate(EntityUuid.Create());

ItemUseEmissionSystem emission = new(world, registry, itemUses);
PlayerItemUseFactQueueComponent facts = PlayerItemUseFactQueue.Require(world);
EmissionQueueComponent queue = EmissionQueue.Require(world);

ItemUseEmissionResult Run(
    long tick,
    EntityRuntimeHandle player,
    ItemId itemId,
    PlayerItemUseOutcomeKind outcome)
{
  facts.Enqueue(new PlayerItemUseFact(
      player, Slot: 0, itemId, AmmoItemId: ItemId.WoodenArrow, tick,
      Continuous: false, outcome));
  emission.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  return emission.Results.Count == 1 ? emission.Results[0] : default;
}

// --- 1. Applied → 一条发射意图，字段与原链路一致 ---
ItemUseEmissionResult applied = Run(10, ownerHandle, ItemId.CopperBow, PlayerItemUseOutcomeKind.Applied);
Check(
    "applied-emits-enqueued",
    applied.Status == ItemUseEmissionStatus.Enqueued &&
        applied.Owner == ownerHandle &&
        applied.ItemId == ItemId.CopperBow,
    $"status={applied.Status} owner={applied.Owner.Id} item={applied.ItemId}");
Check("applied-enqueues-exactly-one", queue.Count == 1, $"count={queue.Count}");

IReadOnlyList<EmissionRequest> drained = queue.Drain(10);
Check("emission-request-emitter", drained.Count == 1 && drained[0].Emitter == ownerHandle,
    drained.Count == 1 ? $"emitter={drained[0].Emitter.Id}" : "none");
Check("emission-request-content-id", drained.Count == 1 && drained[0].ContentId == "probe.arrow",
    drained.Count == 1 ? drained[0].ContentId : "none");
Check(
    "emission-origin-is-owner-position-plus-offset",
    drained.Count == 1 && drained[0].Origin == new Vector2(104f, 192f),
    drained.Count == 1 ? drained[0].Origin.ToString() : "none");

// --- 2. 被拒的事实不产生发射意图 ---
foreach (PlayerItemUseOutcomeKind rejected in new[]
{
  PlayerItemUseOutcomeKind.NotReady,
  PlayerItemUseOutcomeKind.MissingAmmo,
  PlayerItemUseOutcomeKind.NotHeld,
  PlayerItemUseOutcomeKind.UnknownItem,
})
{
  _ = Run(11, ownerHandle, ItemId.CopperBow, rejected);
  Check($"rejected-{rejected}-emits-nothing", queue.Count == 0 && emission.Results.Count == 0,
      $"count={queue.Count} results={emission.Results.Count}");
}

// --- 3. 失败分支各自可辨 ---
ItemUseEmissionResult noShoot = Run(12, ownerHandle, ItemId.Torch, PlayerItemUseOutcomeKind.Applied);
Check("no-shoot-profile", noShoot.Status == ItemUseEmissionStatus.NoShootProfile,
    $"status={noShoot.Status}");
Check("no-shoot-profile-emits-nothing", queue.Count == 0, $"count={queue.Count}");

ItemUseEmissionResult unknownUse = Run(13, ownerHandle, ItemId.Gel, PlayerItemUseOutcomeKind.Applied);
Check("use-unknown", unknownUse.Status == ItemUseEmissionStatus.UseUnknown,
    $"status={unknownUse.Status}");

ItemUseEmissionResult ownerMissing = Run(14, unregisteredOwner, ItemId.CopperBow,
    PlayerItemUseOutcomeKind.Applied);
Check("owner-unavailable", ownerMissing.Status == ItemUseEmissionStatus.OwnerUnavailable,
    $"status={ownerMissing.Status}");
Check("owner-unavailable-emits-nothing", queue.Count == 0, $"count={queue.Count}");

// --- 4. tick 语义：跨 tick 请求不被排空 ---
_ = Run(20, ownerHandle, ItemId.CopperBow, PlayerItemUseOutcomeKind.Applied);
Check("queued-for-current-tick", queue.Count == 1, $"count={queue.Count}");
Check("stale-tick-drains-nothing", queue.Drain(21).Count == 0, "drain(21)");
Check("current-tick-drains-one", queue.Drain(20).Count == 1, "drain(20)");

// --- 5. 排空接缝：通用处理器把意图翻成生成请求，不认识任何内容族 ---
// 内容 id → 定义 id 只经过只读端口；生成 owner 的职责（装配、句柄、deferred）不在这里。
_ = world.Create(new EntitySpawnQueueComponent());
EmissionContent content = new();
content.Register("probe.arrow", new EntityId("probe/arrow"));
content.Register("probe.ghost", new EntityId("probe/ghost"));

EmissionSpawnProcessor processor = new(world, content, registry, registry);
EmissionDrainSystem<EmissionDrainResult> drain = new(world, processor);
EntitySpawnQueueComponent spawns = EntitySpawnQueue.Require(world);

long drainTick = 30;
_ = Run(drainTick, ownerHandle, ItemId.CopperBow, PlayerItemUseOutcomeKind.Applied);
drain.Update(new EcsServerTickContext(world, drainTick, 1f / 60f));
Check(
    "drain-enqueues-one-spawn-request",
    drain.Results.Count == 1 &&
        drain.Results[0].Status == EmissionDrainStatus.Enqueued &&
        drain.Results[0].ContentId == "probe.arrow" &&
        spawns.Count == 1,
    $"status={(drain.Results.Count == 1 ? drain.Results[0].Status.ToString() : "none")} queue={spawns.Count}");

IReadOnlyList<EntitySpawnRequest> queued = spawns.Drain(drainTick);
Check(
    "drain-spawn-request-is-generic-and-complete",
    queued.Count == 1 &&
        queued[0].Definition == new EntityId("probe/arrow") &&
        queued[0].Owner == ownerHandle &&
        queued[0].Origin == new Vector2(104f, 192f) &&
        queued[0].Tick == drainTick &&
        queued[0].Faction == Faction.Neutral &&
        queued[0].Source.SourceKind == "emission" &&
        queued[0].Source.SourceId == "probe.arrow",
    queued.Count == 1
        ? $"definition={queued[0].Definition} owner={queued[0].Owner.Id} origin={queued[0].Origin} " +
          $"tick={queued[0].Tick} faction={queued[0].Faction} source={queued[0].Source.SourceKind}"
        : "none");

// 阵营跟随发射者：敌对发射者产出的实例是 Hostile，不是默认值。
EntityRuntimeHandle hostileOwner = registry.Allocate(EntityUuid.Create());
ArchEntity hostile = world.Create();
registry.Register(hostileOwner, hostile);
world.Add(hostile, new LocationComponent(new Vector2(0f, 0f)));
world.Add(hostile, new EntityFactionComponent(Faction.Hostile));
EmissionQueue.Enqueue(
    world,
    new EmissionRequest(hostileOwner, "probe.ghost", new Vector2(1f, 2f)),
    drainTick + 1);
drain.Update(new EcsServerTickContext(world, drainTick + 1, 1f / 60f));
IReadOnlyList<EntitySpawnRequest> hostileQueued = spawns.Drain(drainTick + 1);
Check(
    "drain-faction-follows-emitter",
    hostileQueued.Count == 1 && hostileQueued[0].Faction == Faction.Hostile,
    hostileQueued.Count == 1 ? $"faction={hostileQueued[0].Faction}" : "none");

// 内容 id 未登记：逐条记 DefinitionUnknown，且不入队。
EmissionQueue.Enqueue(
    world,
    new EmissionRequest(ownerHandle, "probe.missing", Vector2.Zero),
    drainTick + 2);
drain.Update(new EcsServerTickContext(world, drainTick + 2, 1f / 60f));
Check(
    "drain-definition-unknown",
    drain.Results.Count == 1 &&
        drain.Results[0].Status == EmissionDrainStatus.DefinitionUnknown &&
        spawns.Count == 0,
    $"status={(drain.Results.Count == 1 ? drain.Results[0].Status.ToString() : "none")} queue={spawns.Count}");

// 发射者已销毁 / 从未登记：逐条记 EmitterUnavailable，不猜归属。
EmissionQueue.Enqueue(
    world,
    new EmissionRequest(unregisteredOwner, "probe.arrow", Vector2.Zero),
    drainTick + 3);
drain.Update(new EcsServerTickContext(world, drainTick + 3, 1f / 60f));
Check(
    "drain-emitter-unavailable",
    drain.Results.Count == 1 &&
        drain.Results[0].Status == EmissionDrainStatus.EmitterUnavailable &&
        spawns.Count == 0,
    $"status={(drain.Results.Count == 1 ? drain.Results[0].Status.ToString() : "none")} queue={spawns.Count}");

// 跨 tick 不清账：排空方晚一 tick 跑，队列返回空而不是把请求算到新 tick 上。
EmissionQueue.Enqueue(
    world,
    new EmissionRequest(ownerHandle, "probe.arrow", new Vector2(3f, 4f)),
    drainTick + 4);
drain.Update(new EcsServerTickContext(world, drainTick + 5, 1f / 60f));
Check(
    "drain-wrong-tick-yields-nothing",
    drain.Results.Count == 0 && spawns.Count == 0,
    $"results={drain.Results.Count} queue={spawns.Count}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: item-use facts become generic emission intents with per-fact routing results and tick-scoped draining.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

/// <summary>只读内容端口的最小实现：内容 id 文本 → 实体定义 id。</summary>
sealed class EmissionContent : IEmissionContentResolver
{
  private readonly Dictionary<string, EntityId> _definitions = [];

  public void Register(string contentId, EntityId definition)
  {
    _definitions[contentId] = definition;
  }

  public bool TryResolve(string contentId, out EntityId definition)
  {
    return _definitions.TryGetValue(contentId, out definition);
  }
}
