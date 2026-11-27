using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Compiles nodes and declared ordering edges into one execution order.
/// </summary>
/// <remarks>
/// The compiler never invents ordering. It sorts by the declared edges only, and reports where
/// those edges disagree with the read and write sets. That disagreement is the product: an edge
/// backed by data can later be derived instead of written down, an edge with no data is a control
/// dependency that has to justify itself, and a data edge that was never declared means the
/// current order is accidental.
/// <para>
/// Six steps, all finished before the method returns:
/// index the nodes, validate the declared edges, derive the data edges, diff both sets, sort, and
/// report isolated nodes.
/// </para>
/// </remarks>
public static class DagCompiler
{
  /// <summary>Compiles one graph.</summary>
  /// <param name="nodes">The nodes of this graph, in declaration order.</param>
  /// <param name="edges">The declared ordering edges. Only these constrain the order.</param>
  /// <returns>The compiled schedule, always complete, with its diagnostics.</returns>
  public static DagSchedule<TKey> Compile<TKey>(
      IReadOnlyList<DagNode<TKey>> nodes,
      IReadOnlyList<DagEdge<TKey>> edges)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(nodes);
    ArgumentNullException.ThrowIfNull(edges);

    List<DagDiagnostic> diagnostics = [];

    // ① Node index. Declaration order is the only tie-breaker, so the index is the order.
    Dictionary<TKey, int> indexOf = [];
    for (int index = 0; index < nodes.Count; index++)
    {
      if (!indexOf.TryAdd(nodes[index].Key, index))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.DuplicateNode,
            $"node '${nodes[index].Key}' is declared more than once at indexes " +
            $"${indexOf[nodes[index].Key]} and ${index}; the first declaration wins"));
      }
    }

    // ② Declared edges: drop the ones that cannot be honoured, keep the rest in order.
    List<(int From, int To)> declared = [];
    HashSet<(int From, int To)> declaredSet = [];
    foreach (DagEdge<TKey> edge in edges)
    {
      bool hasFrom = indexOf.TryGetValue(edge.From, out int from);
      bool hasTo = indexOf.TryGetValue(edge.To, out int to);
      if (!hasFrom || !hasTo)
      {
        string missing = !hasFrom ? edge.From.ToString()! : edge.To.ToString()!;
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.UnknownNode,
            $"edge ${edge.From} -> ${edge.To} names '${missing}', which is not part of this graph"));
        continue;
      }

      if (from == to)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.SelfEdge,
            $"node '${edge.From}' declares an edge to itself"));
        continue;
      }

      if (!declaredSet.Add((from, to)))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.DuplicateEdge,
            $"edge ${edge.From} -> ${edge.To} is declared more than once"));
        continue;
      }

      declared.Add((from, to));
    }

    // ③ Data edges, derived from the read and write sets. Evidence only, never used to sort.
    HashSet<Type>[] writes = new HashSet<Type>[nodes.Count];
    for (int index = 0; index < nodes.Count; index++)
    {
      writes[index] = [.. nodes[index].Writes];
    }

    List<(int From, int To, Type Data)> derived = [];
    HashSet<(int From, int To)> derivedSet = [];
    for (int writer = 0; writer < nodes.Count; writer++)
    {
      if (writes[writer].Count == 0)
      {
        continue;
      }

      for (int reader = 0; reader < nodes.Count; reader++)
      {
        if (writer == reader)
        {
          continue;
        }

        Type? shared = null;
        foreach (Type read in nodes[reader].Reads)
        {
          if (writes[writer].Contains(read))
          {
            shared = read;
            break;
          }
        }

        if (shared is not null && derivedSet.Add((writer, reader)))
        {
          derived.Add((writer, reader, shared));
        }
      }
    }

    // ④ Diff the two sets. This is the deliverable of the compile.
    foreach ((int from, int to) in declared)
    {
      if (derivedSet.Contains((from, to)))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Info,
            DagDiagnosticCode.DeclaredDataEdge,
            $"${nodes[from].Key} -> ${nodes[to].Key} is declared and backed by [" +
            $"${DescribeShared(nodes, writes, from, to)}]"));
      }
      else
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Info,
            DagDiagnosticCode.ControlEdge,
            $"${nodes[from].Key} -> ${nodes[to].Key} is declared with no shared data; " +
            $"it is a control dependency"));
      }
    }

    foreach ((int from, int to, Type data) in derived)
    {
      if (!declaredSet.Contains((from, to)))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Warning,
            DagDiagnosticCode.UnorderedDataEdge,
            $"${nodes[from].Key} writes ${data.Name} and ${nodes[to].Key} reads it, but no " +
            $"edge is declared; their order currently comes from declaration index alone"));
      }
    }

    // ⑤ Sort. Declared edges only; ties fall back to declaration index, never to the key value.
    List<List<int>> outgoing = [];
    int[] indegree = new int[nodes.Count];
    for (int index = 0; index < nodes.Count; index++)
    {
      outgoing.Add([]);
    }

    foreach ((int from, int to) in declared)
    {
      outgoing[from].Add(to);
      indegree[to]++;
    }

    PriorityQueue<int, int> ready = new();
    for (int index = 0; index < nodes.Count; index++)
    {
      if (indegree[index] == 0)
      {
        ready.Enqueue(index, index);
      }
    }

    List<TKey> order = [];
    while (ready.TryDequeue(out int current, out _))
    {
      order.Add(nodes[current].Key);
      foreach (int next in outgoing[current])
      {
        indegree[next]--;
        if (indegree[next] == 0)
        {
          ready.Enqueue(next, next);
        }
      }
    }

    if (order.Count != nodes.Count)
    {
      List<string> stuck = [];
      for (int index = 0; index < nodes.Count; index++)
      {
        if (indegree[index] > 0)
        {
          stuck.Add(nodes[index].Key.ToString()!);
        }
      }

      diagnostics.Add(new DagDiagnostic(
          DagDiagnosticSeverity.Error,
          DagDiagnosticCode.Cycle,
          $"the declared edges contain a cycle among: ${string.Join(", ", stuck)}"));

      // Keep the result complete so a caller never handles a partial order.
      for (int index = 0; index < nodes.Count; index++)
      {
        if (indegree[index] > 0)
        {
          order.Add(nodes[index].Key);
        }
      }
    }

    // ⑥ Isolated nodes: their position is decided by declaration index and nothing else.
    bool[] touched = new bool[nodes.Count];
    foreach ((int from, int to) in declared)
    {
      touched[from] = true;
      touched[to] = true;
    }

    for (int index = 0; index < nodes.Count; index++)
    {
      if (!touched[index])
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Warning,
            DagDiagnosticCode.IsolatedNode,
            $"${nodes[index].Key} shares no declared edge with any other node; its position is " +
            $"decided by declaration order alone"));
      }
    }

    List<DagEdge<TKey>> declaredResult = [];
    foreach ((int from, int to) in declared)
    {
      declaredResult.Add(new DagEdge<TKey>(nodes[from].Key, nodes[to].Key));
    }

    List<DagEdge<TKey>> derivedResult = [];
    foreach ((int from, int to, _) in derived)
    {
      derivedResult.Add(new DagEdge<TKey>(nodes[from].Key, nodes[to].Key));
    }

    return new DagSchedule<TKey>(order, declaredResult, derivedResult, diagnostics);
  }

  /// <summary>Names the shared data behind a declared edge, for the diagnostic message.</summary>
  private static string DescribeShared<TKey>(
      IReadOnlyList<DagNode<TKey>> nodes,
      HashSet<Type>[] writes,
      int from,
      int to)
      where TKey : notnull
  {
    List<string> shared = [];
    foreach (Type read in nodes[to].Reads)
    {
      if (writes[from].Contains(read))
      {
        shared.Add(read.Name);
      }
    }

    return shared.Count == 0 ? "nothing" : string.Join(", ", shared);
  }
}
