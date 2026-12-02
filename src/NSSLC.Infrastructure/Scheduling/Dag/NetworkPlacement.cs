namespace Terraria.Scheduling.Dag;

/// <summary>Where one network node sits relative to the logical updates.</summary>
/// <remarks>
/// The anchor decides position only. It says nothing about the order of two network nodes that
/// share an anchor; that order comes from the network DAG or does not exist.
/// </remarks>
public abstract record NetworkAnchor
{
  /// <summary>The node runs strictly between the two endpoints of one direct logical edge.</summary>
  /// <remarks>
  /// The pair must name an edge that exists in the source graph, or a generated
  /// <c>Start → entry</c> / <c>exit → End</c> edge. A transitive path is not an edge here.
  /// </remarks>
  public sealed record OnLogicalEdge(LogicalEndpointRef From, LogicalEndpointRef To) : NetworkAnchor
  {
    /// <inheritdoc/>
    public override string ToString() => $"edge({From} -> {To})";
  }

  /// <summary>The node runs before every logical entry node.</summary>
  public sealed record BeforeLogicalStart : NetworkAnchor
  {
    /// <inheritdoc/>
    public override string ToString() => "before-start";
  }

  /// <summary>The node runs after every logical exit node.</summary>
  public sealed record AfterLogicalEnd : NetworkAnchor
  {
    /// <inheritdoc/>
    public override string ToString() => "after-end";
  }
}

/// <summary>Binds one network node to one anchor.</summary>
/// <remarks>
/// Placement is a separate declaration from the network DAG on purpose: the network topology stays
/// reusable and the bindings can be reviewed on their own.
/// </remarks>
public sealed record NetworkPlacement(NetworkNodeId Node, NetworkAnchor Anchor);
