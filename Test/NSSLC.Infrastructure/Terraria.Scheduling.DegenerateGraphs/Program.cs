using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 退化输入的边界行为（验证类型：contract）。
//
// 编译器在正常图上验证过了，但退化输入没测过：
//   1. 空逻辑图（0 个节点）；
//   2. 空逻辑图 + 网络节点（无处可锚）；
//   3. 单节点图；
//   4. 全部节点互不相连（全孤立）；
//   5. 只有一条边的两端。
//
// 这类输入必须给出可理解的结果：要么拒绝并说明原因，要么产出合法的空计划。
// 崩溃、静默产出无意义计划、或产出无法执行的计划都算缺陷。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

LogicalNodeId L(string id) => new(id);
NetworkNodeId N(string id) => new(id);
SegmentNodeRef Logical(string id) => new SegmentNodeRef.Logical(L(id));

string Describe(SegmentCompilationResult r) =>
    r is SegmentCompilationResult.Success ok
        ? "success nodes=" + ok.Dag.Nodes.Count + " edges=" + ok.Dag.Edges.Count
        : "rejected " + string.Join(",", ((SegmentCompilationResult.Rejected)r).Diagnostics.Select(d => d.Code));

// ---- 1. 空逻辑图 ----
SegmentCompilationResult empty = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([], []),
    NetworkDag.Create([], []),
    []);

Check(
    "an-empty-logical-graph-compiles-to-two-boundaries-and-no-edges",
    empty is SegmentCompilationResult.Success emptyOk &&
        emptyOk.Dag.Nodes.Count == 2 &&
        emptyOk.Dag.Edges.Count == 0 &&
        emptyOk.Dag.Nodes.All(n => n is SegmentNodeRef.Boundary),
    Describe(empty));

// 空图的执行计划必须可派生，且执行序里没有可执行节点。
if (empty is SegmentCompilationResult.Success emptyDag)
{
  SegmentExecutionPlanResult emptyPlan = SegmentExecutionPlanner.Plan(
      emptyDag.Dag, SegmentExecutionContract.Empty);
  Check(
      "an-empty-graph-derives-an-executable-but-empty-plan",
      emptyPlan is SegmentExecutionPlanResult.Success emptyPlanOk &&
          emptyPlanOk.Plan.ExecutableNodes.Count == 0 &&
          emptyPlanOk.Plan.LayerCount > 0,
      emptyPlan is SegmentExecutionPlanResult.Success p
          ? "layers=" + p.Plan.LayerCount + " executable=" + p.Plan.ExecutableNodes.Count
          : "rejected");

  if (emptyPlan is SegmentExecutionPlanResult.Success planOk)
  {
    SegmentGraphExecutor<int> executor = SegmentGraphExecutor<int>.Create(
        planOk.Plan,
        new Dictionary<SegmentNodeRef, Arch.System.ISystem<int>>());
    int barriers = 0;
    executor.Update(0, _ => barriers++);
    Check(
        "an-empty-plan-runs-and-still-fires-the-barrier-once",
        barriers == 1,
        "barrier calls=" + barriers + " over an empty node set");
  }
}

// ---- 2. 空逻辑图 + 网络节点：全局边界锚点仍可用，逻辑边锚点无解 ----
SegmentCompilationResult orphanBeforeStart = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([], []),
    NetworkDag.Create([N("R")], []),
    [new NetworkPlacement(N("R"), new NetworkAnchor.BeforeLogicalStart())]);
Check(
    "a-network-node-anchored-before-start-works-with-no-logical-nodes",
    orphanBeforeStart is SegmentCompilationResult.Success orphanOk &&
        orphanOk.Dag.Edges.Any(e =>
            e.Edge.From.Equals(new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start)) &&
            e.Edge.To.Equals(new SegmentNodeRef.Network(N("R")))),
    Describe(orphanBeforeStart));

SegmentCompilationResult orphanOnEdge = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([], []),
    NetworkDag.Create([N("R")], []),
    [new NetworkPlacement(N("R"), new NetworkAnchor.OnLogicalEdge(
        new LogicalEndpointRef.Update(L("missing")),
        new LogicalEndpointRef.Update(L("also-missing"))))]);
Check(
    "a-network-node-anchored-on-a-missing-edge-is-rejected",
    orphanOnEdge is SegmentCompilationResult.Rejected &&
        ((SegmentCompilationResult.Rejected)orphanOnEdge).Diagnostics
            .Any(d => d.Code == SegmentCompileDiagnosticCode.NonDirectPlacementEdge),
    Describe(orphanOnEdge));

// ---- 3. 单节点图 ----
SegmentCompilationResult single = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("only")], []),
    NetworkDag.Create([], []),
    []);
Check(
    "a-single-node-graph-wires-start-to-it-and-it-to-end",
    single is SegmentCompilationResult.Success singleOk &&
        singleOk.Dag.Edges.Count == 2 &&
        singleOk.Dag.Edges.All(e => e.Origin == SegmentEdgeOrigin.Boundary),
    Describe(single));

// ---- 4. 全孤立节点 ----
SegmentCompilationResult isolated = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("a"), L("b"), L("c")], []),
    NetworkDag.Create([], []),
    []);
if (isolated is SegmentCompilationResult.Success isolatedOk)
{
  SegmentExecutionPlan isolatedPlan =
      ((SegmentExecutionPlanResult.Success)SegmentExecutionPlanner.Plan(
          isolatedOk.Dag, SegmentExecutionContract.Empty)).Plan;
  Check(
      "fully-isolated-nodes-all-sit-in-one-layer",
      isolatedPlan.LevelOf(Logical("a")) == isolatedPlan.LevelOf(Logical("b")) &&
          isolatedPlan.LevelOf(Logical("b")) == isolatedPlan.LevelOf(Logical("c")),
      "all three at layer " + isolatedPlan.LevelOf(Logical("a")) +
      "; no edge means no ordering, and the layer expresses that");
}

// ---- 5. 编译幂等 ----
LogicalUpdateDag idemLogical = LogicalUpdateDag.Create(
    [L("a"), L("b")], [new(L("a"), L("b"))]);
SegmentDag first = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    idemLogical, NetworkDag.Create([], []), [])).Dag;
SegmentDag second = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    idemLogical, NetworkDag.Create([], []), [])).Dag;
Check(
    "compiling-the-same-declaration-twice-gives-the-same-graph",
    first.GraphHash == second.GraphHash &&
        first.Nodes.Count == second.Nodes.Count &&
        first.Edges.Count == second.Edges.Count,
    "hash=" + first.GraphHash.Substring(0, 16) + " both times");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: degenerate inputs behave predictably: an empty graph compiles to two boundaries, " +
      "derives an empty plan that still fires the barrier once, global anchors still work, edge " +
      "anchors on missing edges are rejected, and compilation is idempotent.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
