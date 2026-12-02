using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 网络节点 placement 的真实语义验证（验证类型：rule）。
//
// 生产网络图当前为空，但通信设计 §11.1 已把网络工作拆成 R0–R5 六个时点。
// 本探针用这六个时点构造一张真实形状的网络图，验证：
//
//   1. Receive 绑定 BeforeLogicalStart 时，它约束所有逻辑入口；
//   2. Forward 绑定到具体逻辑边时，只约束那条边；
//   3. Send 绑定 AfterLogicalEnd 时，它在所有逻辑出口之后；
//   4. Receive->Forward->Send 的显式网络边在跨逻辑边绑定时仍成立；
//   5. 两个无依赖的同边网络节点不互相排序；
//   6. 与逻辑 DAG 冲突时拒绝，并指出冲突路径。
//
// 这不是虚构用例：它用的就是设计文档 §11.1 的时点关系与 §7 的职责表。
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

bool HasPath(SegmentDag dag, SegmentNodeRef from, SegmentNodeRef to)
{
  HashSet<SegmentNodeRef> seen = [from];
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
      if (edge.Edge.From.Equals(current) && seen.Add(edge.Edge.To))
      {
        queue.Enqueue(edge.Edge.To);
      }
    }
  }

  return false;
}

// 逻辑图：一条玩家输入链 + 一条世界交互链，两个入口、两个出口。
LogicalUpdateDag logical = LogicalUpdateDag.Create(
    [L("PlayerInputApply"), L("MovementIntentOwner"), L("WorldInteractionCommit"), L("ItemRequestCommit")],
    [
        new(L("PlayerInputApply"), L("MovementIntentOwner")),
        new(L("WorldInteractionCommit"), L("ItemRequestCommit")),
    ]);

// 网络图：设计 §7 的三种职责，显式串行。
NetworkDag network = NetworkDag.Create(
    [N("Receive"), N("Forward"), N("Send")],
    [new(N("Receive"), N("Forward")), new(N("Forward"), N("Send"))]);

// placement：Receive 在全局开始前，Forward 绑到玩家输入边，Send 在全局结束后。
SegmentCompilationResult compiled = SegmentDagCompiler.Compile(
    logical,
    network,
    [
        new NetworkPlacement(N("Receive"), new NetworkAnchor.BeforeLogicalStart()),
        new NetworkPlacement(N("Forward"), new NetworkAnchor.OnLogicalEdge(
            U("PlayerInputApply"), U("MovementIntentOwner"))),
        new NetworkPlacement(N("Send"), new NetworkAnchor.AfterLogicalEnd()),
    ]);

SegmentDag dag = compiled is SegmentCompilationResult.Success ok
    ? ok.Dag
    : throw new InvalidOperationException(
        "rejected: " + string.Join(" | ", ((SegmentCompilationResult.Rejected)compiled).Diagnostics));

// 1. Receive 在全局开始前：它先于每个逻辑入口
Check(
    "receive-before-logical-start-precedes-every-entry",
    HasPath(dag, StartNode, Network("Receive")) &&
        HasPath(dag, Network("Receive"), Logical("PlayerInputApply")) &&
        HasPath(dag, Network("Receive"), Logical("WorldInteractionCommit")),
    "Receive is ordered before both logical entries");

// 2. Forward 只约束玩家输入边
Check(
    "forward-anchored-on-one-edge-only-constrains-that-edge",
    HasPath(dag, Logical("PlayerInputApply"), Network("Forward")) &&
        HasPath(dag, Network("Forward"), Logical("MovementIntentOwner")) &&
        !HasPath(dag, Network("Forward"), Logical("WorldInteractionCommit")),
    "Forward sits between PlayerInputApply and MovementIntentOwner and does not touch the " +
    "world-interaction chain");

// 3. Send 在所有逻辑出口之后
Check(
    "send-after-logical-end-follows-every-exit",
    HasPath(dag, Logical("MovementIntentOwner"), Network("Send")) &&
        HasPath(dag, Logical("ItemRequestCommit"), Network("Send")) &&
        HasPath(dag, Network("Send"), EndNode),
    "Send is ordered after both logical exits");

// 4. 显式网络边跨逻辑边绑定仍然成立
Check(
    "receive-forward-send-order-survives-different-anchors",
    HasPath(dag, Network("Receive"), Network("Forward")) &&
        HasPath(dag, Network("Forward"), Network("Send")) &&
        HasPath(dag, Network("Receive"), Network("Send")),
    "Receive -> Forward -> Send holds even though each is anchored differently");

// 5. 两个无依赖的同边网络节点不互相排序
SegmentCompilationResult parallel = SegmentDagCompiler.Compile(
    logical,
    NetworkDag.Create([N("SendA"), N("SendB")], []),
    [
        new NetworkPlacement(N("SendA"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("SendB"), new NetworkAnchor.AfterLogicalEnd()),
    ]);
SegmentDag parallelDag = parallel is SegmentCompilationResult.Success p
    ? p.Dag
    : throw new InvalidOperationException("parallel case rejected");
Check(
    "two-independent-send-nodes-are-not-ordered-against-each-other",
    !HasPath(parallelDag, Network("SendA"), Network("SendB")) &&
        !HasPath(parallelDag, Network("SendB"), Network("SendA")),
    "both are after the logical exits but neither precedes the other: they are parallel candidates");

// 6. 冲突：一个节点依赖"全局结束后"的节点，自己却在全局开始前
SegmentCompilationResult conflict = SegmentDagCompiler.Compile(
    logical,
    NetworkDag.Create([N("Late"), N("Early")], [new(N("Late"), N("Early"))]),
    [
        new NetworkPlacement(N("Late"), new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(N("Early"), new NetworkAnchor.BeforeLogicalStart()),
    ]);
SegmentCompilationResult.Rejected rejected = conflict as SegmentCompilationResult.Rejected
    ?? throw new InvalidOperationException("the contradicting network graph was not rejected");
SegmentCompileDiagnostic finding = rejected.Diagnostics.Single();
Check(
    "a-network-dependency-against-the-anchors-is-rejected-with-its-path",
    finding.Code == SegmentCompileDiagnosticCode.MergeCycle &&
        finding.Path.Any(e => e.Origin == SegmentEdgeOrigin.Network) &&
        finding.Path.Any(e => e.Origin == SegmentEdgeOrigin.Placement),
    finding.Message);

Console.WriteLine();
Console.WriteLine("  dag nodes=" + dag.Nodes.Count + " edges=" + dag.Edges.Count +
    " hash=" + dag.GraphHash.Substring(0, 16));
Console.WriteLine("  network nodes placed: Receive=before-start Forward=on-edge Send=after-end");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: the network timings of the communication design compile into one graph: Receive " +
      "before every entry, Forward on one edge only, Send after every exit, the declared " +
      "Receive->Forward->Send order surviving different anchors, and independent senders left " +
      "unordered.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
