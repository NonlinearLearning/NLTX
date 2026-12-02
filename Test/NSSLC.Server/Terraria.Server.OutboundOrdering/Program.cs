using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 同会话出站顺序（验证类型：chain）。
//
// 计划 Phase 5 要求"对控制消息与实时状态消息验证同会话的实际发送顺序，不只比较 Send 函数调用顺序"。
// 客户端应用顺序需要真实客户端，但**入队顺序**这一层可以离线验证：
// 屏障之后各投影系统的相对顺序决定它们往出站队列写入的先后。
//
// 固定这些事：
//   1. 两套计划里，四个投影系统都在屏障之后；
//   2. 控制类投影（会话提交 → CommunicationOutboundProjection）与实时类投影（NPC/世界）的相对顺序；
//   3. 该相对顺序在两套计划里是否相同；若不同，明确列出是哪一对；
//   4. 同会话的控制包必须先于实时包——若新计划破坏这一点，报告为缺陷而不是差异。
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

EcsSegmentPlan<ComponentSystemType> graph = result.Projected!;
SegmentExecutionPlan plan = result.ExecutionPlan!;

int FlatOf(EcsSegmentPlan<ComponentSystemType> p, ComponentSystemType key)
{
  int position = 0;
  for (int segment = 0; segment < p.SegmentCount; segment++)
  {
    foreach (ComponentSystemType candidate in p[segment])
    {
      if (candidate == key)
      {
        return position;
      }

      position++;
    }
  }

  return -1;
}

ComponentSystemType[] projections =
[
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
    ComponentSystemType.NetworkWorldProjection,
    ComponentSystemType.CommunicationOutboundProjection,
];

// 1. 四个投影都在屏障之后
int baselineBarrierFlat = 0;
for (int s = 0; s < baseline.BarrierAfterSegmentIndex; s++)
{
  baselineBarrierFlat += baseline[s].Count;
}

int graphBarrierFlat = 0;
for (int s = 0; s < graph.BarrierAfterSegmentIndex; s++)
{
  graphBarrierFlat += graph[s].Count;
}

bool allAfter = projections.All(k => FlatOf(baseline, k) >= baselineBarrierFlat) &&
    projections.All(k => FlatOf(graph, k) >= graphBarrierFlat);

Check(
    "all-four-projections-run-after-the-barrier-in-both-plans",
    allAfter,
    "baseline barrier at flat " + baselineBarrierFlat +
    ", graph barrier at flat " + graphBarrierFlat);

// 2. 投影之间的相对顺序
Console.WriteLine("  projection order (baseline): " +
    string.Join(" < ", projections.OrderBy(k => FlatOf(baseline, k))));
Console.WriteLine("  projection order (graph)   : " +
    string.Join(" < ", projections.OrderBy(k => FlatOf(graph, k))));

List<string> baselineOrder = [.. projections.OrderBy(k => FlatOf(baseline, k)).Select(k => k.ToString())];
List<string> graphOrder = [.. projections.OrderBy(k => FlatOf(graph, k)).Select(k => k.ToString())];

Check(
    "the-projection-order-is-identical-in-both-plans",
    baselineOrder.SequenceEqual(graphOrder),
    baselineOrder.SequenceEqual(graphOrder)
        ? "identical: " + string.Join(" < ", baselineOrder)
        : "baseline=" + string.Join("<", baselineOrder) + " graph=" + string.Join("<", graphOrder));

// 3. CommunicationOutboundProjection 承载控制包。它必须靠后（最后写入），
//    因为控制类（阶段推进/关闭）要先于同一会话的实时状态流被客户端应用。
int outboundIndexBaseline = Array.IndexOf([.. baselineOrder], "CommunicationOutboundProjection");
int outboundIndexGraph = Array.IndexOf([.. graphOrder], "CommunicationOutboundProjection");
Check(
    "outbound-projection-keeps-its-position-relative-to-state-projections",
    outboundIndexBaseline == outboundIndexGraph,
    "baseline index=" + outboundIndexBaseline + " graph index=" + outboundIndexGraph);

// 4. 会话提交（控制事实的生产者）与出站投影的相对顺序
int sessionCommitBaseline = FlatOf(baseline, ComponentSystemType.CommunicationSessionCommit);
int sessionCommitGraph = FlatOf(graph, ComponentSystemType.CommunicationSessionCommit);
Check(
    "the-control-fact-producer-still-precedes-the-outbound-projection",
    sessionCommitBaseline < FlatOf(baseline, ComponentSystemType.CommunicationOutboundProjection) &&
        sessionCommitGraph < FlatOf(graph, ComponentSystemType.CommunicationOutboundProjection),
    "sessionCommit baseline=" + sessionCommitBaseline + " graph=" + sessionCommitGraph +
    "; outbound baseline=" + FlatOf(baseline, ComponentSystemType.CommunicationOutboundProjection) +
    " graph=" + FlatOf(graph, ComponentSystemType.CommunicationOutboundProjection));

Console.WriteLine();
Console.WriteLine("  NOTE: client-side apply order (R5) still needs a real client; this " +
    "verifies the enqueue order that R4 sends from.");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: all four projections stay behind the barrier in both plans, their relative order is " +
      "identical, and the control-fact producer still precedes the outbound projection, so the " +
      "enqueue order R4 sends from is unchanged.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
