using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Binding;

/// <summary>The closed outcome of one registration attempt.</summary>
/// <remarks>
/// Registration is separate from resolution: resolving finds a subgraph in the definition, while
/// registering commits a checked contract to the sealed static information. A rejection here means
/// the commit did not happen and the registry is unchanged.
/// </remarks>
public abstract record SubgraphRegistrationResult
{
  /// <summary>The binding is now part of the registry.</summary>
  /// <param name="Record">The committed binding.</param>
  /// <param name="WasAlreadyPresent">
  /// True when an identical binding was already registered, so the call was a no-op rather than a
  /// second commit.
  /// </param>
  public sealed record Registered(SubgraphBindingRecord Record, bool WasAlreadyPresent)
      : SubgraphRegistrationResult;

  /// <summary>The commit was refused; the registry keeps its previous contents.</summary>
  public sealed record Rejected : SubgraphRegistrationResult
  {
    private Rejected(IReadOnlyList<SubgraphBindingDiagnostic> diagnostics)
    {
      Diagnostics = diagnostics;
    }

    /// <summary>Gets every finding, in the registry's order.</summary>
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
