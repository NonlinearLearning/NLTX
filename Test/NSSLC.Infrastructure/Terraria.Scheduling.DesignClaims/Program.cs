using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 设计正文断言审计（验证类型：contract）。
//
// §11 的 10 条场景之外，正文还有若干可证伪的具体断言没有对应验证。本探针逐条补上：
//
//   1. §3.1：Compile 防御性复制 placement 输入 —— 调用后修改集合不影响已编译结果；
//   2. §3.1：Rejected.Create 防御性复制非空诊断，空集合抛异常；
//   3. §3.1：拒绝结果不附带可执行 DAG；
//   4. §4.3：全局开始前的网络节点若依赖逻辑输出 → 成环拒绝；
//   5. §4.3：多个网络节点绑同一边界不互相排序；
//   6. §4.4：编译后图的节点集合 = 逻辑 ∪ 网络 ∪ 边界，无重复；
//   7. §6：hash 对 placement 的输入顺序不敏感，但对锚点内容敏感。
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
LogicalEndpointRef U(string id) => new LogicalEndpointRef.Update(L(id));
SegmentNodeRef Logical(string id) => new SegmentNodeRef.Logical(L(id));
SegmentNodeRef Network(string id) => new SegmentNodeRef.Network(N(id));

// ---- 1. Compile 防御性复制 placement 输入 ----
List<NetworkPlacement> placements =
[
    new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd()),
];
SegmentCompilationResult first = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("R1")], []),
    placements);
placements.Add(new NetworkPlacement(N("R2"), new NetworkAnchor.BeforeLogicalStart()));

Check(
    "compile-copies-its-placement-input",
    first is SegmentCompilationResult.Success firstOk &&
        firstOk.Dag.Nodes.All(n => n is not SegmentNodeRef.Network || n.Equals(Network("R1"))),
    "mutating the placement list after Compile did not add R2 to the compiled graph");

// ---- 2. Rejected.Create 防御性复制 + 空集合抛异常 ----
List<SegmentCompileDiagnostic> source =
[
    new SegmentCompileDiagnostic(SegmentCompileDiagnosticCode.MissingPlacement, "probe"),
];
SegmentCompilationResult.Rejected rejected = SegmentCompilationResult.Rejected.Create(source);
source.Add(new SegmentCompileDiagnostic(SegmentCompileDiagnosticCode.DuplicatePlacement, "late"));
bool emptyThrows = false;
try
{
  SegmentCompilationResult.Rejected.Create([]);
}
catch (ArgumentException)
{
  emptyThrows = true;
}

Check(
    "rejected-copies-its-diagnostics-and-refuses-an-empty-set",
    rejected.Diagnostics.Count == 1 && emptyThrows,
    "diagnostics=" + rejected.Diagnostics.Count + " emptyThrows=" + emptyThrows);

// ---- 3. 拒绝结果不携带 DAG ----
SegmentCompilationResult bad = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("A")], []),
    NetworkDag.Create([], []),
    []);
Check(
    "a-rejection-carries-no-executable-graph",
    bad is SegmentCompilationResult.Rejected,
    "the only way to obtain a SegmentDag is the Success case");

// ---- 4. 全局开始前的节点依赖逻辑输出 → 成环拒绝 ----
SegmentCompilationResult cyclic = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
    NetworkDag.Create([N("Late")], []),
    [new NetworkPlacement(N("Late"), new NetworkAnchor.BeforeLogicalStart())]);
// 不冲突：Late 在全局前，逻辑输出在全局后 —— 这里没有环，先确认这一点。
bool noCycleWhenIndependent = cyclic is SegmentCompilationResult.Success;

// 真正成环：让 Late 既在全局开始前，又被逻辑链依赖它 —— 用一个网络节点同时锚在两处不可能，
// 所以用网络依赖表达：Late 依赖 Early，Early 在全局开始前，Late 在全局结束后 → 环。
SegmentCompilationResult realCycle = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
    NetworkDag.Create([N("Early"), N("Late")], [new(N("Late"), N("Early"))]),
    [
        new NetworkPlacement(N("Early"), new NetworkAnchor.BeforeLogicalStart()),
        new NetworkPlacement(N("Late"), new NetworkAnchor.AfterLogicalEnd()),
    ]);
Check(
    "a-network-node-that-must-run-before-start-and-after-end-is-rejected",
    noCycleWhenIndependent &&
        realCycle is SegmentCompilationResult.Rejected rejectedCycle &&
        rejectedCycle.Diagnostics.Any(d => d.Code == SegmentCompileDiagnosticCode.MergeCycle),
    realCycle is SegmentCompilationResult.Rejected rc
        ? rc.Diagnostics.First().Message
        : "accepted");

// ---- 5. 多个网络节点绑同一边界不互相排序 ----
SegmentDag sharedBoundary = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("P"), N("Q"), N("R")], []),
    [
        new NetworkPlacement(N("P"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("Q"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("R"), new NetworkAnchor.AfterLogicalEnd()),
    ])).Dag;

bool noMutualOrdering = true;
foreach ((string a, string b) in new[] { ("P", "Q"), ("P", "R"), ("Q", "R") })
{
  bool ab = sharedBoundary.Edges.Any(e =>
      e.Edge.From.Equals(Network(a)) && e.Edge.To.Equals(Network(b)));
  bool ba = sharedBoundary.Edges.Any(e =>
      e.Edge.From.Equals(Network(b)) && e.Edge.To.Equals(Network(a)));
  if (ab || ba)
  {
    noMutualOrdering = false;
  }
}

Check(
    "nodes-sharing-one-boundary-are-not-ordered-against-each-other",
    noMutualOrdering,
    "P, Q, R all bound to AfterLogicalEnd and none precedes another");

// ---- 6. 节点集合 = 逻辑 ∪ 网络 ∪ 边界，无重复 ----
SegmentDag full = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
    NetworkDag.Create([N("R1"), N("R2")], [new(N("R1"), N("R2"))]),
    [
        new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
        new NetworkPlacement(N("R2"), new NetworkAnchor.AfterLogicalEnd()),
    ])).Dag;

Check(
    "the-compiled-node-set-is-the-exact-union-without-duplicates",
    full.Nodes.Count == 6 &&
        full.Nodes.Distinct().Count() == 6 &&
        full.Nodes.Count(n => n is SegmentNodeRef.Logical) == 2 &&
        full.Nodes.Count(n => n is SegmentNodeRef.Network) == 2 &&
        full.Nodes.Count(n => n is SegmentNodeRef.Boundary) == 2,
    "nodes=" + full.Nodes.Count + " distinct=" + full.Nodes.Distinct().Count());

// ---- 7. hash 对输入顺序不敏感、对内容敏感 ----
SegmentDag hashA = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
    NetworkDag.Create([N("R1"), N("R2")], []),
    [
        new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("R2"), new NetworkAnchor.BeforeLogicalStart()),
    ])).Dag;
SegmentDag hashB = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("B"), L("A")], [new(L("A"), L("B"))]),
    NetworkDag.Create([N("R2"), N("R1")], []),
    [
        new NetworkPlacement(N("R2"), new NetworkAnchor.BeforeLogicalStart()),
        new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd()),
    ])).Dag;
SegmentDag hashC = ((SegmentCompilationResult.Success)SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
    NetworkDag.Create([N("R1"), N("R2")], []),
    [
        new NetworkPlacement(N("R1"), new NetworkAnchor.BeforeLogicalStart()),
        new NetworkPlacement(N("R2"), new NetworkAnchor.AfterLogicalEnd()),
    ])).Dag;

Check(
    "the-hash-ignores-input-order-and-tracks-anchor-content",
    hashA.GraphHash == hashB.GraphHash && hashA.GraphHash != hashC.GraphHash,
    "reordered inputs share " + hashA.GraphHash.Substring(0, 12) +
    "; swapped anchors give " + hashC.GraphHash.Substring(0, 12));

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: the design's prose claims hold: Compile and Rejected copy their inputs, rejections " +
      "carry no graph, a node forced before-start and after-end is rejected as a cycle, nodes " +
      "sharing a boundary stay unordered, the node set is the exact union, and the hash tracks " +
      "content not input order.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
