namespace Terraria.Scheduling.Dag;

/// <summary>One endpoint of a logical edge: an update node or one of the two reserved boundaries.</summary>
/// <remarks>
/// Placement anchors have to be able to reference the synthetic <c>Start → entry</c> and
/// <c>exit → End</c> edges, which no <see cref="LogicalNodeId"/> can name. A dedicated endpoint type
/// keeps the boundary distinct from any user node instead of reserving a magic string id.
/// </remarks>
public abstract record LogicalEndpointRef
{
  /// <summary>An ordinary logical update node.</summary>
  public sealed record Update(LogicalNodeId Id) : LogicalEndpointRef
  {
    /// <inheritdoc/>
    public override string ToString() => Id.ToString();
  }

  /// <summary>The global boundary before every logical update.</summary>
  public sealed record Start : LogicalEndpointRef
  {
    /// <inheritdoc/>
    public override string ToString() => "Start";
  }

  /// <summary>The global boundary after every logical update.</summary>
  public sealed record End : LogicalEndpointRef
  {
    /// <inheritdoc/>
    public override string ToString() => "End";
  }
}
