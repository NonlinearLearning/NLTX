using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 设计 §11 验收场景 10：单一结构屏障约束与统一段 DAG 的边关系冲突时拒绝，不添加第二播放点。
//
// 屏障有两条硬约束：结构写者严格在前，新实体读者在后。当图本身让某个读者必然早于某个写者时，
// 没有任何单一屏障位能同时满足两者。正确反应是拒绝，不是加第二个播放点、不是移动业务边。
//
// 固定这些事：
//   1. 读者在图上必然早于写者时，规划器拒绝并给出 BarrierContradiction；
//   2. 拒绝结果里没有任何可执行计划（不给调用方半个方案）；
//   3. 屏障位候选区间为空 —— 不是"选了个次优位置"；
//   4. 若把业务边方向改对（写者在前），同一角色声明就被接受：证明拒绝来自图与角色的矛盾，
//      而不是角色声明本身写错。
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
SegmentNodeRef Node(string id) => new SegmentNodeRef.Logical(L(id));

// 读者 R 必须在写者 W 之前：R -> W。
SegmentDag readerFirst = Compile(
    ["R", "W"],
    [("R", "W")],
    "reader-first");
SegmentExecutionPlanResult contradicted = SegmentExecutionPlanner.Plan(
    readerFirst,
    SegmentExecutionContract.Create([Node("W")], [Node("R")]));

Check(
    "a-reader-that-must-precede-its-writer-is-rejected",
    contradicted is SegmentExecutionPlanResult.Rejected r &&
        r.Diagnostics.Any(d => d.Code == SegmentPlanDiagnosticCode.BarrierContradiction),
    contradicted is SegmentExecutionPlanResult.Rejected rejected
        ? rejected.Diagnostics.First().Message
        : "accepted");

Check(
    "the-rejection-carries-no-executable-plan",
    contradicted is SegmentExecutionPlanResult.Rejected,
    "the result is a rejection value, not a plan with a warning attached");

// 同一角色声明、把边方向改对：写者在前，读者在后 -> 接受。
SegmentDag writerFirst = Compile(
    ["R", "W"],
    [("W", "R")],
    "writer-first");
SegmentExecutionPlanResult accepted = SegmentExecutionPlanner.Plan(
    writerFirst,
    SegmentExecutionContract.Create([Node("W")], [Node("R")]));

Check(
    "the-same-roles-are-accepted-once-the-edge-points-the-right-way",
    accepted is SegmentExecutionPlanResult.Success s &&
        !s.Plan.RunsAfterBarrier(Node("W")) &&
        s.Plan.RunsAfterBarrier(Node("R")),
    accepted is SegmentExecutionPlanResult.Success ok
        ? "barrierAfter=" + ok.Plan.BarrierAfterLayerIndex +
          " W-before=" + !ok.Plan.RunsAfterBarrier(Node("W")) +
          " R-after=" + ok.Plan.RunsAfterBarrier(Node("R"))
        : "rejected");

// 区间为空：max(writer)+1 > min(reader)，因此不存在合法位置。
SegmentExecutionPlanResult positionRange = SegmentExecutionPlanner.Plan(
    readerFirst,
    SegmentExecutionContract.Create([Node("W")], [Node("R")]));
if (positionRange is SegmentExecutionPlanResult.Rejected rangeRejected)
{
  string message = rangeRejected.Diagnostics.First().Message;
  Check(
      "the-diagnostic-explains-that-no-position-exists",
      message.Contains("no single barrier position", StringComparison.Ordinal),
      message);
}

// 读者约束必须真的参与推导：构造一条长链，写者在层 1、读者在层 3。
// 若实现只看写者，屏障会落在层 2 之前，读者就被放到屏障之后——那是另一个位置，必须能被测出来。
SegmentDag longChain = Compile(
    ["S", "X", "R"],
    [("S", "X"), ("X", "R")],
    "long-chain");
SegmentExecutionPlanResult readerBound = SegmentExecutionPlanner.Plan(
    longChain,
    SegmentExecutionContract.Create(
        [Node("S")],
        [Node("R")],
        SegmentBarrierPolicy.Latest));
SegmentExecutionPlanResult writerBound = SegmentExecutionPlanner.Plan(
    longChain,
    SegmentExecutionContract.Create(
        [Node("S")],
        [Node("R")],
        SegmentBarrierPolicy.Earliest));

Check(
    "the-reader-constraint-actually-bounds-the-barrier",
    readerBound is SegmentExecutionPlanResult.Success latest &&
        writerBound is SegmentExecutionPlanResult.Success earliest &&
        latest.Plan.BarrierAfterLayerIndex > earliest.Plan.BarrierAfterLayerIndex &&
        latest.Plan.BarrierAfterLayerIndex == latest.Plan.LevelOf(Node("R")) &&
        earliest.Plan.BarrierAfterLayerIndex == earliest.Plan.LevelOf(Node("S")) + 1,
    readerBound is SegmentExecutionPlanResult.Success l &&
    writerBound is SegmentExecutionPlanResult.Success e
        ? "earliest=" + e.Plan.BarrierAfterLayerIndex +
          " latest=" + l.Plan.BarrierAfterLayerIndex +
          " readerLevel=" + l.Plan.LevelOf(Node("R"))
        : "rejected");

// 屏障只有一个：计划里没有"第二播放点"这个概念可表达。
Check(
    "the-plan-has-exactly-one-barrier-position",
    accepted is SegmentExecutionPlanResult.Success single &&
        single.Plan.BarrierAfterLayerIndex >= 0 &&
        single.Plan.BarrierAfterLayerIndex <= single.Plan.LayerCount,
    "BarrierAfterLayerIndex is a single integer in [0, LayerCount]; there is no second slot to " +
    "configure");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: a reader forced before its writer is rejected with a BarrierContradiction and no " +
      "executable plan; the same roles are accepted once the edge points the right way, so the " +
      "rejection comes from the graph, not from the role declaration.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;

SegmentDag Compile(string[] nodes, (string From, string To)[] edges, string label)
{
  SegmentCompilationResult result = SegmentDagCompiler.Compile(
      LogicalUpdateDag.Create(
          [.. nodes.Select(L)],
          [.. edges.Select(e => new DagEdge<LogicalNodeId>(L(e.From), L(e.To)))]),
      NetworkDag.Create([], []),
      []);
  return result is SegmentCompilationResult.Success success
      ? success.Dag
      : throw new InvalidOperationException(
          label + " rejected: " +
          string.Join(" | ", ((SegmentCompilationResult.Rejected)result).Diagnostics));
}
