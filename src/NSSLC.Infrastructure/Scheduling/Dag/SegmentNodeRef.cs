namespace Terraria.Scheduling.Dag;

/// <summary>Which reserved logical boundary a compiled boundary node stands for.</summary>
public enum LogicalBoundaryKind : byte
{
  /// <summary>Everything before the logical updates.</summary>
  Start = 0,

  /// <summary>Everything after the logical updates.</summary>
  End = 1,
}

/// <summary>One node of a compiled <see cref="SegmentDag"/>.</summary>
/// <remarks>
/// The three cases are the three kinds of node the compiler can emit, and they never compare equal
/// across kinds even when the underlying ids share text. Boundary nodes exist in the graph and in
/// diagnostics but have no runtime implementation.
/// </remarks>
public abstract record SegmentNodeRef
{
  /// <summary>A logical update node.</summary>
  public sealed record Logical(LogicalNodeId Id) : SegmentNodeRef
  {
    /// <inheritdoc/>
    public override string ToString() => Id.ToString();
  }

  /// <summary>A network processing node.</summary>
  public sealed record Network(NetworkNodeId Id) : SegmentNodeRef
  {
    /// <inheritdoc/>
    public override string ToString() => Id.ToString();
  }

  /// <summary>A reserved logical boundary that the compiler maintains.</summary>
  public sealed record Boundary(LogicalBoundaryKind Kind) : SegmentNodeRef
  {
    /// <inheritdoc/>
    public override string ToString() => Kind == LogicalBoundaryKind.Start ? "Start" : "End";
  }
}
