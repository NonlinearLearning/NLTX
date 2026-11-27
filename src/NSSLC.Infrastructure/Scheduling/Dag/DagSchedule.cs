using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// The result of compiling nodes and declared edges into one execution order.
/// </summary>
/// <remarks>
/// <see cref="Order"/> is always complete: when the declared edges cannot be sorted, the remaining
/// nodes keep their declaration order at the end so a caller never has to handle a partial list.
/// <see cref="HasErrors"/> tells whether that order is trustworthy.
/// </remarks>
public sealed class DagSchedule<TKey>
    where TKey : notnull
{
  internal DagSchedule(
      IReadOnlyList<TKey> order,
      IReadOnlyList<DagEdge<TKey>> declaredEdges,
      IReadOnlyList<DagEdge<TKey>> derivedEdges,
      IReadOnlyList<DagDiagnostic> diagnostics)
  {
    Order = order;
    DeclaredEdges = declaredEdges;
    DerivedEdges = derivedEdges;
    Diagnostics = diagnostics;
  }

  /// <summary>Gets the full execution order. Unordered nodes keep their declaration order.</summary>
  public IReadOnlyList<TKey> Order { get; }

  /// <summary>Gets the edges that actually constrained <see cref="Order"/>.</summary>
  public IReadOnlyList<DagEdge<TKey>> DeclaredEdges { get; }

  /// <summary>
  /// Gets the edges implied by the read and write sets. These are evidence only; they never
  /// constrained <see cref="Order"/>.
  /// </summary>
  public IReadOnlyList<DagEdge<TKey>> DerivedEdges { get; }

  /// <summary>Gets every finding produced while compiling.</summary>
  public IReadOnlyList<DagDiagnostic> Diagnostics { get; }

  /// <summary>Gets whether any diagnostic is an error.</summary>
  public bool HasErrors
  {
    get
    {
      foreach (DagDiagnostic diagnostic in Diagnostics)
      {
        if (diagnostic.Severity == DagDiagnosticSeverity.Error)
        {
          return true;
        }
      }

      return false;
    }
  }
}
