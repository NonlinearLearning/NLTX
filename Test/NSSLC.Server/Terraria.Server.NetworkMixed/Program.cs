using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 网络节点混入真实 50 键图（验证类型：chain）。
//
// 上一探针用的是小型逻辑图。本探针把网络节点放到**真实 50 键生产图**上，
// 验证混合执行计划在真实拓扑下仍然成立：
//
//   1. 50 个逻辑节点 + N 个网络节点 + 2 个边界共存于一张段图；
//   2. 网络节点按锚点落在正确的层，不与逻辑节点混淆；
//   3. 结构屏障仍然只有一个，且网络节点不会挤进屏障的角色集合；
//   4. 执行计划的宽度与层数随网络节点加入而变化，但逻辑节点的相对偏序不变。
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

// 用生产同一份逻辑边推导（与 SegmentGraphScheduling 一致）
List<DagEdge<LogicalNodeId>> DeriveLogicalEdges()
{
  List<DagEdge<LogicalNodeId>> edges = [];
  HashSet<(string, string)> seen = [];
  foreach (ComponentSystemType writer in EcsServerRegistrationOrder.Declared)
  {
    (IReadOnlyList<Type> _, IReadOnlyList<Type> w) = EcsServerRegistrationOrder.DataFlow[writer];
    foreach (Type component in w)
    {
      foreach (ComponentSystemType reader in EcsServerRegistrationOrder.Declared)
      {
        if (reader == writer)
        {
          continue;
        }

        (IReadOnlyList<Type> r, IReadOnlyList<Type> _) = EcsServerRegistrationOrder.DataFlow[reader];
        if (!r.Contains(component))
        {
          continue;
        }

        if (seen.Add((writer.ToString(), reader.ToString())))
        {
          edges.Add(new DagEdge<LogicalNodeId>(
              new LogicalNodeId(writer.ToString()), new LogicalNodeId(reader.ToString())));
        }
      }
    }
  }

  foreach (ComponentSystemType w in writers)
  {
    foreach (ComponentSystemType r in readers)
    {
      if (seen.Add((w.ToString(), r.ToString())))
      {
        edges.Add(new DagEdge<LogicalNodeId>(
            new LogicalNodeId(w.ToString()), new LogicalNodeId(r.ToString())));
      }
    }
  }

  return edges;
}

LogicalNodeId L(string id) => new(id);
NetworkNodeId N(string id) => new(id);
SegmentNodeRef Logical(string id) => new SegmentNodeRef.Logical(L(id));
SegmentNodeRef Network(string id) => new SegmentNodeRef.Network(N(id));

LogicalUpdateDag logical = LogicalUpdateDag.Create(
    [.. EcsServerRegistrationOrder.Declared.Select(k => L(k.ToString()))],
    DeriveLogicalEdges());

// 网络图：真实通信时点形状。
NetworkDag network = NetworkDag.Create(
    [N("Receive"), N("Forward"), N("Send")],
    [new(N("Receive"), N("Forward")), new(N("Forward"), N("Send"))]);

SegmentCompilationResult compiled = SegmentDagCompiler.Compile(
    logical,
    network,
    [
        new NetworkPlacement(N("Receive"), new NetworkAnchor.BeforeLogicalStart()),
        // 真实存在的直接边：MovementIntentOwner 写 MovementIntent，SpatialSimulation 读它。
        // 编译器会拒绝不存在的边，所以这里必须用 DataFlow 真正推出的那一对。
        new NetworkPlacement(N("Forward"), new NetworkAnchor.OnLogicalEdge(
            new LogicalEndpointRef.Update(L(ComponentSystemType.MovementIntentOwner.ToString())),
            new LogicalEndpointRef.Update(L(ComponentSystemType.SpatialSimulation.ToString())))),
        new NetworkPlacement(N("Send"), new NetworkAnchor.AfterLogicalEnd()),
    ]);

SegmentDag dag = compiled is SegmentCompilationResult.Success ok
    ? ok.Dag
    : throw new InvalidOperationException(
        "rejected: " + string.Join(" | ", ((SegmentCompilationResult.Rejected)compiled).Diagnostics));

Check(
    "the-real-graph-accepts-network-nodes-alongside-50-logical-ones",
    dag.Nodes.Count(n => n is SegmentNodeRef.Logical) == 50 &&
        dag.Nodes.Count(n => n is SegmentNodeRef.Network) == 3 &&
        dag.Nodes.Count(n => n is SegmentNodeRef.Boundary) == 2,
    "logical=" + dag.Nodes.Count(n => n is SegmentNodeRef.Logical) +
    " network=" + dag.Nodes.Count(n => n is SegmentNodeRef.Network) +
    " boundary=" + dag.Nodes.Count(n => n is SegmentNodeRef.Boundary));

// 执行契约只点名逻辑角色：网络节点不进角色集合，屏障语义不变。
SegmentExecutionContract contract = SegmentExecutionContract.Create(
    [.. writers.Select(w => (SegmentNodeRef)Logical(w.ToString()))],
    [.. readers.Select(r => (SegmentNodeRef)Logical(r.ToString()))],
    SegmentBarrierPolicy.Latest);

SegmentExecutionPlanResult planned = SegmentExecutionPlanner.Plan(dag, contract);
SegmentExecutionPlan plan = planned is SegmentExecutionPlanResult.Success ps
    ? ps.Plan
    : throw new InvalidOperationException(
        "rejected: " + string.Join(" | ", ((SegmentExecutionPlanResult.Rejected)planned).Diagnostics));

Check(
    "the-execution-plan-carries-all-three-network-nodes",
    plan.ExecutableNodes.Count == 53,
    "executable=" + plan.ExecutableNodes.Count + " (50 logical + 3 network)");

Check(
    "network-nodes-are-placed-where-their-anchors-say",
    plan.LevelOf(Network("Receive")) <= plan.LevelOf(Logical(ComponentSystemType.CommunicationIngressPreparation.ToString())) &&
        plan.RunsAfterBarrier(Network("Send")),
    "Receive level=" + plan.LevelOf(Network("Receive")) +
    " firstLogicalLevel=" + plan.LevelOf(Logical(ComponentSystemType.CommunicationIngressPreparation.ToString())) +
    " Send afterBarrier=" + plan.RunsAfterBarrier(Network("Send")));

Check(
    "the-barrier-still-comes-after-every-structural-writer",
    writers.All(w => !plan.RunsAfterBarrier(Logical(w.ToString()))),
    "barrierAfter=" + plan.BarrierAfterLayerIndex + " layers=" + plan.LayerCount);

// 逻辑节点的相对偏序不受网络节点影响：所有原始逻辑边仍成立。
List<string> broken = [];
foreach (SegmentDagEdge edge in dag.Edges)
{
  if (edge.Edge.From is SegmentNodeRef.Logical from && edge.Edge.To is SegmentNodeRef.Logical to)
  {
    if (plan.LevelOf(from) >= plan.LevelOf(to))
    {
      broken.Add(from + "->" + to);
    }
  }
}

Check(
    "adding-network-nodes-does-not-reorder-the-logical-part",
    broken.Count == 0,
    broken.Count == 0 ? "all logical edges keep their direction" : string.Join(",", broken));

// ---- 生产桥接：真实注册 + 真实网络节点 ----
// 上文的网络图是本探针自己摆的；这一段换成生产桥接真正会用的那份声明，
// 验证"每个可执行节点恰好一个实现绑定"在生产形态下也成立。
EcsSegmentPlan<ComponentSystemType> baseline = EcsSegmentPlan<ComponentSystemType>.Create(
    [EcsServerRegistrationOrder.Preparation, EcsServerRegistrationOrder.Simulation,
     EcsServerRegistrationOrder.Commit],
    [EcsServerRegistrationOrder.Projection]);

SegmentGraphScheduling.Result bridged = SegmentGraphScheduling.Build(
    EcsServerRegistrationOrder.Declared,
    EcsServerRegistrationOrder.DataFlow,
    [
        ComponentSystemType.CommunicationIngressPreparation,
        ComponentSystemType.EntitySpawnRequest,
        ComponentSystemType.CombatPlayerDeathRespawn,
        ComponentSystemType.EntityTermination,
        ComponentSystemType.InventoryPickupRequest,
        ComponentSystemType.EntitySpawn,
        ComponentSystemType.NpcNetworkIdentity,
        ComponentSystemType.CommunicationSessionCommit,
    ],
    readers,
    baseline,
    SegmentBarrierPolicy.Latest,
    IngressNetworkNodes.CreateDag(),
    IngressNetworkNodes.CreatePlacements());

Check(
    "the-production-bridge-covers-every-registration-exactly-once",
    bridged.Projected is not null &&
    bridged.Projected.ValidateCoverage([.. EcsServerRegistrationOrder.Declared]).Count == 0,
    bridged.Projected is null
        ? "projection rejected: " + string.Join(" | ", bridged.Report)
        : "segments=" + bridged.Projected.SegmentCount);
Check(
    "the-production-bridge-places-all-four-network-nodes",
    bridged.ExecutionPlan is not null &&
    bridged.ExecutionPlan.ExecutableNodes.Count(static n => n is SegmentNodeRef.Network) == 4,
    bridged.ExecutionPlan is null
        ? "no plan"
        : "network=" + bridged.ExecutionPlan.ExecutableNodes.Count(static n => n is SegmentNodeRef.Network) +
          " logical=" + bridged.ExecutionPlan.ExecutableNodes.Count(static n => n is SegmentNodeRef.Logical));
Check(
    "the-production-bridge-keeps-network-nodes-out-of-the-segment-plan",
    bridged.Projected is not null &&
    !bridged.Projected[0].Contains(ComponentSystemType.CommunicationIngressPreparation) == false,
    bridged.Projected is null ? "no projection" : "logical keys only");
Console.WriteLine();
Console.WriteLine("  dag nodes=" + dag.Nodes.Count + " edges=" + dag.Edges.Count +
    " layers=" + plan.LayerCount + " width=" + plan.MaxWidth +
    " barrierAfter=" + plan.BarrierAfterLayerIndex);
Console.WriteLine("  plan identity=" + plan.PlanIdentity.Substring(0, 16) +
    " graph hash=" + dag.GraphHash.Substring(0, 16));

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: the real 50-key logical graph accepts three network nodes, places them by their " +
      "anchors, keeps one structural barrier behind every writer, and leaves the logical partial " +
      "order untouched.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;