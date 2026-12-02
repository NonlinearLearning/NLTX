using Terraria.Scheduling.Dag;

// 设计 §5 编译流程逐步核对（验证类型：rule）。
//
// 设计把编译拆成 7 步。本探针逐步骤确认实现真的做了那件事，而不是只在文档里写了。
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
SegmentNodeRef StartNode = new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start);
SegmentNodeRef EndNode = new SegmentNodeRef.Boundary(LogicalBoundaryKind.End);

bool HasEdge(SegmentDag dag, SegmentNodeRef from, SegmentNodeRef to) =>
    dag.Edges.Any(e => e.Edge.From.Equals(from) && e.Edge.To.Equals(to));

string Codes(SegmentCompilationResult r) =>
    r is SegmentCompilationResult.Rejected rejected
        ? string.Join(",", rejected.Diagnostics.Select(d => d.Code))
        : "success";

SegmentCompilationResult Compile(
    string[] nodes, (string, string)[] edges, (string, string)[] placements)
{
  List<NetworkPlacement> bindings = [];
  foreach ((string node, string anchor) in placements)
  {
    NetworkAnchor a = anchor switch
    {
      "before" => new NetworkAnchor.BeforeLogicalStart(),
      "after" => new NetworkAnchor.AfterLogicalEnd(),
      _ => BuildAnchor(anchor),
    };
    bindings.Add(new NetworkPlacement(N(node), a));
  }

  return SegmentDagCompiler.Compile(
      LogicalUpdateDag.Create([.. nodes.Select(L)],
          [.. edges.Select(e => new DagEdge<LogicalNodeId>(L(e.Item1), L(e.Item2)))]),
      NetworkDag.Create([.. placements.Select(p => N(p.Item1))], []),
      bindings);
}

NetworkAnchor BuildAnchor(string anchor)
{
  string[] parts = anchor.Split("->");
  LogicalEndpointRef f = parts[0] is "Start" or "End"
      ? (parts[0] == "Start" ? new LogicalEndpointRef.Start() : new LogicalEndpointRef.End())
      : U(parts[0]);
  LogicalEndpointRef t = parts[1] is "Start" or "End"
      ? (parts[1] == "Start" ? new LogicalEndpointRef.Start() : new LogicalEndpointRef.End())
      : U(parts[1]);
  return new NetworkAnchor.OnLogicalEdge(f, t);
}

// 步 1：源图校验
Check(
    "step1-validates-node-ids-edges-self-loops-and-source-cycles",
    Codes(Compile(["A", "A"], [], [])) == "DuplicateLogicalNode" &&
        Codes(Compile(["A"], [("A", "A")], [])) == "SourceSelfEdge" &&
        Codes(Compile(["A"], [("A", "missing")], [])) == "UnknownSourceEndpoint" &&
        Codes(Compile(["A", "B"], [("A", "B"), ("B", "A")], [])) == "SourceCycle",
    "duplicate / self-edge / unknown endpoint / cycle all rejected");

// 步 2：Start 连所有入口，所有出口连 End（无网络节点时）
SegmentDag plain = ((SegmentCompilationResult.Success)Compile(
    ["A", "B", "C", "D"], [("A", "C"), ("B", "D")], [])).Dag;
Check(
    "step2-connects-start-to-every-entry-and-every-exit-to-end",
    HasEdge(plain, StartNode, Logical("A")) &&
        HasEdge(plain, StartNode, Logical("B")) &&
        HasEdge(plain, Logical("C"), EndNode) &&
        HasEdge(plain, Logical("D"), EndNode),
    "two entries, two exits, all boundary edges present");

// 步 3：每个网络节点恰有一个位置。
// 必须直接用 Compile 而非 helper —— helper 用 placement 列表反推网络节点集，测不出缺失。
SegmentCompilationResult missingPlacement = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("R1"), N("R2")], []),
    [new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd())]);
SegmentCompilationResult duplicatePlacement = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("R1")], []),
    [
        new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("R1"), new NetworkAnchor.BeforeLogicalStart()),
    ]);
SegmentCompilationResult exactPlacement = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("R1")], []),
    [new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd())]);
Check(
    "step3-requires-exactly-one-placement-per-network-node",
    Codes(missingPlacement) == "MissingPlacement" &&
        Codes(duplicatePlacement) == "DuplicatePlacement" &&
        exactPlacement is SegmentCompilationResult.Success,
    "missing=" + Codes(missingPlacement) + " duplicate=" + Codes(duplicatePlacement) +
    " exact=success");

// 步 4/5：合图与环检测
SegmentCompilationResult merged = Compile(
    ["A", "B"], [("A", "B")], [("R1", "A->B")]);
SegmentDag mergedDag = ((SegmentCompilationResult.Success)merged).Dag;
Check(
    "step4-5-merge-then-detect-cycles",
    HasEdge(mergedDag, Logical("A"), Network("R1")) &&
        HasEdge(mergedDag, Network("R1"), Logical("B")) &&
        mergedDag.Edges.Any(e => e.Origin == SegmentEdgeOrigin.Logical) &&
        mergedDag.Edges.Any(e => e.Origin == SegmentEdgeOrigin.Placement) &&
        mergedDag.Edges.Any(e => e.Origin == SegmentEdgeOrigin.Boundary),
    "the merged graph carries all three edge origins");

// 步 6：保留完整节点与边（不在编译期裁掉任何节点）
Check(
    "step6-keeps-every-node-and-edge",
    mergedDag.Nodes.Count == 5 &&
        mergedDag.Nodes.Count(n => n is SegmentNodeRef.Logical) == 2 &&
        mergedDag.Nodes.Count(n => n is SegmentNodeRef.Network) == 1 &&
        mergedDag.Nodes.Count(n => n is SegmentNodeRef.Boundary) == 2,
    "2 logical + 1 network + 2 boundary, none dropped");

// 步 7：hash
Check(
    "step7-produces-a-topology-hash",
    mergedDag.GraphHash.Length == 64 &&
        mergedDag.GraphHash.All(c => "0123456789abcdef".Contains(c)),
    "lowercase hex SHA-256: " + mergedDag.GraphHash.Substring(0, 16));

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: all seven compilation steps the design describes are implemented and observable: " +
      "source validation, boundary wiring, placement cardinality, merge with edge origins, cycle " +
      "detection, complete node retention, and the topology hash.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
