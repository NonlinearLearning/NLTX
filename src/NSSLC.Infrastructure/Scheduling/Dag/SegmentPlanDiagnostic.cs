namespace Terraria.Scheduling.Dag;

/// <summary>Stable identity of one reason a compiled graph has no runnable plan.</summary>
/// <remarks>
/// Append-only, like every other diagnostic code in this directory: a new finding gets a new member
/// and an existing member never changes meaning.
/// </remarks>
public enum SegmentPlanDiagnosticCode : byte
{
  /// <summary>The execution contract names a node the graph does not compile.</summary>
  UnknownContractNode = 0,

  /// <summary>The execution contract names a reserved boundary, which is not executable.</summary>
  BoundaryInContract = 1,

  /// <summary>No single barrier position satisfies the writers and the readers.</summary>
  BarrierContradiction = 2,
}

/// <summary>One finding about a graph that could not be turned into a runnable plan.</summary>
public sealed record SegmentPlanDiagnostic(
    SegmentPlanDiagnosticCode Code,
    string Message)
{
  /// <inheritdoc/>
  public override string ToString() => $"{Code} {Message}";
}
