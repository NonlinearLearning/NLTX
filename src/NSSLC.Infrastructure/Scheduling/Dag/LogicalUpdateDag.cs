using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>A logical update graph as declared: nodes plus their own dependencies.</summary>
/// <remarks>
/// The type only wraps a declaration. It copies both inputs so a caller cannot change the graph
/// after handing it over, and it does not validate: duplicate nodes, dangling endpoints and cycles
/// are reported by <see cref="SegmentDagCompiler"/> as a rejected compilation, because a source
/// graph that cannot be honoured is a diagnostic, not an exception thrown at construction.
/// <para>
/// The node order is kept because it is the only available tie-break inside one parallel group. It
/// is not a dependency and never enters the graph hash.
/// </para>
/// </remarks>
public sealed class LogicalUpdateDag
{
  private LogicalUpdateDag(
      IReadOnlyList<LogicalNodeId> nodes,
      IReadOnlyList<DagEdge<LogicalNodeId>> edges)
  {
    Nodes = nodes;
    Edges = edges;
  }

  /// <summary>Gets the declared nodes, in declaration order.</summary>
  public IReadOnlyList<LogicalNodeId> Nodes { get; }

  /// <summary>Gets the declared edges; each means <c>From</c> runs before <c>To</c>.</summary>
  public IReadOnlyList<DagEdge<LogicalNodeId>> Edges { get; }

  /// <summary>Creates a declaration, copying both inputs.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static LogicalUpdateDag Create(
      IEnumerable<LogicalNodeId> nodes,
      IEnumerable<DagEdge<LogicalNodeId>> edges)
  {
    ArgumentNullException.ThrowIfNull(nodes);
    ArgumentNullException.ThrowIfNull(edges);

    List<LogicalNodeId> nodeCopy = [.. nodes];
    List<DagEdge<LogicalNodeId>> edgeCopy = [.. edges];
    return new LogicalUpdateDag(nodeCopy.AsReadOnly(), edgeCopy.AsReadOnly());
  }
}
