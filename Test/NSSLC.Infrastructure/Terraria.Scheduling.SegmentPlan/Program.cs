using Arch.System;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 段图派生与结构屏障的可执行探针（验证类型：contract）。
//
// 固定这些事：
//   1. 每条路径都严格先于其后继；层号 = 最长前置链；
//   2. 同一层只放互不违反依赖的节点，且层内两节点之间没有路径；
//   3. 稳定破平顺序只是破平：改变它不改变图边集，也不改变图 hash；
//   4. 图 hash 只覆盖源图/placement/编译语义；执行契约与屏障策略只进计划身份；
//   5. 结构写者落在唯一屏障之前，新实体读者落在屏障之后；
//   6. 两条角色约束矛盾时拒绝，不新增播放点、不移动业务边；
//   7. 实现映射必须与可执行节点一一对应：缺失、多余、给边界绑定实现都启动失败；
//   8. 执行器按层调用、屏障恰好一次、失败能归因到具体节点。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

LogicalNodeId L(string id) => new(id);
NetworkNodeId N(string id) => new(id);
LogicalEndpointRef U(string id) => new LogicalEndpointRef.Update(L(id));
SegmentNodeRef Logical(string id) => new SegmentNodeRef.Logical(L(id));
SegmentNodeRef Network(string id) => new SegmentNodeRef.Network(N(id));
SegmentNodeRef Start = new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start);
SegmentNodeRef End = new SegmentNodeRef.Boundary(LogicalBoundaryKind.End);

SegmentDag Compile(
    string[] nodes,
    (string From, string To)[] edges,
    (string Node, string Anchor)[] placements)
{
  List<NetworkPlacement> bindings = [];
  foreach ((string node, string anchor) in placements)
  {
    NetworkAnchor resolved = anchor switch
    {
      "before" => new NetworkAnchor.BeforeLogicalStart(),
      "after" => new NetworkAnchor.AfterLogicalEnd(),
      _ => BuildEdgeAnchor(anchor),
    };
    bindings.Add(new NetworkPlacement(N(node), resolved));
  }

  SegmentCompilationResult result = SegmentDagCompiler.Compile(
      LogicalUpdateDag.Create([.. nodes.Select(L)], [.. edges.Select(e => new DagEdge<LogicalNodeId>(L(e.From), L(e.To)))]),
      NetworkDag.Create([.. placements.Select(p => N(p.Node))], []),
      bindings);
  return result is SegmentCompilationResult.Success success
      ? success.Dag
      : throw new InvalidOperationException(
          "rejected: " + string.Join(" | ", ((SegmentCompilationResult.Rejected)result).Diagnostics));
}

NetworkAnchor BuildEdgeAnchor(string anchor)
{
  string[] parts = anchor.Split("->");
  LogicalEndpointRef from = parts[0] switch
  {
    "Start" => new LogicalEndpointRef.Start(),
    "End" => new LogicalEndpointRef.End(),
    _ => U(parts[0]),
  };
  LogicalEndpointRef to = parts[1] switch
  {
    "Start" => new LogicalEndpointRef.Start(),
    "End" => new LogicalEndpointRef.End(),
    _ => U(parts[1]),
  };
  return new NetworkAnchor.OnLogicalEdge(from, to);
}

SegmentExecutionPlan RequirePlan(SegmentExecutionPlanResult result)
{
  return result is SegmentExecutionPlanResult.Success success
      ? success.Plan
      : throw new InvalidOperationException(
          "rejected: " + string.Join(" | ", ((SegmentExecutionPlanResult.Rejected)result).Diagnostics));
}

bool HasPath(SegmentDag dag, SegmentNodeRef from, SegmentNodeRef to)
{
  HashSet<SegmentNodeRef> visited = [from];
  Queue<SegmentNodeRef> queue = new();
  queue.Enqueue(from);
  while (queue.Count > 0)
  {
    SegmentNodeRef current = queue.Dequeue();
    if (current.Equals(to))
    {
      return true;
    }

    foreach (SegmentDagEdge edge in dag.Edges)
    {
      if (edge.Edge.From.Equals(current) && visited.Add(edge.Edge.To))
      {
        queue.Enqueue(edge.Edge.To);
      }
    }
  }

  return false;
}

// ---------- 1/2/3：偏序、层与破平 ----------

SegmentDag chain = Compile(
    ["A", "B", "C", "D"],
    [("A", "B"), ("B", "C"), ("A", "D")],
    []);
SegmentExecutionPlan chainPlan = RequirePlan(
    SegmentExecutionPlanner.Plan(chain, SegmentExecutionContract.Empty));
// 边界也是图节点，所以逻辑入口的层号是 1 而不是 0；断言相对关系而不是绝对数字。
int levelA = chainPlan.LevelOf(Logical("A"));
int levelB = chainPlan.LevelOf(Logical("B"));
int levelC = chainPlan.LevelOf(Logical("C"));
int levelD = chainPlan.LevelOf(Logical("D"));
Check(
    "level-is-the-longest-chain-not-any-predecessor",
    chainPlan.LevelOf(Start) == 0 &&
        levelB == levelA + 1 &&
        levelD == levelA + 1 &&
        levelC == levelB + 1 &&
        chainPlan.LevelOf(End) == levelC + 1,
    $"Start={chainPlan.LevelOf(Start)} A={levelA} B={levelB} C={levelC} D={levelD} " +
    $"End={chainPlan.LevelOf(End)}");

bool everyPathRespectsLayers = true;
foreach (SegmentDagEdge edge in chain.Edges)
{
  if (chainPlan.LevelOf(edge.Edge.From) >= chainPlan.LevelOf(edge.Edge.To))
  {
    everyPathRespectsLayers = false;
  }
}

Check(
    "every-edge-goes-strictly-forward-in-layers",
    everyPathRespectsLayers,
    string.Join("; ", chain.Edges.Select(e =>
        $"{e.Edge.From}({chainPlan.LevelOf(e.Edge.From)})->{e.Edge.To}({chainPlan.LevelOf(e.Edge.To)})")));

bool layersAreIndependent = true;
foreach (IReadOnlyList<SegmentNodeRef> layer in chainPlan.Layers)
{
  for (int left = 0; left < layer.Count; left++)
  {
    for (int right = 0; right < layer.Count; right++)
    {
      if (left != right && HasPath(chain, layer[left], layer[right]))
      {
        layersAreIndependent = false;
      }
    }
  }
}

Check(
    "one-layer-contains-only-mutually-unreachable-nodes",
    layersAreIndependent,
    string.Join(" ", chainPlan.Layers.Select(l => "[" + string.Join(">", l) + "]")));

// 同一张图，把节点声明顺序倒过来：边集与图 hash 不变，破平顺序可以变。
SegmentDag reversedDecl = Compile(
    ["D", "C", "B", "A"],
    [("A", "B"), ("B", "C"), ("A", "D")],
    []);
SegmentExecutionPlan reversedPlan = RequirePlan(
    SegmentExecutionPlanner.Plan(reversedDecl, SegmentExecutionContract.Empty));
Check(
    "tie-break-order-does-not-rewrite-the-graph",
    reversedDecl.GraphHash == chain.GraphHash &&
        reversedDecl.Edges.Count == chain.Edges.Count &&
        reversedPlan.ExecutionOrder.Count == chainPlan.ExecutionOrder.Count,
    $"hash-equal={reversedDecl.GraphHash == chain.GraphHash} " +
    $"order={string.Join(">", chainPlan.ExecutionOrder)} vs {string.Join(">", reversedPlan.ExecutionOrder)}");

// ---------- 4：图 hash 与计划身份分工 ----------

SegmentExecutionContract writerOnly = SegmentExecutionContract.Create([Logical("A")], []);
SegmentExecutionContract readerOnly = SegmentExecutionContract.Create([], [Logical("C")]);
SegmentExecutionPlan writerPlan = RequirePlan(SegmentExecutionPlanner.Plan(chain, writerOnly));
SegmentExecutionPlan readerPlan = RequirePlan(SegmentExecutionPlanner.Plan(chain, readerOnly));
Check(
    "contract-changes-the-plan-identity-not-the-graph-hash",
    writerPlan.Dag.GraphHash == readerPlan.Dag.GraphHash &&
        writerPlan.PlanIdentity != readerPlan.PlanIdentity,
    $"graph={writerPlan.Dag.GraphHash[..12]} plan={writerPlan.PlanIdentity[..12]} vs {readerPlan.PlanIdentity[..12]}");

// ---------- 5：屏障位置由角色推出 ----------

// A(0) -> B(1) -> C(2)；写者 B ⇒ 屏障在层 2 之前；读者 C ⇒ 允许到层 2。
SegmentExecutionPlan barrierPlan = RequirePlan(
    SegmentExecutionPlanner.Plan(chain, SegmentExecutionContract.Create([Logical("B")], [Logical("C")])));
SegmentExecutionPlan barrierEarliest = RequirePlan(SegmentExecutionPlanner.Plan(
    chain,
    SegmentExecutionContract.Create([Logical("B")], [Logical("C")], SegmentBarrierPolicy.Earliest)));
Check(
    "barrier-sits-after-the-last-structural-writer",
    !barrierPlan.RunsAfterBarrier(Logical("B")) &&
        barrierPlan.RunsAfterBarrier(Logical("C")) &&
        barrierPlan.BarrierAfterLayerIndex >= levelB + 1 &&
        barrierPlan.BarrierAfterLayerIndex <= barrierPlan.LevelOf(Logical("C")),
    $"barrierAfter={barrierPlan.BarrierAfterLayerIndex} writerLevel={levelB} " +
    $"B-after={barrierPlan.RunsAfterBarrier(Logical("B"))} C-after={barrierPlan.RunsAfterBarrier(Logical("C"))}");
Check(
    "policy-chooses-within-the-valid-range-only",
    barrierEarliest.BarrierAfterLayerIndex == levelB + 1 &&
        barrierPlan.BarrierAfterLayerIndex == barrierPlan.LevelOf(Logical("C")) &&
        barrierEarliest.PlanIdentity != barrierPlan.PlanIdentity,
    $"earliest={barrierEarliest.BarrierAfterLayerIndex} latest={barrierPlan.BarrierAfterLayerIndex}");

// 没有写者时合法区间是整张图：Earliest 把屏障放最前，Latest 放最后（默认 Latest）。
SegmentExecutionPlan noWriterEarliest = RequirePlan(SegmentExecutionPlanner.Plan(
    chain,
    SegmentExecutionContract.Create([], [], SegmentBarrierPolicy.Earliest)));
SegmentExecutionPlan noWriterLatest = RequirePlan(
    SegmentExecutionPlanner.Plan(chain, SegmentExecutionContract.Empty));
Check(
    "no-structural-writer-leaves-the-whole-range-valid",
    noWriterEarliest.BarrierAfterLayerIndex == 0 &&
        noWriterEarliest.ExecutionOrder.All(noWriterEarliest.RunsAfterBarrier) &&
        noWriterLatest.BarrierAfterLayerIndex == noWriterLatest.LayerCount &&
        noWriterLatest.ExecutionOrder.All(n => !noWriterLatest.RunsAfterBarrier(n)),
    $"earliest={noWriterEarliest.BarrierAfterLayerIndex} " +
    $"latest={noWriterLatest.BarrierAfterLayerIndex} layers={noWriterLatest.LayerCount}");

// ---------- 6：矛盾即拒绝 ----------

SegmentExecutionPlanResult contradiction = SegmentExecutionPlanner.Plan(
    chain,
    SegmentExecutionContract.Create([Logical("C")], [Logical("A")]));
Check(
    "role-contradiction-is-rejected-instead-of-picking-a-side",
    contradiction is SegmentExecutionPlanResult.Rejected rejected &&
        rejected.Diagnostics.Any(d => d.Code == SegmentPlanDiagnosticCode.BarrierContradiction),
    contradiction is SegmentExecutionPlanResult.Rejected r
        ? string.Join(" | ", r.Diagnostics)
        : "accepted");

SegmentExecutionPlanResult unknownRole = SegmentExecutionPlanner.Plan(
    chain,
    SegmentExecutionContract.Create([Logical("ghost")], []));
Check(
    "a-role-outside-the-graph-is-rejected",
    unknownRole is SegmentExecutionPlanResult.Rejected u &&
        u.Diagnostics.Any(d => d.Code == SegmentPlanDiagnosticCode.UnknownContractNode),
    unknownRole is SegmentExecutionPlanResult.Rejected r2 ? string.Join(" | ", r2.Diagnostics) : "accepted");

SegmentExecutionPlanResult boundaryRole = SegmentExecutionPlanner.Plan(
    chain,
    SegmentExecutionContract.Create([Start], []));
Check(
    "a-reserved-boundary-cannot-be-a-role",
    boundaryRole is SegmentExecutionPlanResult.Rejected roleRejected &&
        roleRejected.Diagnostics.Any(d => d.Code == SegmentPlanDiagnosticCode.BoundaryInContract),
    boundaryRole is SegmentExecutionPlanResult.Rejected r3 ? string.Join(" | ", r3.Diagnostics) : "accepted");

// ---------- 7/8：实现映射与执行 ----------

SegmentDag mixed = Compile(
    ["A", "B"],
    [("A", "B")],
    [("R1", "A->B")]);
SegmentExecutionPlan mixedPlan = RequirePlan(
    SegmentExecutionPlanner.Plan(mixed, SegmentExecutionContract.Create([Logical("A")], [Logical("B")])));

RecordingSystem a = new("A");
RecordingSystem b = new("B");
RecordingSystem r1 = new("R1");

Dictionary<SegmentNodeRef, ISystem<int>> missing = new()
{
  [Logical("A")] = a,
  [Logical("B")] = b,
};
bool missingRejected = false;
try
{
  SegmentGraphExecutor<int>.Create(mixedPlan, missing);
}
catch (ArgumentException)
{
  missingRejected = true;
}

Check("missing-implementation-fails-at-construction", missingRejected, $"keys={missing.Count}");

Dictionary<SegmentNodeRef, ISystem<int>> extra = new()
{
  [Logical("A")] = a,
  [Logical("B")] = b,
  [Network("R1")] = r1,
  [Logical("ghost")] = new RecordingSystem("ghost"),
};
bool extraRejected = false;
try
{
  SegmentGraphExecutor<int>.Create(mixedPlan, extra);
}
catch (ArgumentException)
{
  extraRejected = true;
}

Check("extra-implementation-fails-at-construction", extraRejected, $"keys={extra.Count}");

Dictionary<SegmentNodeRef, ISystem<int>> boundaryBound = new()
{
  [Logical("A")] = a,
  [Logical("B")] = b,
  [Network("R1")] = r1,
  [Start] = new RecordingSystem("Start"),
};
bool boundaryRejected = false;
try
{
  SegmentGraphExecutor<int>.Create(mixedPlan, boundaryBound);
}
catch (ArgumentException)
{
  boundaryRejected = true;
}

Check("binding-an-implementation-to-a-boundary-fails", boundaryRejected, $"keys={boundaryBound.Count}");

Dictionary<SegmentNodeRef, ISystem<int>> complete = new()
{
  [Logical("A")] = a,
  [Logical("B")] = b,
  [Network("R1")] = r1,
};
SegmentGraphExecutor<int> executor = SegmentGraphExecutor<int>.Create(mixedPlan, complete);
List<string> trace = Recorder.Trace;
trace.Clear();
int barrierCalls = 0;
executor.Update(0, _ => { barrierCalls++; trace.Add("|"); });
string latestTrace = string.Join(",", trace);
// 写者 A 在新实体读者 B 之前：Latest 把屏障放到 B 之前（A,R1 | B），
// Earliest 放到 A 之后（A | R1,B）。两条策略都必须"恰好一次"。
bool latestOk = barrierCalls == 1 && latestTrace == "A,R1,|,B";
SegmentGraphExecutor<int> eager = SegmentGraphExecutor<int>.Create(
    RequirePlan(SegmentExecutionPlanner.Plan(
        mixed,
        SegmentExecutionContract.Create([Logical("A")], [], SegmentBarrierPolicy.Earliest))),
    complete);
Recorder.Trace.Clear();
List<string> eagerTrace = Recorder.Trace;
int eagerBarrier = 0;
eager.Update(0, _ => { eagerBarrier++; eagerTrace.Add("|"); });
Check(
    "barrier-runs-exactly-once-at-the-derived-position",
    latestOk && eagerBarrier == 1 && string.Join(",", eagerTrace) == "A,|,R1,B",
    $"latest={latestTrace} earliest={string.Join(",", eagerTrace)} " +
    $"barrierAfter={mixedPlan.BarrierAfterLayerIndex}");

// 失败归因：B 抛异常时，执行器要能说出是哪个节点。
Recorder.Trace.Clear();
RecordingSystem throwing = new("B") { Fail = true };
Dictionary<SegmentNodeRef, ISystem<int>> failing = new()
{
  [Logical("A")] = new RecordingSystem("A"),
  [Logical("B")] = throwing,
  [Network("R1")] = new RecordingSystem("R1"),
};
SegmentGraphExecutor<int> failingExecutor = SegmentGraphExecutor<int>.Create(mixedPlan, failing);
bool threw = false;
try
{
  failingExecutor.Update(0, _ => { });
}
catch (InvalidOperationException)
{
  threw = true;
}

Check(
    "failure-is-attributed-to-the-node-that-threw",
    threw && failingExecutor.LastFailureNode is not null &&
        failingExecutor.LastFailureNode.Equals(Logical("B")),
    $"failure={failingExecutor.LastFailureNode}");

// 段图 hash 不因执行契约变化而变，但计划身份会；两者都不因层内破平改变。
Check(
    "plan-identity-covers-the-graph-identity",
    mixedPlan.PlanIdentity.Length == 64 &&
        mixedPlan.Dag.GraphHash.Length == 64 &&
        mixedPlan.PlanIdentity != mixedPlan.Dag.GraphHash,
    $"plan={mixedPlan.PlanIdentity[..12]} graph={mixedPlan.Dag.GraphHash[..12]}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: layers keep the partial order, the barrier position is derived from the roles, " +
      "contradictions are rejected, and the executor binds and attributes every node.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

internal sealed class RecordingSystem : ISystem<int>
{
  private readonly string _name;

  public RecordingSystem(string name) => _name = name;

  public bool Fail { get; init; }

  public void Initialize()
  {
  }

  public void BeforeUpdate(in int t)
  {
  }

  public void Update(in int t)
  {
    if (Fail)
    {
      throw new InvalidOperationException($"{_name} failed on purpose");
    }

    Recorder.Trace.Add(_name);
  }

  public void AfterUpdate(in int t)
  {
  }

  public void Dispose()
  {
  }
}

internal static class Recorder
{
  public static List<string> Trace { get; } = [];
}
