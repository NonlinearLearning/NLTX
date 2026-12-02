using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Turns a <see cref="SegmentDag"/> plus an execution contract into the plan an executor runs.
/// </summary>
/// <remarks>
/// This is the executor-preparation stage the design keeps separate from compilation, and the
/// separation is load-bearing:
/// <list type="bullet">
/// <item>layering reads the edges and nothing else, so a tie-break can never be mistaken for a
/// dependency; inside one layer the order is the node order the graph was compiled with, which is
/// declaration order — the same rule the serial executor already used, kept as a tie-break and
/// never written back into the edge set;</item>
/// <item>the barrier position is derived from the two role sets instead of being supplied, so "where
/// the layers are" and "where the barrier is" cannot disagree;</item>
/// <item>the graph hash covers the graph, while <see cref="SegmentExecutionPlan.PlanIdentity"/>
/// covers graph + contract + these rules. Changing a role changes the plan identity only.</item>
/// </list>
/// <para>
/// A contradiction is a rejection, never a repair: the planner does not add a second playback point,
/// does not move a node to another layer and does not drop a role from the contract.
/// </para>
/// <para>
/// Side effects: none. Pure function of the graph and the contract.
/// </para>
/// </remarks>
public static class SegmentExecutionPlanner
{
  /// <summary>Derives the execution plan.</summary>
  /// <param name="dag">The compiled graph.</param>
  /// <param name="contract">The role declarations of the implementations.</param>
  /// <returns>The plan, or the findings that made the contract contradict the graph.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SegmentExecutionPlanResult Plan(
      SegmentDag dag,
      SegmentExecutionContract contract)
  {
    ArgumentNullException.ThrowIfNull(dag);
    ArgumentNullException.ThrowIfNull(contract);

    List<SegmentPlanDiagnostic> diagnostics = [];
    ValidateContractEntry(dag, contract.StructuralWriters, "structural writer", diagnostics);
    ValidateContractEntry(dag, contract.FreshEntityReaders, "fresh-entity reader", diagnostics);
    if (diagnostics.Count != 0)
    {
      return SegmentExecutionPlanResult.Rejected.Create(diagnostics);
    }

    Dictionary<SegmentNodeRef, int> indexOf = [];
    for (int index = 0; index < dag.Nodes.Count; index++)
    {
      indexOf[dag.Nodes[index]] = index;
    }

    int count = dag.Nodes.Count;
    int[] indegree = new int[count];
    List<List<int>> successors = [];
    for (int index = 0; index < count; index++)
    {
      successors.Add([]);
    }

    foreach (SegmentDagEdge edge in dag.Edges)
    {
      int from = indexOf[edge.Edge.From];
      int to = indexOf[edge.Edge.To];
      successors[from].Add(to);
      indegree[to]++;
    }

    int[] level = new int[count];
    Queue<int> ready = new();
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
      resolved++;
      foreach (int next in successors[current])
      {
        if (level[current] + 1 > level[next])
        {
          level[next] = level[current] + 1;
        }

        if (--indegree[next] == 0)
        {
          ready.Enqueue(next);
        }
      }
    }

    if (resolved != count)
    {
      // 合图编译已经拒绝过环；这里只可能是调用方把别的图塞了进来。
      throw new InvalidOperationException(
          "The compiled graph contains a cycle; a SegmentDag that reached an executor is always " +
          "acyclic, so the graph was built outside SegmentDagCompiler.");
    }

    Dictionary<SegmentNodeRef, int> levelOf = [];
    int layerCount = 0;
    for (int index = 0; index < count; index++)
    {
      levelOf[dag.Nodes[index]] = level[index];
      if (level[index] + 1 > layerCount)
      {
        layerCount = level[index] + 1;
      }
    }

    List<List<SegmentNodeRef>> buckets = [];
    for (int layer = 0; layer < layerCount; layer++)
    {
      buckets.Add([]);
    }

    for (int index = 0; index < count; index++)
    {
      buckets[level[index]].Add(dag.Nodes[index]);
    }

    List<IReadOnlyList<SegmentNodeRef>> layers = [];
    foreach (List<SegmentNodeRef> bucket in buckets)
    {
      bucket.Sort((left, right) => indexOf[left].CompareTo(indexOf[right]));
      layers.Add(bucket.AsReadOnly());
    }

    int afterWriters = 0;
    foreach (SegmentNodeRef writer in contract.StructuralWriters)
    {
      if (levelOf[writer] + 1 > afterWriters)
      {
        afterWriters = levelOf[writer] + 1;
      }
    }

    int beforeReaders = layerCount;
    foreach (SegmentNodeRef reader in contract.FreshEntityReaders)
    {
      if (levelOf[reader] < beforeReaders)
      {
        beforeReaders = levelOf[reader];
      }
    }

    if (beforeReaders < afterWriters)
    {
      return SegmentExecutionPlanResult.Rejected.Create(
      [
        new SegmentPlanDiagnostic(
            SegmentPlanDiagnosticCode.BarrierContradiction,
            $"no single barrier position satisfies both roles: the last structural writer needs the " +
            $"barrier after layer {afterWriters - 1}, but the first fresh-entity reader sits in " +
            $"layer {beforeReaders}. The graph and the role declarations contradict each other, " +
            "and adding a second playback point is not a repair."),
      ]);
    }

    int earliest = afterWriters;
    int latest = beforeReaders;
    int barrierAfterLayerIndex = contract.BarrierPolicy switch
    {
      SegmentBarrierPolicy.Earliest => earliest,
      SegmentBarrierPolicy.Latest => latest,
      _ => throw new InvalidOperationException(
          $"Unknown barrier policy '{contract.BarrierPolicy}'."),
    };

    List<string> derivation = [];
    if (contract.StructuralWriters.Count == 0)
    {
      derivation.Add(
          "no structural writer is declared, so the earliest valid position is before the first " +
          "layer");
    }

    if (earliest != latest)
    {
      derivation.Add(
          $"valid barrier positions span layers {earliest}..{latest}; policy " +
          $"{contract.BarrierPolicy} chose {barrierAfterLayerIndex}");
    }

    SegmentExecutionPlan plan = new(
        dag,
        layers.AsReadOnly(),
        barrierAfterLayerIndex,
        levelOf,
        ComputePlanIdentity(dag, contract, barrierAfterLayerIndex),
        derivation.AsReadOnly());
    return new SegmentExecutionPlanResult.Success(plan);
  }

  private static void ValidateContractEntry(
      SegmentDag dag,
      IReadOnlyList<SegmentNodeRef> nodes,
      string role,
      List<SegmentPlanDiagnostic> diagnostics)
  {
    foreach (SegmentNodeRef node in nodes)
    {
      if (SegmentDag.IsBoundary(node))
      {
        diagnostics.Add(new SegmentPlanDiagnostic(
            SegmentPlanDiagnosticCode.BoundaryInContract,
            $"'{node}' is a reserved boundary and cannot be declared as a {role}: it has no " +
            "implementation and is never called"));
        continue;
      }

      if (!dag.HasNode(node))
      {
        diagnostics.Add(new SegmentPlanDiagnostic(
            SegmentPlanDiagnosticCode.UnknownContractNode,
            $"{role} '{node}' is not part of the compiled graph"));
      }
    }
  }

  private static string ComputePlanIdentity(
      SegmentDag dag,
      SegmentExecutionContract contract,
      int barrierAfterLayerIndex)
  {
    List<string> lines =
    [
      SegmentExecutionContract.DerivationVersion,
      $"graph {dag.GraphHash}",
      $"barrier-policy {contract.BarrierPolicy}",
      $"barrier-after-layer {barrierAfterLayerIndex}",
    ];

    foreach (SegmentNodeRef writer in contract.StructuralWriters)
    {
      lines.Add($"writer {writer}");
    }

    foreach (SegmentNodeRef reader in contract.FreshEntityReaders)
    {
      lines.Add($"reader {reader}");
    }

    List<string> canonical = [.. lines];
    canonical.Sort(StringComparer.Ordinal);
    byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", canonical)));
    return Convert.ToHexStringLower(digest);
  }
}
