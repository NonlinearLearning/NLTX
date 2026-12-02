using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// A compiled graph laid out for execution: layers, one barrier position, and an identity of its
/// own.
/// </summary>
/// <remarks>
/// A layer is a set of nodes with the same level, so every prerequisite of every node in a layer
/// sits in an earlier layer. Two nodes in one layer have no path between them: that is a statement
/// about the model, not a promise that an executor will run them concurrently.
/// <para>
/// <see cref="ExecutionOrder"/> flattens the layers for an executor that still runs one node at a
/// time. That order is a tie-break policy, and it never becomes an edge: it is derived here and
/// nothing writes it back into <see cref="SegmentDag.Edges"/>.
/// </para>
/// <para>
/// <see cref="PlanIdentity"/> covers the graph hash, the execution contract and the derivation
/// rules. Changing a role or a barrier policy therefore changes the plan's identity without changing
/// the graph's: the two answers cannot be confused for one another.
/// </para>
/// </remarks>
public sealed class SegmentExecutionPlan
{
  private readonly Dictionary<SegmentNodeRef, int> _levelOf;

  internal SegmentExecutionPlan(
      SegmentDag dag,
      IReadOnlyList<IReadOnlyList<SegmentNodeRef>> layers,
      int barrierAfterLayerIndex,
      Dictionary<SegmentNodeRef, int> levelOf,
      string planIdentity,
      IReadOnlyList<string> diagnostics)
  {
    Dag = dag;
    Layers = layers;
    BarrierAfterLayerIndex = barrierAfterLayerIndex;
    _levelOf = levelOf;
    PlanIdentity = planIdentity;
    DerivationDiagnostics = diagnostics;

    List<SegmentNodeRef> order = [];
    foreach (IReadOnlyList<SegmentNodeRef> layer in layers)
    {
      order.AddRange(layer);
    }

    ExecutionOrder = order.AsReadOnly();
  }

  /// <summary>Gets the graph this plan was derived from.</summary>
  public SegmentDag Dag { get; }

  /// <summary>Gets the layers, earliest first; each layer is in canonical tie-break order.</summary>
  public IReadOnlyList<IReadOnlyList<SegmentNodeRef>> Layers { get; }

  /// <summary>Gets how many layers run before the barrier; equals the index of the first layer after it.</summary>
  public int BarrierAfterLayerIndex { get; }

  /// <summary>Gets the flat order a strictly serial executor would use.</summary>
  public IReadOnlyList<SegmentNodeRef> ExecutionOrder { get; }

  /// <summary>Gets the identity of this plan: graph, contract and derivation rules.</summary>
  public string PlanIdentity { get; }

  /// <summary>Gets the findings that were reported while the plan was still valid.</summary>
  public IReadOnlyList<string> DerivationDiagnostics { get; }

  /// <summary>Gets the number of layers.</summary>
  public int LayerCount => Layers.Count;

  /// <summary>Gets the widest layer: the most nodes that are parallel candidates at once.</summary>
  public int MaxWidth
  {
    get
    {
      int width = 0;
      foreach (IReadOnlyList<SegmentNodeRef> layer in Layers)
      {
        if (layer.Count > width)
        {
          width = layer.Count;
        }
      }

      return width;
    }
  }

  /// <summary>Gets the executable nodes only: every node that is not a reserved boundary.</summary>
  public IReadOnlyList<SegmentNodeRef> ExecutableNodes
  {
    get
    {
      List<SegmentNodeRef> nodes = [];
      foreach (SegmentNodeRef node in ExecutionOrder)
      {
        if (!SegmentDag.IsBoundary(node))
        {
          nodes.Add(node);
        }
      }

      return nodes.AsReadOnly();
    }
  }

  /// <summary>Gets the level of one node.</summary>
  /// <exception cref="KeyNotFoundException">The node is not part of the plan.</exception>
  public int LevelOf(SegmentNodeRef node) => _levelOf[node];

  /// <summary>Gets whether <paramref name="node"/> is at or after the barrier.</summary>
  public bool RunsAfterBarrier(SegmentNodeRef node) => LevelOf(node) >= BarrierAfterLayerIndex;

  /// <inheritdoc/>
  public override string ToString() =>
      $"layers={LayerCount} width={MaxWidth} barrierAfter={BarrierAfterLayerIndex} " +
      $"id={PlanIdentity[..12]}";
}
