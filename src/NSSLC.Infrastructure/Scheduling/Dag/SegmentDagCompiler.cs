using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Compiles a logical update DAG, a network DAG and per-node placements into one
/// <see cref="SegmentDag"/>.
/// </summary>
/// <remarks>
/// Pure plan construction: no world, no system call, no message, no clock. Two rules carry the whole
/// design and both are enforced here rather than documented and hoped for.
/// <list type="number">
/// <item>Two network nodes that share an anchor and have no network edge between them get no edge
/// from this compiler. Placement list order, declaration order and dictionary order can never
/// become <c>R1 → R2</c>, because a path that exists only in a tie-break is a business dependency
/// nobody declared.</item>
/// <item>A conflict is a hard rejection. The compiler never drops an explicit edge, never moves a
/// user anchor and never breaks a cycle by declaration order: it reports the cycle and every
/// constraint that formed it.</item>
/// </list>
/// <para>
/// Side effects: none. Every input is copied, every output is fresh immutable data.
/// </para>
/// </remarks>
public static class SegmentDagCompiler
{
  /// <summary>
  /// The compilation semantics this build implements. It is part of <see cref="SegmentDag.GraphHash"/>
  /// so a change of rules changes the identity of every graph compiled afterwards.
  /// </summary>
  public const string SemanticsVersion = "segment-dag/1";

  /// <summary>Compiles the two source graphs and their placements.</summary>
  /// <param name="logical">The logical update graph.</param>
  /// <param name="network">
  /// The exact network node set of this compilation. Every node in it must carry exactly one
  /// placement: a node cannot be switched off by leaving its placement out.
  /// </param>
  /// <param name="placements">The bindings; copied before use.</param>
  /// <returns>
  /// <see cref="SegmentCompilationResult.Success"/> with the only executable graph, or
  /// <see cref="SegmentCompilationResult.Rejected"/> with every finding and no graph.
  /// </returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SegmentCompilationResult Compile(
      LogicalUpdateDag logical,
      NetworkDag network,
      IEnumerable<NetworkPlacement> placements)
  {
    ArgumentNullException.ThrowIfNull(logical);
    ArgumentNullException.ThrowIfNull(network);
    ArgumentNullException.ThrowIfNull(placements);

    List<NetworkPlacement> placementList = [.. placements];
    List<SegmentCompileDiagnostic> diagnostics = [];

    Dictionary<LogicalNodeId, int> logicalIndex =
        IndexLogicalNodes(logical, diagnostics);
    Dictionary<NetworkNodeId, int> networkIndex =
        IndexNetworkNodes(network, diagnostics);

    List<(int From, int To)> logicalEdges =
        ValidateSourceEdges(logical.Edges, logicalIndex, "logical", diagnostics);
    List<(int From, int To)> networkEdges =
        ValidateSourceEdges(network.Edges, networkIndex, "network", diagnostics);

    if (logicalEdges.Count > 0)
    {
      DetectSourceCycle(logicalEdges, logical.Nodes, "logical", diagnostics);
    }

    if (networkEdges.Count > 0)
    {
      DetectSourceCycle(networkEdges, network.Nodes, "network", diagnostics);
    }

    bool[] hasIncoming = new bool[logical.Nodes.Count];
    bool[] hasOutgoing = new bool[logical.Nodes.Count];
    foreach ((int from, int to) in logicalEdges)
    {
      hasOutgoing[from] = true;
      hasIncoming[to] = true;
    }

    List<int> entries = [];
    List<int> exits = [];
    for (int index = 0; index < logical.Nodes.Count; index++)
    {
      if (!hasIncoming[index])
      {
        entries.Add(index);
      }

      if (!hasOutgoing[index])
      {
        exits.Add(index);
      }
    }

    Dictionary<NetworkNodeId, NetworkAnchor> anchorOf =
        ValidatePlacements(placementList, network, networkIndex, logical, logicalEdges, diagnostics);

    if (diagnostics.Count != 0)
    {
      return SegmentCompilationResult.Rejected.Create(diagnostics);
    }

    return Merge(
        logical,
        network,
        logicalIndex,
        networkIndex,
        logicalEdges,
        networkEdges,
        anchorOf,
        entries,
        exits);
  }

  private static Dictionary<LogicalNodeId, int> IndexLogicalNodes(
      LogicalUpdateDag logical,
      List<SegmentCompileDiagnostic> diagnostics)
  {
    Dictionary<LogicalNodeId, int> index = [];
    for (int position = 0; position < logical.Nodes.Count; position++)
    {
      LogicalNodeId id = logical.Nodes[position];
      if (!id.IsValid)
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.InvalidNodeIdentity,
            $"logical node at position {position} carries no identity"));
        continue;
      }

      if (!index.TryAdd(id, position))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.DuplicateLogicalNode,
            $"logical node '{id}' is declared at positions {index[id]} and {position}")
        {
          Nodes = [new SegmentNodeRef.Logical(id)],
        });
      }
    }

    return index;
  }

  private static Dictionary<NetworkNodeId, int> IndexNetworkNodes(
      NetworkDag network,
      List<SegmentCompileDiagnostic> diagnostics)
  {
    Dictionary<NetworkNodeId, int> index = [];
    for (int position = 0; position < network.Nodes.Count; position++)
    {
      NetworkNodeId id = network.Nodes[position];
      if (!id.IsValid)
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.InvalidNodeIdentity,
            $"network node at position {position} carries no identity"));
        continue;
      }

      if (!index.TryAdd(id, position))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.DuplicateNetworkNode,
            $"network node '{id}' is declared at positions {index[id]} and {position}")
        {
          Nodes = [new SegmentNodeRef.Network(id)],
        });
      }
    }

    return index;
  }

  private static List<(int From, int To)> ValidateSourceEdges<TKey>(
      IReadOnlyList<DagEdge<TKey>> edges,
      Dictionary<TKey, int> index,
      string graphName,
      List<SegmentCompileDiagnostic> diagnostics)
      where TKey : notnull
  {
    List<(int From, int To)> kept = [];
    HashSet<(int From, int To)> seen = [];
    foreach (DagEdge<TKey> edge in edges)
    {
      bool hasFrom = index.TryGetValue(edge.From, out int from);
      bool hasTo = index.TryGetValue(edge.To, out int to);
      if (!hasFrom || !hasTo)
      {
        string missing = !hasFrom ? edge.From.ToString()! : edge.To.ToString()!;
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.UnknownSourceEndpoint,
            $"the {graphName} graph declares edge {edge.From} -> {edge.To}, but '{missing}' is " +
            "not one of its nodes"));
        continue;
      }

      if (from == to)
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.SourceSelfEdge,
            $"the {graphName} graph declares '{edge.From}' before itself"));
        continue;
      }

      if (!seen.Add((from, to)))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.DuplicateSourceEdge,
            $"the {graphName} graph declares edge {edge.From} -> {edge.To} more than once"));
        continue;
      }

      kept.Add((from, to));
    }

    return kept;
  }

  private static void DetectSourceCycle<TKey>(
      List<(int From, int To)> edges,
      IReadOnlyList<TKey> nodes,
      string graphName,
      List<SegmentCompileDiagnostic> diagnostics)
      where TKey : notnull
  {
    int[] indegree = new int[nodes.Count];
    List<List<int>> successors = [];
    for (int index = 0; index < nodes.Count; index++)
    {
      successors.Add([]);
    }

    foreach ((int from, int to) in edges)
    {
      successors[from].Add(to);
      indegree[to]++;
    }

    Queue<int> ready = new();
    for (int index = 0; index < nodes.Count; index++)
    {
      if (indegree[index] == 0)
      {
        ready.Enqueue(index);
      }
    }

    int resolved = 0;
    while (ready.Count > 0)
    {
      int current = ready.Dequeue();
      resolved++;
      foreach (int next in successors[current])
      {
        if (--indegree[next] == 0)
        {
          ready.Enqueue(next);
        }
      }
    }

    if (resolved == nodes.Count)
    {
      return;
    }

    List<string> stuck = [];
    for (int index = 0; index < nodes.Count; index++)
    {
      if (indegree[index] > 0)
      {
        stuck.Add(nodes[index].ToString()!);
      }
    }

    diagnostics.Add(new SegmentCompileDiagnostic(
        SegmentCompileDiagnosticCode.SourceCycle,
        $"the {graphName} graph's own edges contain a cycle among: {string.Join(", ", stuck)}"));
  }

  private static Dictionary<NetworkNodeId, NetworkAnchor> ValidatePlacements(
      IReadOnlyList<NetworkPlacement> placements,
      NetworkDag network,
      Dictionary<NetworkNodeId, int> networkIndex,
      LogicalUpdateDag logical,
      List<(int From, int To)> logicalEdges,
      List<SegmentCompileDiagnostic> diagnostics)
  {
    HashSet<(LogicalEndpointRef From, LogicalEndpointRef To)> directEdges = [];
    foreach ((int from, int to) in logicalEdges)
    {
      directEdges.Add((
          new LogicalEndpointRef.Update(logical.Nodes[from]),
          new LogicalEndpointRef.Update(logical.Nodes[to])));
    }

    bool[] hasIncoming = new bool[logical.Nodes.Count];
    bool[] hasOutgoing = new bool[logical.Nodes.Count];
    foreach ((int from, int to) in logicalEdges)
    {
      hasOutgoing[from] = true;
      hasIncoming[to] = true;
    }

    for (int index = 0; index < logical.Nodes.Count; index++)
    {
      LogicalEndpointRef.Update update = new(logical.Nodes[index]);
      if (!hasIncoming[index])
      {
        directEdges.Add((new LogicalEndpointRef.Start(), update));
      }

      if (!hasOutgoing[index])
      {
        directEdges.Add((update, new LogicalEndpointRef.End()));
      }
    }

    Dictionary<NetworkNodeId, NetworkAnchor> anchorOf = [];
    HashSet<NetworkNodeId> attempted = [];
    foreach (NetworkPlacement? placement in placements)
    {
      if (placement is null)
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.MissingPlacementAnchor,
            "a placement entry is null"));
        continue;
      }

      if (!networkIndex.ContainsKey(placement.Node))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.UnknownPlacementNode,
            $"placement names network node '{placement.Node}', which this network graph does " +
            "not declare")
        {
          Anchor = placement.Anchor,
        });
        continue;
      }

      if (placement.Anchor is null)
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.MissingPlacementAnchor,
            $"network node '{placement.Node}' is placed without an anchor")
        {
          Nodes = [new SegmentNodeRef.Network(placement.Node)],
        });
        continue;
      }

      // 该节点已经被点名过：它的问题已在上面报出，不再以"缺位置"重复一遍同一个根因。
      attempted.Add(placement.Node);
      if (anchorOf.ContainsKey(placement.Node))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.DuplicatePlacement,
            $"network node '{placement.Node}' is placed more than once")
        {
          Nodes = [new SegmentNodeRef.Network(placement.Node)],
          Anchor = placement.Anchor,
        });
        continue;
      }

      if (placement.Anchor is NetworkAnchor.OnLogicalEdge onEdge &&
          !directEdges.Contains((onEdge.From, onEdge.To)))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.NonDirectPlacementEdge,
            $"network node '{placement.Node}' is anchored on {onEdge.From} -> {onEdge.To}, which " +
            "is not a direct edge of the logical graph")
        {
          Nodes = [new SegmentNodeRef.Network(placement.Node)],
          Anchor = placement.Anchor,
        });
        continue;
      }

      anchorOf[placement.Node] = placement.Anchor;
    }

    foreach (NetworkNodeId id in network.Nodes)
    {
      if (networkIndex.ContainsKey(id) && !anchorOf.ContainsKey(id) && !attempted.Contains(id))
      {
        diagnostics.Add(new SegmentCompileDiagnostic(
            SegmentCompileDiagnosticCode.MissingPlacement,
            $"network node '{id}' has no placement; a node of this compilation cannot be switched " +
            "off by leaving its placement out")
        {
          Nodes = [new SegmentNodeRef.Network(id)],
        });
      }
    }

    return anchorOf;
  }

  private static SegmentCompilationResult Merge(
      LogicalUpdateDag logical,
      NetworkDag network,
      Dictionary<LogicalNodeId, int> logicalIndex,
      Dictionary<NetworkNodeId, int> networkIndex,
      List<(int From, int To)> logicalEdges,
      List<(int From, int To)> networkEdges,
      Dictionary<NetworkNodeId, NetworkAnchor> anchorOf,
      List<int> entries,
      List<int> exits)
  {
    List<SegmentNodeRef> nodes = [];
    Dictionary<SegmentNodeRef, int> indexOf = [];
    foreach (LogicalNodeId id in logical.Nodes)
    {
      if (!logicalIndex.ContainsKey(id))
      {
        continue;
      }

      SegmentNodeRef node = new SegmentNodeRef.Logical(id);
      if (indexOf.TryAdd(node, nodes.Count))
      {
        nodes.Add(node);
      }
    }

    foreach (NetworkNodeId id in network.Nodes)
    {
      if (!networkIndex.ContainsKey(id))
      {
        continue;
      }

      SegmentNodeRef node = new SegmentNodeRef.Network(id);
      if (indexOf.TryAdd(node, nodes.Count))
      {
        nodes.Add(node);
      }
    }

    SegmentNodeRef startNode = new SegmentNodeRef.Boundary(LogicalBoundaryKind.Start);
    SegmentNodeRef endNode = new SegmentNodeRef.Boundary(LogicalBoundaryKind.End);
    indexOf[startNode] = nodes.Count;
    nodes.Add(startNode);
    indexOf[endNode] = nodes.Count;
    nodes.Add(endNode);

    List<SegmentDagEdge> edges = [];
    Dictionary<(int From, int To), SegmentDagEdge> edgeOf = [];

    void AddEdge(int from, int to, SegmentEdgeOrigin origin)
    {
      if (edgeOf.ContainsKey((from, to)))
      {
        return;
      }

      SegmentDagEdge edge = new(new DagEdge<SegmentNodeRef>(nodes[from], nodes[to]), origin);
      edgeOf[(from, to)] = edge;
      edges.Add(edge);
    }

    int LogicalNode(int position) => indexOf[new SegmentNodeRef.Logical(logical.Nodes[position])];

    int NetworkNode(NetworkNodeId id) => indexOf[new SegmentNodeRef.Network(id)];

    int EndpointIndex(LogicalEndpointRef endpoint) => endpoint switch
    {
      LogicalEndpointRef.Update update => LogicalNode(logicalIndex[update.Id]),
      LogicalEndpointRef.Start => indexOf[startNode],
      LogicalEndpointRef.End => indexOf[endNode],
      _ => throw new InvalidOperationException(
          $"Unknown logical endpoint type '{endpoint.GetType().Name}'."),
    };

    foreach ((int from, int to) in logicalEdges)
    {
      AddEdge(LogicalNode(from), LogicalNode(to), SegmentEdgeOrigin.Logical);
    }

    foreach (int entry in entries)
    {
      AddEdge(indexOf[startNode], LogicalNode(entry), SegmentEdgeOrigin.Boundary);
    }

    foreach (int exit in exits)
    {
      AddEdge(LogicalNode(exit), indexOf[endNode], SegmentEdgeOrigin.Boundary);
    }

    foreach ((int from, int to) in networkEdges)
    {
      AddEdge(
          NetworkNode(network.Nodes[from]),
          NetworkNode(network.Nodes[to]),
          SegmentEdgeOrigin.Network);
    }

    foreach (NetworkNodeId id in network.Nodes)
    {
      if (!anchorOf.TryGetValue(id, out NetworkAnchor? anchor))
      {
        continue;
      }

      int node = NetworkNode(id);
      switch (anchor)
      {
        case NetworkAnchor.OnLogicalEdge onEdge:
          AddEdge(EndpointIndex(onEdge.From), node, SegmentEdgeOrigin.Placement);
          AddEdge(node, EndpointIndex(onEdge.To), SegmentEdgeOrigin.Placement);
          break;

        case NetworkAnchor.BeforeLogicalStart:
          AddEdge(indexOf[startNode], node, SegmentEdgeOrigin.Placement);
          foreach (int entry in entries)
          {
            AddEdge(node, LogicalNode(entry), SegmentEdgeOrigin.Placement);
          }

          break;

        case NetworkAnchor.AfterLogicalEnd:
          foreach (int exit in exits)
          {
            AddEdge(LogicalNode(exit), node, SegmentEdgeOrigin.Placement);
          }

          AddEdge(node, indexOf[endNode], SegmentEdgeOrigin.Placement);
          break;
      }
    }

    List<SegmentCompileDiagnostic> cycle = FindMergeCycle(nodes, edges, edgeOf);
    if (cycle.Count != 0)
    {
      return SegmentCompilationResult.Rejected.Create(cycle);
    }

    string hash = ComputeHash(logical, network, anchorOf, SemanticsVersion);
    SegmentDag dag = new(nodes.AsReadOnly(), edges.AsReadOnly(), hash);
    return new SegmentCompilationResult.Success(dag);
  }

  private static List<SegmentCompileDiagnostic> FindMergeCycle(
      List<SegmentNodeRef> nodes,
      List<SegmentDagEdge> edges,
      Dictionary<(int From, int To), SegmentDagEdge> edgeOf)
  {
    int count = nodes.Count;
    int[] indegree = new int[count];
    List<List<int>> successors = [];
    for (int index = 0; index < count; index++)
    {
      successors.Add([]);
    }

    foreach (SegmentDagEdge edge in edges)
    {
      int from = IndexOf(nodes, edge.Edge.From);
      int to = IndexOf(nodes, edge.Edge.To);
      successors[from].Add(to);
      indegree[to]++;
    }

    Queue<int> ready = new();
    bool[] processed = new bool[count];
    for (int index = 0; index < count; index++)
    {
      if (indegree[index] == 0)
      {
        ready.Enqueue(index);
      }
    }

    int resolved = 0;
    while (ready.Count > 0)
    {
      int current = ready.Dequeue();
      processed[current] = true;
      resolved++;
      foreach (int next in successors[current])
      {
        if (--indegree[next] == 0)
        {
          ready.Enqueue(next);
        }
      }
    }

    if (resolved == count)
    {
      return [];
    }

    List<(int From, int To)> residualIncoming = [];
    int cursor = -1;
    for (int index = 0; index < count; index++)
    {
      if (processed[index])
      {
        continue;
      }

      if (cursor < 0)
      {
        cursor = index;
      }

      foreach (int predecessor in Predecessors(nodes, edges, index))
      {
        if (!processed[predecessor])
        {
          residualIncoming.Add((predecessor, index));
        }
      }
    }

    Dictionary<int, int> parentOf = [];
    foreach ((int from, int to) in residualIncoming)
    {
      parentOf[to] = from;
    }

    List<int> walk = [];
    Dictionary<int, int> stepOf = [];
    int cursorNode = cursor;
    while (!stepOf.ContainsKey(cursorNode))
    {
      stepOf[cursorNode] = walk.Count;
      walk.Add(cursorNode);
      cursorNode = parentOf[cursorNode];
    }

    List<int> cycleNodes = walk.GetRange(stepOf[cursorNode], walk.Count - stepOf[cursorNode]);
    cycleNodes.Reverse();

    List<SegmentDagEdge> path = [];
    List<string> steps = [];
    for (int index = 0; index < cycleNodes.Count; index++)
    {
      int from = cycleNodes[index];
      int to = cycleNodes[(index + 1) % cycleNodes.Count];
      SegmentDagEdge edge = edgeOf[(from, to)];
      path.Add(edge);
      steps.Add($"{nodes[from]} -> {nodes[to]} [{edge.Origin}]");
    }

    List<SegmentNodeRef> cycleRefs = [];
    foreach (int node in cycleNodes)
    {
      cycleRefs.Add(nodes[node]);
    }

    return
    [
      new SegmentCompileDiagnostic(
          SegmentCompileDiagnosticCode.MergeCycle,
          "the merged graph contains a cycle, so the placements and the declared dependencies " +
          "contradict each other: " + string.Join(", ", steps))
      {
        Nodes = cycleRefs.AsReadOnly(),
        Path = path.AsReadOnly(),
      },
    ];
  }

  private static IEnumerable<int> Predecessors(
      List<SegmentNodeRef> nodes,
      List<SegmentDagEdge> edges,
      int node)
  {
    SegmentNodeRef target = nodes[node];
    foreach (SegmentDagEdge edge in edges)
    {
      if (edge.Edge.To.Equals(target))
      {
        yield return IndexOf(nodes, edge.Edge.From);
      }
    }
  }

  private static int IndexOf(List<SegmentNodeRef> nodes, SegmentNodeRef node)
  {
    for (int index = 0; index < nodes.Count; index++)
    {
      if (nodes[index].Equals(node))
      {
        return index;
      }
    }

    throw new InvalidOperationException($"Node '{node}' is not part of the compiled node list.");
  }

  /// <summary>
  /// Hashes the two source graphs, the placements and the semantics version in canonical form.
  /// </summary>
  /// <remarks>
  /// Every collection is sorted by its canonical text before hashing, so reordering the input lists
  /// of the same declarations produces the same hash. Node and edge identity only: no executor
  /// contract, no barrier position and no implementation binding enters this value.
  /// </remarks>
  private static string ComputeHash(
      LogicalUpdateDag logical,
      NetworkDag network,
      Dictionary<NetworkNodeId, NetworkAnchor> anchorOf,
      string semanticsVersion)
  {
    List<string> lines = [semanticsVersion];

    List<string> logicalNodes = [];
    foreach (LogicalNodeId id in logical.Nodes)
    {
      if (id.IsValid)
      {
        logicalNodes.Add($"node L {id}");
      }
    }

    List<string> networkNodes = [];
    foreach (NetworkNodeId id in network.Nodes)
    {
      if (id.IsValid)
      {
        networkNodes.Add($"node N {id}");
      }
    }

    List<string> logicalEdges = [];
    foreach (DagEdge<LogicalNodeId> edge in logical.Edges)
    {
      logicalEdges.Add($"edge L {edge.From} {edge.To}");
    }

    List<string> networkEdges = [];
    foreach (DagEdge<NetworkNodeId> edge in network.Edges)
    {
      networkEdges.Add($"edge N {edge.From} {edge.To}");
    }

    List<string> placements = [];
    foreach (KeyValuePair<NetworkNodeId, NetworkAnchor> entry in anchorOf)
    {
      placements.Add($"place {entry.Key} {DescribeAnchor(entry.Value)}");
    }

    lines.AddRange(DistinctSorted(logicalNodes));
    lines.AddRange(DistinctSorted(networkNodes));
    lines.AddRange(DistinctSorted(logicalEdges));
    lines.AddRange(DistinctSorted(networkEdges));
    lines.AddRange(DistinctSorted(placements));

    byte[] payload = Encoding.UTF8.GetBytes(string.Join("\n", lines));
    byte[] digest = SHA256.HashData(payload);
    return Convert.ToHexStringLower(digest);
  }

  private static IEnumerable<string> DistinctSorted(List<string> lines)
  {
    HashSet<string> unique = [.. lines];
    List<string> sorted = [.. unique];
    sorted.Sort(StringComparer.Ordinal);
    return sorted;
  }

  private static string DescribeAnchor(NetworkAnchor anchor) => anchor switch
  {
    NetworkAnchor.OnLogicalEdge onEdge => $"edge {onEdge.From} {onEdge.To}",
    NetworkAnchor.BeforeLogicalStart => "before-start",
    NetworkAnchor.AfterLogicalEnd => "after-end",
    _ => throw new InvalidOperationException(
        $"Unknown anchor type '{anchor.GetType().Name}'."),
  };
}
