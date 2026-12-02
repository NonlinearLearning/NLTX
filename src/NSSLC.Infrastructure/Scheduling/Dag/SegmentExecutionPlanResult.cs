using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>The closed outcome of deriving an execution plan from a compiled graph.</summary>
public abstract record SegmentExecutionPlanResult
{
  /// <summary>The graph plus its contract produced a runnable plan.</summary>
  public sealed record Success(SegmentExecutionPlan Plan) : SegmentExecutionPlanResult;

  /// <summary>No plan exists; the contract and the graph contradict each other.</summary>
  public sealed record Rejected : SegmentExecutionPlanResult
  {
    private Rejected(IReadOnlyList<SegmentPlanDiagnostic> diagnostics)
    {
      Diagnostics = diagnostics;
    }

    /// <summary>Gets every finding.</summary>
    public IReadOnlyList<SegmentPlanDiagnostic> Diagnostics { get; }

    /// <summary>Creates a rejection, copying the findings.</summary>
    /// <exception cref="ArgumentException">The sequence is empty.</exception>
    public static Rejected Create(IEnumerable<SegmentPlanDiagnostic> diagnostics)
    {
      ArgumentNullException.ThrowIfNull(diagnostics);
      List<SegmentPlanDiagnostic> copy = [.. diagnostics];
      if (copy.Count == 0)
      {
        throw new ArgumentException(
            "A rejection must carry at least one diagnostic.", nameof(diagnostics));
      }

      return new Rejected(copy.AsReadOnly());
    }
  }
}
