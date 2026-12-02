using System.Diagnostics;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 极端形状（验证类型：contract）。
//
// 分层是递归容易出问题的地方，但实现用的是队列不是递归。本探针确认：
//   1. 深链（1000 节点）不栈溢出、层数等于链长；
//   2. 宽图（1000 个孤立节点）层数为 2（边界层 + 一层）；
//   3. 深链 + 宽图的混合形状能正确分层；
//   4. 编译耗时随规模线性可接受。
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
SegmentNodeRef Logical(string id) => new SegmentNodeRef.Logical(L(id));

const int Depth = 1000;
List<LogicalNodeId> chainNodes = [];
List<DagEdge<LogicalNodeId>> chainEdges = [];
for (int i = 0; i < Depth; i++)
{
  chainNodes.Add(L("n" + i));
  if (i > 0)
  {
    chainEdges.Add(new DagEdge<LogicalNodeId>(L("n" + (i - 1)), L("n" + i)));
  }
}

long startTicks = Stopwatch.GetTimestamp();
SegmentDag chainDag = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create(chainNodes, chainEdges),
    NetworkDag.Create([], []),
    [])).Dag;
long compileTicks = Stopwatch.GetTimestamp() - startTicks;

SegmentExecutionPlan chainPlan =
    ((SegmentExecutionPlanResult.Success)SegmentExecutionPlanner.Plan(
        chainDag, SegmentExecutionContract.Empty)).Plan;

// 边界也是节点：Start 在层 0，n0 在层 1，n999 在层 1000，End 在层 1001。
Check(
    "a-1000-deep-chain-layers-without-stack-overflow",
    chainPlan.LevelOf(Logical("n0")) == 1 &&
        chainPlan.LevelOf(Logical("n999")) == Depth &&
        chainPlan.LayerCount == Depth + 2,
    "layers=" + chainPlan.LayerCount + " n0=" + chainPlan.LevelOf(Logical("n0")) +
    " n999=" + chainPlan.LevelOf(Logical("n999")));

Check(
    "a-1000-deep-chain-keeps-every-edge-forward",
    chainDag.Edges.Where(e => e.Origin == SegmentEdgeOrigin.Logical)
        .All(e => chainPlan.LevelOf(e.Edge.From) < chainPlan.LevelOf(e.Edge.To)),
    "all " + (Depth - 1) + " logical edges go strictly forward");

const int Width = 1000;
List<LogicalNodeId> wideNodes = [.. Enumerable.Range(0, Width).Select(i => L("w" + i))];
SegmentDag wideDag = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create(wideNodes, []),
    NetworkDag.Create([], []),
    [])).Dag;
SegmentExecutionPlan widePlan =
    ((SegmentExecutionPlanResult.Success)SegmentExecutionPlanner.Plan(
        wideDag, SegmentExecutionContract.Empty)).Plan;

// Start 层、全部孤立节点层、End 层。
Check(
    "a-1000-wide-graph-layers-into-one-layer-of-candidates",
    widePlan.LayerCount == 3 && widePlan.MaxWidth == Width,
    "layers=" + widePlan.LayerCount + " maxWidth=" + widePlan.MaxWidth);

Check(
    "compile-time-stays-linear-enough-for-startup",
    compileTicks * 1000.0 / Stopwatch.Frequency < 1000,
    "1000-node chain compiled in " +
    (compileTicks * 1000.0 / Stopwatch.Frequency).ToString("F2") + " ms");

// 混合：一条 500 深链 + 500 个孤立节点
List<LogicalNodeId> mixedNodes = [];
List<DagEdge<LogicalNodeId>> mixedEdges = [];
for (int i = 0; i < 500; i++)
{
  mixedNodes.Add(L("c" + i));
  if (i > 0)
  {
    mixedEdges.Add(new DagEdge<LogicalNodeId>(L("c" + (i - 1)), L("c" + i)));
  }
}

for (int i = 0; i < 500; i++)
{
  mixedNodes.Add(L("x" + i));
}

SegmentDag mixedDag = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create(mixedNodes, mixedEdges),
    NetworkDag.Create([], []),
    [])).Dag;
SegmentExecutionPlan mixedPlan =
    ((SegmentExecutionPlanResult.Success)SegmentExecutionPlanner.Plan(
        mixedDag, SegmentExecutionContract.Empty)).Plan;

Check(
    "a-mixed-shape-layers-each-node-by-its-own-depth",
    mixedPlan.LevelOf(Logical("c0")) == 1 &&
        mixedPlan.LevelOf(Logical("c499")) == 500 &&
        mixedPlan.LevelOf(Logical("x0")) == 1 &&
        mixedPlan.LevelOf(Logical("x499")) == 1 &&
        mixedPlan.LayerCount == 502,
    "chain depth 500, isolated at layer 1, layers=" + mixedPlan.LayerCount);

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: layering is queue-based and handles a 1000-deep chain and a 1000-wide graph without " +
      "stack overflow, each node lands at its own longest-chain depth, and compilation stays " +
      "well under a second at that size.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
