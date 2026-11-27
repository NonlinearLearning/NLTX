using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Layers nodes and declared edges into execution waves.
/// </summary>
/// <remarks>
/// The level of a node is the length of the longest declared chain ending at it:
/// <c>level(n) = 1 + max(level(p) for p in predecessors)</c>, or 0 when it has none. That single
/// rule is what makes a wave safe to run in parallel and what makes every node wait for all of its
/// prerequisites rather than only for the first one that happens to finish.
/// <para>
/// Layering never invents ordering. It reads the declared edges only, and reports where those edges
/// disagree with the registration order or with the read and write sets. Two nodes in one wave have
/// no declared edge, so nothing has proven they are safe to run concurrently: that is exactly what
/// <see cref="DagDiagnosticCode.SameLayerConflict"/> reports.
/// </para>
/// </remarks>
public static class DagLayering
{
  /// <summary>Layers one graph.</summary>
  /// <param name="nodes">The nodes of this graph, in declaration order.</param>
  /// <param name="edges">The declared ordering edges. Only these constrain the levels.</param>
  /// <returns>The waves, always complete, with their diagnostics.</returns>
  public static DagLayerPlan<TKey> Lay<TKey>(
      IReadOnlyList<DagNode<TKey>> nodes,
      IReadOnlyList<DagEdge<TKey>> edges)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(nodes);
    ArgumentNullException.ThrowIfNull(edges);

    List<DagDiagnostic> diagnostics = [];

    // ① Index. Declaration order is the tie-breaker and the fallback level.
    Dictionary<TKey, int> indexOf = [];
    for (int index = 0; index < nodes.Count; index++)
    {
      if (!indexOf.TryAdd(nodes[index].Key, index))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.DuplicateNode,
            $"node '{nodes[index].Key}' is declared more than once at indexes " +
            $"{indexOf[nodes[index].Key]} and {index}; the first declaration wins"));
      }
    }

    // ② Validate declared edges.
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
            $"edge {edge.From} -> {edge.To} names '{missing}', which is not part of this graph"));
        continue;
      }

      if (from == to)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.SelfEdge,
            $"node '{edge.From}' declares an edge to itself"));
        continue;
      }

      if (!declaredSet.Add((from, to)))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.DuplicateEdge,
            $"edge {edge.From} -> {edge.To} is declared more than once"));
        continue;
      }

      declared.Add((from, to));
      if (from > to)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Warning,
            DagDiagnosticCode.OrderConflict,
            $"edge {edge.From} -> {edge.To} runs against the registration order " +
            $"({from} -> {to}); the effective order will not match the declaration"));
      }
    }

    // ③ Levels: longest declared chain. Ties fall back to declaration index, never to the key.
    int[] level = new int[nodes.Count];
    int[] indegree = new int[nodes.Count];
    List<List<int>> successors = [];
    for (int index = 0; index < nodes.Count; index++)
    {
      successors.Add([]);
    }

    foreach ((int from, int to) in declared)
    {
      successors[from].Add(to);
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

    int resolved = 0;
    while (ready.TryDequeue(out int current, out _))
    {
      resolved++;
      foreach (int next in successors[current])
      {
        if (level[current] + 1 > level[next])
        {
          level[next] = level[current] + 1;
        }

        indegree[next]--;
        if (indegree[next] == 0)
        {
          ready.Enqueue(next, next);
        }
      }
    }

    // ④ Cycle: keep the result complete by stacking the unreachable nodes in one final wave.
    if (resolved != nodes.Count)
    {
      int highest = 0;
      List<string> stuck = [];
      for (int index = 0; index < nodes.Count; index++)
      {
        if (indegree[index] > 0)
        {
          stuck.Add(nodes[index].Key.ToString()!);
        }
        else if (level[index] > highest)
        {
          highest = level[index];
        }
      }

      diagnostics.Add(new DagDiagnostic(
          DagDiagnosticSeverity.Error,
          DagDiagnosticCode.Cycle,
          $"the declared edges contain a cycle among: {string.Join(", ", stuck)}"));

      for (int index = 0; index < nodes.Count; index++)
      {
        if (indegree[index] > 0)
        {
          level[index] = highest + 1;
        }
      }
    }

    // ⑤ Waves, plus the two findings a wave list exists to surface.
    int waveCount = 0;
    for (int index = 0; index < nodes.Count; index++)
    {
      if (level[index] + 1 > waveCount)
      {
        waveCount = level[index] + 1;
      }
    }

    List<List<int>> buckets = [];
    for (int wave = 0; wave < waveCount; wave++)
    {
      buckets.Add([]);
    }

    for (int index = 0; index < nodes.Count; index++)
    {
      buckets[level[index]].Add(index);
    }

    for (int wave = 0; wave < buckets.Count; wave++)
    {
      List<int> bucket = buckets[wave];
      for (int left = 0; left < bucket.Count; left++)
      {
        for (int right = left + 1; right < bucket.Count; right++)
        {
          string? shared = SharedData(nodes[bucket[left]], nodes[bucket[right]]);
          if (shared is not null)
          {
            diagnostics.Add(new DagDiagnostic(
                DagDiagnosticSeverity.Warning,
                DagDiagnosticCode.SameLayerConflict,
                $"{nodes[bucket[left]].Key} and {nodes[bucket[right]].Key} share {shared} " +
                $"but sit in the same wave ({wave}); they cannot run in parallel and one of " +
                "them needs an edge"));
          }
        }
      }
    }

    for (int index = 0; index < nodes.Count; index++)
    {
      bool touched = false;
      foreach ((int from, int to) in declared)
      {
        if (from == index || to == index)
        {
          touched = true;
          break;
        }
      }

      if (!touched)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Info,
            DagDiagnosticCode.IsolatedNode,
            $"node '{nodes[index].Key}' has no declared edge in either direction; its level is " +
            "decided by having no prerequisites, not by a proof"));
      }
    }

    List<IReadOnlyList<TKey>> waves = [];
    Dictionary<TKey, int> levels = [];
    for (int wave = 0; wave < buckets.Count; wave++)
    {
      List<TKey> keys = [];
      foreach (int index in buckets[wave])
      {
        keys.Add(nodes[index].Key);
        levels[nodes[index].Key] = wave;
      }

      if (keys.Count > 0)
      {
        waves.Add(keys.AsReadOnly());
      }
    }

    return new DagLayerPlan<TKey>(waves.AsReadOnly(), levels, diagnostics);
  }

  /// <summary>
  /// Checks that every structural writer runs before the barrier, and every reader of a freshly
  /// created entity runs after it.
  /// </summary>
  /// <param name="plan">The layered graph.</param>
  /// <param name="structuralWriters">Nodes that create, destroy or restructure entities.</param>
  /// <param name="freshEntityReaders">Nodes that require entities created earlier in the same tick.</param>
  /// <param name="barrierWave">
  /// The wave the structural playback happens in front of; a node in this wave or later runs after it.
  /// </param>
  /// <returns>The findings; an empty list means the barrier position is consistent.</returns>
  public static IReadOnlyList<DagDiagnostic> CheckBarrier<TKey>(
      DagLayerPlan<TKey> plan,
      IReadOnlyCollection<TKey> structuralWriters,
      IReadOnlyCollection<TKey> freshEntityReaders,
      int barrierWave)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(plan);
    ArgumentNullException.ThrowIfNull(structuralWriters);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);

    List<DagDiagnostic> diagnostics = [];
    foreach (TKey writer in structuralWriters)
    {
      if (!TryLevel(plan, writer, out int level))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.UnknownNode,
            $"structural writer '{writer}' is not part of the layered graph"));
        continue;
      }

      if (level >= barrierWave)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.BarrierViolation,
            $"structural writer '{writer}' runs in wave {level}, at or after the barrier wave " +
            $"{barrierWave}; its changes can never be played back"));
      }
    }

    foreach (TKey reader in freshEntityReaders)
    {
      if (!TryLevel(plan, reader, out int level))
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.UnknownNode,
            $"fresh-entity reader '{reader}' is not part of the layered graph"));
        continue;
      }

      if (level < barrierWave)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.BarrierViolation,
            $"fresh-entity reader '{reader}' runs in wave {level}, before the barrier wave " +
            $"{barrierWave}; it cannot observe entities created this tick"));
      }
    }

    return diagnostics;
  }

  private static bool TryLevel<TKey>(DagLayerPlan<TKey> plan, TKey key, out int level)
      where TKey : notnull
  {
    try
    {
      level = plan.LevelOf(key);
      return true;
    }
    catch (KeyNotFoundException)
    {
      level = -1;
      return false;
    }
  }

  private static string? SharedData<TKey>(DagNode<TKey> left, DagNode<TKey> right)
      where TKey : notnull
  {
    foreach (Type write in left.Writes)
    {
      foreach (Type read in right.Reads)
      {
        if (write == read)
        {
          return $"{write.Name} (left writes, right reads)";
        }
      }
    }

    foreach (Type write in right.Writes)
    {
      foreach (Type read in left.Reads)
      {
        if (write == read)
        {
          return $"{write.Name} (right writes, left reads)";
        }
      }
    }

    foreach (Type write in left.Writes)
    {
      foreach (Type other in right.Writes)
      {
        if (write == other)
        {
          return $"{write.Name} (both write)";
        }
      }
    }

    return null;
  }
}
