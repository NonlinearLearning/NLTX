using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Binding;

/// <summary>The closed outcome of one <c>Add</c> call.</summary>
/// <remarks>
/// Success carries the only binding record; rejection carries aggregated findings and no record at
/// all, so a caller cannot accidentally register a binding the resolver refused. Expected
/// declaration errors travel as this value; a broken resolver invariant is an exception.
/// </remarks>
public abstract record SubgraphBindingResult
{
  /// <summary>The call resolved to exactly one checked binding.</summary>
  public sealed record Success(SubgraphBindingRecord Record) : SubgraphBindingResult;

  /// <summary>The call was rejected; nothing may be registered.</summary>
  public sealed record Rejected : SubgraphBindingResult
  {
    private Rejected(IReadOnlyList<SubgraphBindingDiagnostic> diagnostics)
    {
      Diagnostics = diagnostics;
    }

    /// <summary>Gets every finding, in the resolver's order.</summary>
    public IReadOnlyList<SubgraphBindingDiagnostic> Diagnostics { get; }

    /// <summary>Creates a rejection, copying the findings.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is null.</exception>
    /// <exception cref="ArgumentException">The sequence is empty.</exception>
    public static Rejected Create(IEnumerable<SubgraphBindingDiagnostic> diagnostics)
    {
      ArgumentNullException.ThrowIfNull(diagnostics);
      List<SubgraphBindingDiagnostic> copy = [.. diagnostics];
      if (copy.Count == 0)
      {
        throw new ArgumentException(
            "A rejection must carry at least one diagnostic.", nameof(diagnostics));
      }

      return new Rejected(copy.AsReadOnly());
    }
  }
}
