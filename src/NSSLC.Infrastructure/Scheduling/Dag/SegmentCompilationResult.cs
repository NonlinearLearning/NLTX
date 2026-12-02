using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>The closed outcome of one compilation.</summary>
/// <remarks>
/// Success carries the only executable graph; rejection carries aggregated findings and no graph at
/// all, so a caller cannot accidentally run a graph the compiler refused. Expected declaration
/// errors travel as this value; a broken compiler invariant is an exception.
/// </remarks>
public abstract record SegmentCompilationResult
{
  /// <summary>The compilation succeeded and produced this graph.</summary>
  public sealed record Success(SegmentDag Dag) : SegmentCompilationResult;

  /// <summary>The compilation was rejected; no executable graph exists.</summary>
  public sealed record Rejected : SegmentCompilationResult
  {
    private Rejected(IReadOnlyList<SegmentCompileDiagnostic> diagnostics)
    {
      Diagnostics = diagnostics;
    }

    /// <summary>Gets every finding, in the compiler's order.</summary>
    public IReadOnlyList<SegmentCompileDiagnostic> Diagnostics { get; }

    /// <summary>Creates a rejection, copying the findings.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is null.</exception>
    /// <exception cref="ArgumentException">The sequence is empty.</exception>
    public static Rejected Create(IEnumerable<SegmentCompileDiagnostic> diagnostics)
    {
      ArgumentNullException.ThrowIfNull(diagnostics);
      List<SegmentCompileDiagnostic> copy = [.. diagnostics];
      if (copy.Count == 0)
      {
        throw new ArgumentException(
            "A rejection must carry at least one diagnostic.", nameof(diagnostics));
      }

      return new Rejected(copy.AsReadOnly());
    }
  }
}
