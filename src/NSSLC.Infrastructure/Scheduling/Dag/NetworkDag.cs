using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>A network processing graph as declared: nodes plus their own dependencies.</summary>
/// <remarks>
/// Same contract as <see cref="LogicalUpdateDag"/>: copy the input, expose it read-only, and leave
/// validation to the compiler. There is no implicit global <c>Start</c> / <c>End</c> here and no
/// implicit edge from a node's name: an entry or exit of this graph is simply a node whose own
/// edges say so.
/// </remarks>
public sealed class NetworkDag
{
  private NetworkDag(
      IReadOnlyList<NetworkNodeId> nodes,
      IReadOnlyList<DagEdge<NetworkNodeId>> edges)
  {
    Nodes = nodes;
    Edges = edges;
  }

  /// <summary>Gets the declared nodes, in declaration order.</summary>
  public IReadOnlyList<NetworkNodeId> Nodes { get; }

  /// <summary>Gets the declared edges; each means <c>From</c> runs before <c>To</c>.</summary>
  public IReadOnlyList<DagEdge<NetworkNodeId>> Edges { get; }

  /// <summary>Creates a declaration, copying both inputs.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static NetworkDag Create(
      IEnumerable<NetworkNodeId> nodes,
      IEnumerable<DagEdge<NetworkNodeId>> edges)
  {
    ArgumentNullException.ThrowIfNull(nodes);
    ArgumentNullException.ThrowIfNull(edges);

    List<NetworkNodeId> nodeCopy = [.. nodes];
    List<DagEdge<NetworkNodeId>> edgeCopy = [.. edges];
    return new NetworkDag(nodeCopy.AsReadOnly(), edgeCopy.AsReadOnly());
  }
}
