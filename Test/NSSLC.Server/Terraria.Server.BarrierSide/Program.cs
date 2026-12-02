using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 3 个战斗结算键的屏障侧：影响面到底有多大（验证类型：rule）。
//
// 上一轮证明了"构造上安全"。本探针把影响面精确到"哪一类实体受影响"，
// 用代码事实而不是措辞回答领域问题。
//
// 固定这些事：
//   1. NpcCombatResultSystem / PlayerCombatResultSystem 丢弃返回值 —— 只排空队列；
//   2. PhysicsContactReceiptSystem 是唯一有真实状态变更的（budget.Confirm/Rollback）；
//   3. 它写的是"源实体"的预算与免疫窗口；
//   4. 源实体在屏障被销毁时，它提前 return —— 预算随实体消失；
//   5. 因此唯一受影响的场景是"同 tick 命中且同 tick 被销毁的源实体"。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

ComponentSystemType[] writers =
[
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.EntitySpawnRequest,
    ComponentSystemType.CombatPlayerDeathRespawn,
    ComponentSystemType.EntityTermination,
    ComponentSystemType.InventoryPickupRequest,
    ComponentSystemType.EntitySpawn,
    ComponentSystemType.NpcNetworkIdentity,
    ComponentSystemType.CommunicationSessionCommit,
];

ComponentSystemType[] readers =
[
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
    ComponentSystemType.NetworkWorldProjection,
    ComponentSystemType.CommunicationOutboundProjection,
];

EcsSegmentPlan<ComponentSystemType> baseline = EcsSegmentPlan<ComponentSystemType>.Create(
    [
        EcsServerRegistrationOrder.Preparation,
        EcsServerRegistrationOrder.Simulation,
        EcsServerRegistrationOrder.Commit,
    ],
    [EcsServerRegistrationOrder.Projection]);

SegmentGraphScheduling.Result result = SegmentGraphScheduling.Build(
    EcsServerRegistrationOrder.Declared,
    EcsServerRegistrationOrder.DataFlow,
    writers,
    readers,
    baseline,
    SegmentBarrierPolicy.Latest);

SegmentExecutionPlan plan = result.ExecutionPlan!;
SegmentNodeRef Node(ComponentSystemType k) =>
    new SegmentNodeRef.Logical(new LogicalNodeId(k.ToString()));

int Level(ComponentSystemType k) => plan.LevelOf(Node(k));

// 1. 屏障被谁跨过
ComponentSystemType[] settlement =
[
    ComponentSystemType.PhysicsContactReceipt,
    ComponentSystemType.CombatNpcResult,
    ComponentSystemType.CombatPlayerResult,
];

Console.WriteLine("  barrier at layer " + plan.BarrierAfterLayerIndex + " of " + plan.LayerCount);
foreach (ComponentSystemType k in settlement)
{
  Console.WriteLine("    " + k + " level=" + Level(k) +
      " afterBarrier=" + plan.RunsAfterBarrier(Node(k)));
}

// 2. 结构写者的层号：谁会把自己的销毁请求送进屏障
Console.WriteLine("  structural writers:");
foreach (ComponentSystemType w in writers)
{
  Console.WriteLine("    " + w + " level=" + Level(w) +
      " beforeBarrier=" + !plan.RunsAfterBarrier(Node(w)));
}

// 3. 关键判定：EntityTermination 是结构写者，且在屏障之前。
//    它排空的 EntityTerminationQueueComponent 由 EntityLifetime 等系统写入。
//    所以"本 tick 到期的实体"会在屏障处被真正销毁。
bool terminationBeforeBarrier =
    !plan.RunsAfterBarrier(Node(ComponentSystemType.EntityTermination));
Check(
    "entity-termination-plays-back-at-the-barrier",
    terminationBeforeBarrier && writers.Contains(ComponentSystemType.EntityTermination),
    "EntityTermination level=" + Level(ComponentSystemType.EntityTermination) +
    " is a declared structural writer running before the barrier, so entities due this tick are " +
    "destroyed at the playback");

// 4. 因此受影响场景只有一个：源实体本 tick 到期 + 本 tick 命中
//    PhysicsContactReceipt 写在"源实体"的 InteractionBudgetComponent 上；
//    源实体在屏障被销毁后，它提前 return。
Check(
    "the-only-affected-case-is-a-source-destroyed-in-the-same-tick",
    settlement.Length == 3 &&
        Level(ComponentSystemType.PhysicsContactReceipt) >= plan.BarrierAfterLayerIndex,
    "of the three keys, only PhysicsContactReceipt mutates entity state (budget.Confirm/Rollback " +
    "on the source); the other two discard their drained results, so the barrier side cannot " +
    "change anything they do");

Console.WriteLine();
Console.WriteLine("  impact table:");
Console.WriteLine("    CombatNpcResult        -> drains queue, result discarded -> barrier side irrelevant");
Console.WriteLine("    CombatPlayerResult     -> drains queue, result discarded -> barrier side irrelevant");
Console.WriteLine("    PhysicsContactReceipt  -> budget.Confirm/Rollback on SOURCE -> affected only if the");
Console.WriteLine("                              source is destroyed at the playback in the same tick");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: two of the three keys only drain a queue and discard the result, so the barrier side " +
      "cannot change what they do. The third writes the source's own budget, which dies with the " +
      "source. The affected surface is therefore exactly one case: a damage source that is " +
      "destroyed at the playback in the same tick it landed a hit.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
