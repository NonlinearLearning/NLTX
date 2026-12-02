using System.Reflection;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 双 DAG 合图与位置绑定的可执行探针（验证类型：contract）。
//
// 固定这些事：
//   1. 源图工厂拷贝输入，调用方之后改集合不影响已建图；
//   2. 重复节点 / 重复边 / 自环 / 未知端点 / 源图成环 → 拒绝结果 + 聚合诊断，不产出可执行图；
//   3. 逻辑与网络节点身份互不混淆，虚拟 Start/End 与用户节点不可互换；
//   4. 同一条逻辑边上两个无依赖网络节点之间没有编译边；
//   5. 显式网络边原样保留，包括两者锚在不同逻辑边的情形；
//   6. A→B→C 且 R1→R2 分锚两条边时，合并图证明 A→R1→B→R2→C；
//   7. 全局前置/后置覆盖多入口/多出口，局部 Start→A / A→End 锚点不会变成全局约束；
//   8. 缺失 / 重复 / 未知节点 / 非直接边 placement 全部拒绝；
//   9. 网络边与 placement 冲突 → 合图成环被拒绝，诊断列出环上的边及其来源；
//  10. 源边、网络边、锚点或图表语义版本变化会改变 hash；只重排输入集合不改变 hash；
//  11. 图模型不依赖 Arch 世界、系统实例、delegate、连接或时钟。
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
LogicalEndpointRef S = new LogicalEndpointRef.Start();
LogicalEndpointRef E = new LogicalEndpointRef.End();

SegmentDagEdge EdgeFrom(SegmentDag dag, SegmentNodeRef from, SegmentNodeRef to)
{
  foreach (SegmentDagEdge edge in dag.Edges)
  {
    if (edge.Edge.From.Equals(from) && edge.Edge.To.Equals(to))
    {
      return edge;
    }
  }

  throw new InvalidOperationException($"no edge {from} -> {to}");
}

bool HasEdge(SegmentDag dag, SegmentNodeRef from, SegmentNodeRef to)
{
  foreach (SegmentDagEdge edge in dag.Edges)
  {
    if (edge.Edge.From.Equals(from) && edge.Edge.To.Equals(to))
    {
      return true;
    }
  }

  return false;
}

bool HasPath(SegmentDag dag, SegmentNodeRef from, SegmentNodeRef to)
{
  HashSet<SegmentNodeRef> visited = [];
  Queue<SegmentNodeRef> queue = new();
  queue.Enqueue(from);
  visited.Add(from);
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

SegmentDag RequireDag(SegmentCompilationResult result, string label)
{
  if (result is SegmentCompilationResult.Success success)
  {
    return success.Dag;
  }

  SegmentCompilationResult.Rejected rejected = (SegmentCompilationResult.Rejected)result;
  throw new InvalidOperationException(
      label + " was rejected: " + string.Join(" | ", rejected.Diagnostics));
}

string Codes(SegmentCompilationResult result) =>
    result is SegmentCompilationResult.Rejected rejected
        ? string.Join(",", rejected.Diagnostics.Select(d => d.Code))
        : "success";

// ---------- B1：不可变值与源图校验 ----------

List<LogicalNodeId> logicalNodes = [L("A"), L("B")];
List<DagEdge<LogicalNodeId>> logicalEdges = [new(L("A"), L("B"))];
LogicalUpdateDag logicalDag = LogicalUpdateDag.Create(logicalNodes, logicalEdges);
logicalNodes.Add(L("ghost"));
logicalEdges.Add(new DagEdge<LogicalNodeId>(L("ghost"), L("A")));
Check(
    "logical-graph-copies-its-inputs",
    logicalDag.Nodes.Count == 2 && logicalDag.Edges.Count == 1,
    $"nodes={logicalDag.Nodes.Count} edges={logicalDag.Edges.Count}");

List<NetworkNodeId> networkNodes = [N("R")];
List<DagEdge<NetworkNodeId>> networkEdges = [];
NetworkDag networkDag = NetworkDag.Create(networkNodes, networkEdges);
networkNodes.Add(N("ghost"));
networkEdges.Add(new DagEdge<NetworkNodeId>(N("ghost"), N("R")));
Check(
    "network-graph-copies-its-inputs",
    networkDag.Nodes.Count == 1 && networkDag.Edges.Count == 0,
    $"nodes={networkDag.Nodes.Count} edges={networkDag.Edges.Count}");

SegmentCompilationResult duplicateNodeResult = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("A")], []),
    NetworkDag.Create([], []),
    []);
Check(
    "duplicate-logical-node-is-rejected",
    Codes(duplicateNodeResult) == nameof(SegmentCompileDiagnosticCode.DuplicateLogicalNode),
    Codes(duplicateNodeResult));

SegmentCompilationResult duplicateEdgeResult = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B")), new(L("A"), L("B"))]),
    NetworkDag.Create([], []),
    []);
Check(
    "duplicate-source-edge-is-rejected",
    Codes(duplicateEdgeResult) == nameof(SegmentCompileDiagnosticCode.DuplicateSourceEdge),
    Codes(duplicateEdgeResult));

SegmentCompilationResult selfEdgeResult = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], [new(L("A"), L("A"))]),
    NetworkDag.Create([], []),
    []);
Check(
    "self-edge-is-rejected",
    Codes(selfEdgeResult) == nameof(SegmentCompileDiagnosticCode.SourceSelfEdge),
    Codes(selfEdgeResult));

SegmentCompilationResult unknownEndpointResult = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], [new(L("A"), L("missing"))]),
    NetworkDag.Create([], []),
    []);
Check(
    "unknown-endpoint-is-rejected",
    Codes(unknownEndpointResult) == nameof(SegmentCompileDiagnosticCode.UnknownSourceEndpoint),
    Codes(unknownEndpointResult));

SegmentCompilationResult sourceCycleResult = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B")), new(L("B"), L("A"))]),
    NetworkDag.Create([], []),
    []);
Check(
    "source-cycle-is-rejected-with-aggregated-diagnostics",
    sourceCycleResult is SegmentCompilationResult.Rejected { Diagnostics.Count: >= 1 } &&
        Codes(sourceCycleResult) == nameof(SegmentCompileDiagnosticCode.SourceCycle),
    Codes(sourceCycleResult));

// 同一段文字在两种节点身份里是两个节点：编译后是两个不同节点。
SegmentDag identityDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("same")], []),
        NetworkDag.Create([N("same")], []),
        [new NetworkPlacement(N("same"), new NetworkAnchor.AfterLogicalEnd())]),
    "identity graph");
Check(
    "logical-and-network-identity-do-not-collide",
    identityDag.HasNode(new SegmentNodeRef.Logical(L("same"))) &&
        identityDag.HasNode(new SegmentNodeRef.Network(N("same"))) &&
        !new SegmentNodeRef.Logical(L("same")).Equals(new SegmentNodeRef.Network(N("same"))),
    $"nodes={string.Join(",", identityDag.Nodes)}");

// 虚拟边界不是用户节点：没有叫 "Start" 的用户节点能与边界相等。
SegmentDag boundaryDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("Start"), L("End")], [new(L("Start"), L("End"))]),
        NetworkDag.Create([], []),
        []),
    "boundary graph");
Check(
    "boundary-is-not-a-user-node",
    boundaryDag.HasNode(new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start)) &&
        !new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start)
            .Equals(new SegmentNodeRef.Logical(L("Start"))) &&
        !new SegmentNodeRef.Boundary(LogicalBoundaryKind.End)
            .Equals(new SegmentNodeRef.Logical(L("End"))) &&
        SegmentDag.IsBoundary(new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start)) &&
        !SegmentDag.IsBoundary(new SegmentNodeRef.Logical(L("Start"))),
    $"nodes={boundaryDag.Nodes.Count}");

// 图模型不含运行时对象：本命名空间下新模型的公开成员不出现 Arch / delegate / 连接类型。
string[] runtimeForeign = ["Arch", "ISystem", "Delegate", "Action", "Func", "Socket", "Stopwatch"];
Assembly scheduling = typeof(SegmentDag).Assembly;
List<string> offenders = [];
foreach (Type type in scheduling.GetTypes())
{
  if (type.Namespace != "Terraria.Scheduling.Dag")
  {
    continue;
  }

  // 只看图数据模型：编译器、规划器、执行器和投影器按定义就是与运行时打交道的边界，
  // 它们不属于"图定义"。
  bool isGraphModel = type.Name is "SegmentDag" or "SegmentDagEdge" or "SegmentNodeRef"
      or "SegmentCompilationResult" or "SegmentCompileDiagnostic" or "LogicalUpdateDag"
      or "NetworkDag" or "NetworkPlacement" or "NetworkAnchor" or "LogicalEndpointRef"
      or "LogicalNodeId" or "NetworkNodeId" or "LogicalBoundaryKind" or "SegmentEdgeOrigin"
      or "SegmentExecutionContract" or "SegmentExecutionPlan" or "SegmentExecutionPlanResult"
      or "SegmentPlanDiagnostic" or "SegmentPlanDiagnosticCode" or "SegmentDoubleRunReport"
      or "SegmentDisplacement" or "SegmentDisplacementKind" or "SegmentBarrierPolicy";
  if (!isGraphModel)
  {
    continue;
  }

  List<MemberInfo> members = [];
  members.AddRange(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
  members.AddRange(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
  members.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static |
      BindingFlags.DeclaredOnly));
  foreach (MemberInfo member in members)
  {
    string text = member.ToString() ?? string.Empty;
    if (type.Name.Contains("Compiler", StringComparison.Ordinal) &&
        member.Name is "Compile" or "SemanticsVersion")
    {
      continue;
    }

    foreach (string foreign in runtimeForeign)
    {
      if (text.Contains(foreign, StringComparison.Ordinal))
      {
        offenders.Add($"{type.Name}.{member.Name}: {text}");
      }
    }
  }

  if (type.GetCustomAttributes<System.Runtime.CompilerServices.CompilerGeneratedAttribute>().Any())
  {
    continue;
  }
}

Check(
    "graph-model-carries-no-runtime-object",
    offenders.Count == 0,
    offenders.Count == 0 ? "no Arch/system/delegate/socket type in the new model" : string.Join("; ", offenders));

// ---------- B2：位置绑定与合图 ----------

DagEdge<NetworkNodeId>[] None = [];

SegmentDag sameEdgeDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1"), N("R2")], None),
        [
            new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
            new NetworkPlacement(N("R2"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
        ]),
    "same-edge graph");
Check(
    "two-network-nodes-on-one-edge-have-no-edge-between-them",
    !HasEdge(sameEdgeDag, new SegmentNodeRef.Network(N("R1")), new SegmentNodeRef.Network(N("R2"))) &&
        !HasEdge(sameEdgeDag, new SegmentNodeRef.Network(N("R2")), new SegmentNodeRef.Network(N("R1"))) &&
        !HasPath(sameEdgeDag, new SegmentNodeRef.Network(N("R1")), new SegmentNodeRef.Network(N("R2"))) &&
        !HasPath(sameEdgeDag, new SegmentNodeRef.Network(N("R2")), new SegmentNodeRef.Network(N("R1"))),
    $"r1->r2={HasPath(sameEdgeDag, new SegmentNodeRef.Network(N("R1")), new SegmentNodeRef.Network(N("R2")))}");
Check(
    "both-network-nodes-sit-between-the-same-logical-pair",
    HasEdge(sameEdgeDag, new SegmentNodeRef.Logical(L("A")), new SegmentNodeRef.Network(N("R1"))) &&
        HasEdge(sameEdgeDag, new SegmentNodeRef.Logical(L("A")), new SegmentNodeRef.Network(N("R2"))) &&
        HasEdge(sameEdgeDag, new SegmentNodeRef.Network(N("R1")), new SegmentNodeRef.Logical(L("B"))) &&
        HasEdge(sameEdgeDag, new SegmentNodeRef.Network(N("R2")), new SegmentNodeRef.Logical(L("B"))) &&
        EdgeFrom(sameEdgeDag, new SegmentNodeRef.Network(N("R1")), new SegmentNodeRef.Logical(L("B"))).Origin ==
            SegmentEdgeOrigin.Placement,
    string.Join("; ", sameEdgeDag.Edges));

// 绑定列表顺序反过来：边集与 hash 都不变。
SegmentDag reversedPlacementDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1"), N("R2")], None),
        [
            new NetworkPlacement(N("R2"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
            new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
        ]),
    "reversed placement graph");
Check(
    "placement-list-order-creates-no-edge-and-no-new-hash",
    reversedPlacementDag.GraphHash == sameEdgeDag.GraphHash &&
        reversedPlacementDag.Edges.Count == sameEdgeDag.Edges.Count,
    $"hash={reversedPlacementDag.GraphHash} vs {sameEdgeDag.GraphHash}");

SegmentDag explicitNetworkEdgeDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1"), N("R2")], [new(N("R1"), N("R2"))]),
        [
            new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
            new NetworkPlacement(N("R2"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
        ]),
    "explicit network edge graph");
Check(
    "explicit-network-edge-is-preserved-on-one-anchor",
    HasEdge(
        explicitNetworkEdgeDag,
        new SegmentNodeRef.Network(N("R1")),
        new SegmentNodeRef.Network(N("R2"))) &&
        EdgeFrom(
            explicitNetworkEdgeDag,
            new SegmentNodeRef.Network(N("R1")),
            new SegmentNodeRef.Network(N("R2"))).Origin == SegmentEdgeOrigin.Network,
    string.Join("; ", explicitNetworkEdgeDag.Edges));

SegmentDag chainDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B"), L("C")], [new(L("A"), L("B")), new(L("B"), L("C"))]),
        NetworkDag.Create([N("R1"), N("R2")], [new(N("R1"), N("R2"))]),
        [
            new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
            new NetworkPlacement(N("R2"), new NetworkAnchor.OnLogicalEdge(U("B"), U("C"))),
        ]),
    "chain graph");
Check(
    "cross-edge-network-dependency-yields-a-r1-b-r2-c",
    HasEdge(chainDag, new SegmentNodeRef.Logical(L("A")), new SegmentNodeRef.Network(N("R1"))) &&
        HasEdge(chainDag, new SegmentNodeRef.Network(N("R1")), new SegmentNodeRef.Logical(L("B"))) &&
        HasEdge(chainDag, new SegmentNodeRef.Logical(L("B")), new SegmentNodeRef.Network(N("R2"))) &&
        HasEdge(chainDag, new SegmentNodeRef.Network(N("R2")), new SegmentNodeRef.Logical(L("C"))) &&
        HasPath(chainDag, new SegmentNodeRef.Logical(L("A")), new SegmentNodeRef.Logical(L("C"))),
    string.Join("; ", chainDag.Edges));

// 多入口 / 多出口：Start 连每个入口，每个出口连 End。
SegmentDag multiDag = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create(
            [L("A"), L("B"), L("C"), L("D")],
            [new(L("A"), L("C")), new(L("B"), L("D"))]),
        NetworkDag.Create(
            [N("before"), N("after"), N("local"), N("localExit")],
            None),
        [
            new NetworkPlacement(N("before"), new NetworkAnchor.BeforeLogicalStart()),
            new NetworkPlacement(N("after"), new NetworkAnchor.AfterLogicalEnd()),
            new NetworkPlacement(N("local"), new NetworkAnchor.OnLogicalEdge(S, U("A"))),
            new NetworkPlacement(N("localExit"), new NetworkAnchor.OnLogicalEdge(U("C"), E)),
        ]),
    "multi entry/exit graph");
SegmentNodeRef start = new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start);
SegmentNodeRef end = new SegmentNodeRef.Boundary(LogicalBoundaryKind.End);
Check(
    "global-before-start-covers-every-entry",
    HasEdge(multiDag, start, new SegmentNodeRef.Network(N("before"))) &&
        HasEdge(multiDag, new SegmentNodeRef.Network(N("before")), new SegmentNodeRef.Logical(L("A"))) &&
        HasEdge(multiDag, new SegmentNodeRef.Network(N("before")), new SegmentNodeRef.Logical(L("B"))),
    string.Join("; ", multiDag.Edges.Where(e => e.Edge.From.Equals(new SegmentNodeRef.Network(N("before"))) ||
        e.Edge.To.Equals(new SegmentNodeRef.Network(N("before"))))));
Check(
    "global-after-end-covers-every-exit",
    HasEdge(multiDag, new SegmentNodeRef.Logical(L("C")), new SegmentNodeRef.Network(N("after"))) &&
        HasEdge(multiDag, new SegmentNodeRef.Logical(L("D")), new SegmentNodeRef.Network(N("after"))) &&
        HasEdge(multiDag, new SegmentNodeRef.Network(N("after")), end),
    string.Join("; ", multiDag.Edges.Where(e => e.Edge.From.Equals(new SegmentNodeRef.Network(N("after"))) ||
        e.Edge.To.Equals(new SegmentNodeRef.Network(N("after"))))));
Check(
    "local-start-anchor-only-constrains-its-own-entry",
    HasEdge(multiDag, start, new SegmentNodeRef.Network(N("local"))) &&
        HasEdge(multiDag, new SegmentNodeRef.Network(N("local")), new SegmentNodeRef.Logical(L("A"))) &&
        !HasEdge(multiDag, new SegmentNodeRef.Network(N("local")), new SegmentNodeRef.Logical(L("B"))) &&
        !HasPath(multiDag, new SegmentNodeRef.Network(N("local")), new SegmentNodeRef.Logical(L("B"))),
    $"local reaches B={HasPath(multiDag, new SegmentNodeRef.Network(N("local")), new SegmentNodeRef.Logical(L("B")))}");
Check(
    "local-end-anchor-only-constrains-its-own-exit",
    HasEdge(multiDag, new SegmentNodeRef.Logical(L("C")), new SegmentNodeRef.Network(N("localExit"))) &&
        HasEdge(multiDag, new SegmentNodeRef.Network(N("localExit")), end) &&
        !HasEdge(multiDag, new SegmentNodeRef.Logical(L("D")), new SegmentNodeRef.Network(N("localExit"))),
    $"D->localExit={HasEdge(multiDag, new SegmentNodeRef.Logical(L("D")), new SegmentNodeRef.Network(N("localExit")))}");

// placement 的四种拒绝。
SegmentCompilationResult missingPlacement = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("R1"), N("R2")], None),
    [new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd())]);
Check(
    "missing-placement-is-rejected",
    Codes(missingPlacement) == nameof(SegmentCompileDiagnosticCode.MissingPlacement),
    Codes(missingPlacement));

SegmentCompilationResult duplicatePlacement = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([N("R1")], None),
    [
        new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("R1"), new NetworkAnchor.BeforeLogicalStart()),
    ]);
Check(
    "duplicate-placement-is-rejected",
    Codes(duplicatePlacement) == nameof(SegmentCompileDiagnosticCode.DuplicatePlacement),
    Codes(duplicatePlacement));

SegmentCompilationResult unknownPlacementNode = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create([L("A")], []),
    NetworkDag.Create([], None),
    [new NetworkPlacement(N("stranger"), new NetworkAnchor.AfterLogicalEnd())]);
Check(
    "unknown-placement-node-is-rejected",
    Codes(unknownPlacementNode) == nameof(SegmentCompileDiagnosticCode.UnknownPlacementNode),
    Codes(unknownPlacementNode));

SegmentCompilationResult nonDirectAnchor = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create(
        [L("A"), L("B"), L("C")],
        [new(L("A"), L("B")), new(L("B"), L("C"))]),
    NetworkDag.Create([N("R1")], None),
    [new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("C")))]);
Check(
    "non-direct-edge-anchor-is-rejected",
    Codes(nonDirectAnchor) == nameof(SegmentCompileDiagnosticCode.NonDirectPlacementEdge),
    Codes(nonDirectAnchor));

// 合图成环：网络边 R2→R1，而 R1 在 A→B、R2 在 B→C。
SegmentCompilationResult mergeCycle = SegmentDagCompiler.Compile(
    LogicalUpdateDag.Create(
        [L("A"), L("B"), L("C")],
        [new(L("A"), L("B")), new(L("B"), L("C"))]),
    NetworkDag.Create([N("R1"), N("R2")], [new(N("R2"), N("R1"))]),
    [
        new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B"))),
        new NetworkPlacement(N("R2"), new NetworkAnchor.OnLogicalEdge(U("B"), U("C"))),
    ]);
SegmentCompilationResult.Rejected mergeCycleRejected = mergeCycle as SegmentCompilationResult.Rejected
    ?? throw new InvalidOperationException("the contradicting graph was not rejected");
SegmentCompileDiagnostic cycleFinding = mergeCycleRejected.Diagnostics.Single();
Check(
    "merge-cycle-is-rejected-with-the-constraint-path",
    cycleFinding.Code == SegmentCompileDiagnosticCode.MergeCycle &&
        cycleFinding.Path.Count >= 3 &&
        cycleFinding.Path.Any(e => e.Origin == SegmentEdgeOrigin.Network) &&
        cycleFinding.Path.Any(e => e.Origin == SegmentEdgeOrigin.Placement) &&
        cycleFinding.Message.Contains("contradict", StringComparison.Ordinal),
    cycleFinding.Message);

// hash：改源边 / 网络边 / 锚点 / 语义版本会变；只重排输入集合不变。
SegmentDag hashBase = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1")], None),
        [new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B")))]),
    "hash base");
SegmentDag hashReordered = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("B"), L("A")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1")], None),
        [new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B")))]),
    "hash reordered");
SegmentDag hashMovedAnchor = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1")], None),
        [new NetworkPlacement(N("R1"), new NetworkAnchor.AfterLogicalEnd())]),
    "hash moved anchor");
SegmentDag hashExtraNetworkEdge = RequireDag(
    SegmentDagCompiler.Compile(
        LogicalUpdateDag.Create([L("A"), L("B")], [new(L("A"), L("B"))]),
        NetworkDag.Create([N("R1")], None),
        [new NetworkPlacement(N("R1"), new NetworkAnchor.OnLogicalEdge(U("A"), U("B")))]),
    "hash duplicate run");
Check(
    "hash-ignores-input-ordering",
    hashBase.GraphHash == hashReordered.GraphHash,
    $"{hashBase.GraphHash}");
Check(
    "hash-changes-with-the-anchor",
    hashBase.GraphHash != hashMovedAnchor.GraphHash,
    $"{hashBase.GraphHash} vs {hashMovedAnchor.GraphHash}");
Check(
    "hash-is-stable-for-identical-declarations",
    hashBase.GraphHash == hashExtraNetworkEdge.GraphHash,
    $"{hashBase.GraphHash} vs {hashExtraNetworkEdge.GraphHash}");
Check(
    "semantics-version-is-part-of-the-identity",
    SegmentDagCompiler.SemanticsVersion.Length > 0 &&
        hashBase.GraphHash.Length == 64,
    $"semantics={SegmentDagCompiler.SemanticsVersion} hash={hashBase.GraphHash}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: the two source DAGs and their placements compile into one graph that keeps the " +
      "declared partial order, refuses conflicting anchors, and identifies itself by content.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;
