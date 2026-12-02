using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Dag;

/// <summary>The compiled mixed graph: the single ordering input an executor may read.</summary>
/// <remarks>
/// It is a product, not a third source. <see cref="Nodes"/> and <see cref="Edges"/> are the complete
/// partial order; the executor may derive ready sets or layers from them but must not write a
/// derived tie-break sequence back into the edge set.
/// <para>
/// <see cref="GraphHash"/> covers both source graphs, every placement and the compiler semantics
/// version in a canonical form that ignores input list order. Execution contracts, barrier policy
/// and implementation bindings belong to the derived plan identity instead: changing them cannot
/// silently make the same graph mean something else.
/// </para>
/// </remarks>
public sealed class SegmentDag
{
  private readonly HashSet<SegmentNodeRef> _nodes;

  internal SegmentDag(
      IReadOnlyList<SegmentNodeRef> nodes,
      IReadOnlyList<SegmentDagEdge> edges,
      string graphHash)
  {
    Nodes = nodes;
    Edges = edges;
    GraphHash = graphHash;
    _nodes = [.. nodes];
  }

  /// <summary>Gets every node, logical then network then the two boundaries.</summary>
  public IReadOnlyList<SegmentNodeRef> Nodes { get; }

  /// <summary>Gets every edge of the merged partial order, with the declaration behind it.</summary>
  public IReadOnlyList<SegmentDagEdge> Edges { get; }

  /// <summary>Gets the canonical graph hash.</summary>
  public string GraphHash { get; }

  /// <summary>Gets whether <paramref name="node"/> is part of this graph.</summary>
  public bool HasNode(SegmentNodeRef node) => _nodes.Contains(node);

  /// <summary>Gets whether <paramref name="node"/> is a non-executable boundary.</summary>
  public static bool IsBoundary(SegmentNodeRef node) => node is SegmentNodeRef.Boundary;

  /// <summary>Gets the bare edge set, without the origin annotation.</summary>
  public IReadOnlyList<DagEdge<SegmentNodeRef>> DependencyEdges
  {
    get
    {
      List<DagEdge<SegmentNodeRef>> edges = new(Edges.Count);
      foreach (SegmentDagEdge edge in Edges)
      {
        edges.Add(edge.Edge);
      }

      return edges;
    }
  }

  /// <inheritdoc/>
  public override string ToString() =>
      $"nodes={Nodes.Count} edges={Edges.Count} hash={GraphHash}";
}
