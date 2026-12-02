using System;
using System.Collections.Generic;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Share.Entities;

namespace Terraria.Server;

/// <summary>
/// Compiles the production registrations into one <see cref="SegmentDag"/> and derives the segment
/// plan the server runs from it.
/// </summary>
/// <remarks>
/// This is the production bridge of the two-DAG batch. It is deliberately built beside the frozen
/// segmented table instead of replacing it: the bridge produces a plan, the caller compares that
/// plan with the table, and only an exact reproduction is adopted. Anything else is reported and the
/// baseline keeps running, which is what "do not replace the production plan before the double run
/// passes" means in code rather than in prose.
/// <para>
/// The logical graph is derived from the same read/write table the segmented path uses, so the two
/// paths reason about identical declarations. The network graph is empty on purpose: no network
/// work is registered as an independent scheduling unit today, and inventing one here would be a
/// behavior change disguised as a bridge.
/// </para>
/// <para>
/// Side effects: none. Reads the registration table, builds values, returns them.
/// </para>
/// </remarks>
public static class SegmentGraphScheduling
{
  /// <summary>The outcome of one bridge run.</summary>
  /// <param name="Plan">The plan to run; the baseline when the bridge is not adopted.</param>
  /// <param name="Adopted">Whether the bridge's plan replaces the baseline.</param>
  /// <param name="Dag">The compiled graph, when compilation succeeded.</param>
  /// <param name="ExecutionPlan">The derived plan, when derivation succeeded.</param>
  /// <param name="Projected">
  /// The plan the graph produced, whether or not it was adopted. The double-run comparison needs it
  /// even when the baseline keeps running, otherwise the divergence could only be reported, never
  /// measured.
  /// </param>
  /// <param name="Baseline">The frozen segmented plan this run compared against.</param>
  /// <param name="Report">One line per finding, for the startup log.</param>
  /// <remarks>
  /// 网络节点在 `adopted` 判定中只影响报告：它们不进入段计划，但必须出现在计划里，
  /// 否则 `IngressCutoff`/`Send` 这类时点就无处安放。
  /// </remarks>
  public sealed record Result(
      EcsSegmentPlan<ComponentSystemType> Plan,
      bool Adopted,
      SegmentDag? Dag,
      SegmentExecutionPlan? ExecutionPlan,
      EcsSegmentPlan<ComponentSystemType>? Projected,
      EcsSegmentPlan<ComponentSystemType> Baseline,
      IReadOnlyList<string> Report);

  /// <summary>Builds the graph, compiles it, derives the plan and compares it with the baseline.</summary>
  public static Result Build(
      IReadOnlyList<ComponentSystemType> declaredOrder,
      IReadOnlyDictionary<ComponentSystemType, (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)> dataFlow,
      IReadOnlyList<ComponentSystemType> structuralWriters,
      IReadOnlyList<ComponentSystemType> freshEntityReaders,
      EcsSegmentPlan<ComponentSystemType> baseline,
      SegmentBarrierPolicy barrierPolicy = SegmentBarrierPolicy.Latest,
      NetworkDag? network = null,
      IReadOnlyList<NetworkPlacement>? placements = null)
  {
    ArgumentNullException.ThrowIfNull(declaredOrder);
    ArgumentNullException.ThrowIfNull(dataFlow);
    ArgumentNullException.ThrowIfNull(structuralWriters);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);
    ArgumentNullException.ThrowIfNull(baseline);

    List<string> report = [];
    LogicalUpdateDag logical = LogicalUpdateDag.Create(
        declaredOrder.Select(static key => new LogicalNodeId(key.ToString())),
        DeriveEdges(declaredOrder, dataFlow, structuralWriters, freshEntityReaders));

    SegmentCompilationResult compiled = SegmentDagCompiler.Compile(
        logical,
        network ?? NetworkDag.Create([], []),
        placements ?? []);
    if (compiled is not SegmentCompilationResult.Success success)
    {
      foreach (SegmentCompileDiagnostic diagnostic in
          ((SegmentCompilationResult.Rejected)compiled).Diagnostics)
      {
        report.Add($"compile {diagnostic}");
      }

      return new Result(baseline, false, null, null, null, baseline, report.AsReadOnly());
    }

    SegmentDag dag = success.Dag;
    SegmentExecutionContract contract = SegmentExecutionContract.Create(
        structuralWriters.Select(static key => (SegmentNodeRef)new SegmentNodeRef.Logical(new LogicalNodeId(key.ToString()))),
        freshEntityReaders.Select(static key => (SegmentNodeRef)new SegmentNodeRef.Logical(new LogicalNodeId(key.ToString()))),
        barrierPolicy);

    SegmentExecutionPlanResult derived = SegmentExecutionPlanner.Plan(dag, contract);
    if (derived is not SegmentExecutionPlanResult.Success derivedSuccess)
    {
      foreach (SegmentPlanDiagnostic diagnostic in
          ((SegmentExecutionPlanResult.Rejected)derived).Diagnostics)
      {
        report.Add($"plan {diagnostic}");
      }

      return new Result(baseline, false, dag, null, null, baseline, report.AsReadOnly());
    }

    SegmentExecutionPlan plan = derivedSuccess.Plan;
    SegmentNodeRef[] executable = [.. plan.ExecutableNodes];
    Dictionary<SegmentNodeRef, ComponentSystemType> keyOf = [];
    int networkNodes = 0;
    foreach (SegmentNodeRef node in executable)
    {
      if (node is SegmentNodeRef.Network)
      {
        // 网络节点由它们自己的执行绑定承担，不进入只跑逻辑键的段计划。
        networkNodes++;
        continue;
      }

      string name = node.ToString()!;
      if (!Enum.TryParse(name, out ComponentSystemType key) || !Enum.IsDefined(key))
      {
        report.Add($"key '{name}' is a graph node without a registration");
        return new Result(baseline, false, dag, plan, null, baseline, report.AsReadOnly());
      }

      keyOf[node] = key;
    }

    if (networkNodes > 0)
    {
      report.Add(
          $"network nodes={networkNodes} bound outside the segment plan: " +
          string.Join(
              ", ",
              executable.Where(static n => n is SegmentNodeRef.Network).Select(static n => n.ToString())));
    }

    EcsSegmentPlan<ComponentSystemType> projected = SegmentPlanProjection.ToSegmentPlan(
        plan,
        keyOf,
        static node => node is SegmentNodeRef.Logical);
    IReadOnlyList<string> coverage = projected.ValidateCoverage([.. declaredOrder]);
    foreach (string finding in coverage)
    {
      report.Add($"coverage {finding}");
    }

    List<ComponentSystemType> baselineOrder = Flatten(baseline);
    List<ComponentSystemType> derivedOrder = Flatten(projected);
    int divergence = -1;
    for (int index = 0; index < Math.Min(baselineOrder.Count, derivedOrder.Count); index++)
    {
      if (baselineOrder[index] != derivedOrder[index])
      {
        divergence = index;
        break;
      }
    }

    bool sameOrder = divergence < 0 && baselineOrder.Count == derivedOrder.Count;
    bool sameBarrier = projected.BarrierAfterSegmentIndex == baseline.BarrierAfterSegmentIndex;
    if (!sameOrder)
    {
      report.Add(
          divergence < 0
              ? $"order differs in length: baseline={baselineOrder.Count} derived={derivedOrder.Count}"
              : $"order differs at {divergence}: baseline={baselineOrder[divergence]} " +
                $"derived={derivedOrder[divergence]}");
    }

    if (!sameBarrier)
    {
      report.Add(
          $"barrier differs: baseline={baseline.BarrierAfterSegmentIndex} " +
          $"derived={projected.BarrierAfterSegmentIndex}");
    }

    bool adopted = coverage.Count == 0 && sameOrder && sameBarrier;
    report.Add(
        $"dag nodes={dag.Nodes.Count} edges={dag.Edges.Count} " +
        $"layers={plan.LayerCount} width={plan.MaxWidth} " +
        $"barrierPolicy={barrierPolicy} barrierAfterLayer={plan.BarrierAfterLayerIndex} " +
        $"segments={projected.SegmentCount} " +
        $"hash={dag.GraphHash} plan={plan.PlanIdentity}");
    return new Result(
        adopted ? projected : baseline, adopted, dag, plan, projected, baseline, report.AsReadOnly());
  }

  /// <summary>
  /// Derives the logical edges from the same declarations the compiled path uses: a data edge for
  /// every writer/reader pair, plus the structural-writer to fresh-entity-reader pairs.
  /// </summary>
  private static List<DagEdge<LogicalNodeId>> DeriveEdges(
      IReadOnlyList<ComponentSystemType> declaredOrder,
      IReadOnlyDictionary<ComponentSystemType, (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)> dataFlow,
      IReadOnlyList<ComponentSystemType> structuralWriters,
      IReadOnlyList<ComponentSystemType> freshEntityReaders)
  {
    List<DagEdge<LogicalNodeId>> edges = [];
    HashSet<(ComponentSystemType From, ComponentSystemType To)> seen = [];
    foreach (ComponentSystemType writer in declaredOrder)
    {
      (IReadOnlyList<Type> _, IReadOnlyList<Type> writes) = dataFlow[writer];
      foreach (Type component in writes)
      {
        foreach (ComponentSystemType reader in declaredOrder)
        {
          if (reader == writer)
          {
            continue;
          }

          (IReadOnlyList<Type> reads, IReadOnlyList<Type> _) = dataFlow[reader];
          if (!reads.Contains(component))
          {
            continue;
          }

          if (seen.Add((writer, reader)))
          {
            edges.Add(new DagEdge<LogicalNodeId>(
                new LogicalNodeId(writer.ToString()),
                new LogicalNodeId(reader.ToString())));
          }
        }
      }
    }

    foreach (ComponentSystemType writer in structuralWriters)
    {
      foreach (ComponentSystemType reader in freshEntityReaders)
      {
        if (seen.Add((writer, reader)))
        {
          edges.Add(new DagEdge<LogicalNodeId>(
              new LogicalNodeId(writer.ToString()),
              new LogicalNodeId(reader.ToString())));
        }
      }
    }

    return edges;
  }

  private static List<ComponentSystemType> Flatten(EcsSegmentPlan<ComponentSystemType> plan)
  {
    List<ComponentSystemType> keys = [];
    for (int segment = 0; segment < plan.SegmentCount; segment++)
    {
      keys.AddRange(plan[segment]);
    }

    return keys;
  }
}