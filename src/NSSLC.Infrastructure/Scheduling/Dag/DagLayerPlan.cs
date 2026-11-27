using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// The result of layering nodes and declared edges into execution waves.
/// </summary>
/// <remarks>
/// A wave is a set of nodes with the same level: every prerequisite of every node in a wave lies in
/// an earlier wave, so a wave may be executed in parallel and the next wave may start only after
/// the whole current wave finishes. Waves are ordered; each wave keeps declaration order inside.
/// <para>
/// The plan is always complete: nodes that a cycle keeps unreachable are placed in a final wave, so
/// a caller never has to handle a partial wave list. <see cref="HasErrors"/> says whether the waves
/// mean anything.
/// </para>
/// </remarks>
/// <typeparam name="TKey">The stable identity of one node.</typeparam>
public sealed class DagLayerPlan<TKey>
    where TKey : notnull
{
  private readonly Dictionary<TKey, int> _levels;

  internal DagLayerPlan(
      IReadOnlyList<IReadOnlyList<TKey>> waves,
      Dictionary<TKey, int> levels,
      IReadOnlyList<DagDiagnostic> diagnostics)
  {
    Waves = waves;
    _levels = levels;
    Diagnostics = diagnostics;
  }

  /// <summary>Gets the waves, earliest first. Each wave is itself in declaration order.</summary>
  public IReadOnlyList<IReadOnlyList<TKey>> Waves { get; }

  /// <summary>Gets every finding produced while layering.</summary>
  public IReadOnlyList<DagDiagnostic> Diagnostics { get; }

  /// <summary>Gets the number of waves, which equals the critical path length in nodes.</summary>
  public int WaveCount => Waves.Count;

  /// <summary>Gets the widest wave size; this is the most systems one wave can run at once.</summary>
  public int MaxWidth
  {
    get
    {
      int width = 0;
      foreach (IReadOnlyList<TKey> wave in Waves)
      {
        if (wave.Count > width)
        {
          width = wave.Count;
        }
      }

      return width;
    }
  }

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

  /// <summary>Gets the level of one node.</summary>
  /// <exception cref="KeyNotFoundException">The key is not part of the layered node set.</exception>
  public int LevelOf(TKey key) => _levels[key];
}
