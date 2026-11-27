using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// One row of the <see cref="EcsSegmentReport{TKey}"/>: where a key used to run and where the
/// layered plan puts it now.
/// </summary>
/// <remarks>
/// The report exists to answer one question with numbers instead of a feeling: did the layering
/// model actually change anything, or did it merely reproduce the order that was already written
/// down? A displacement of zero for every row means the edges are a copy of the old order, and the
/// plan's stop rule (D-7) says to stop there rather than replace a working schedule with a more
/// expensive way of producing the same one.
/// </remarks>
/// <typeparam name="TKey">The stable identity of one registered system.</typeparam>
public readonly record struct DagLayerDisplacement<TKey>(
    TKey Key,
    int OldSegmentIndex,
    int OldIndexInsideSegment,
    int NewLevel,
    int NewIndexInsideLevel)
    where TKey : notnull
{
  /// <summary>Gets how far this key moved in the flat execution order.</summary>
  public int Displacement =>
      FlatNewPosition - FlatOldPosition;

  /// <summary>Gets the flat position before the change.</summary>
  public int FlatOldPosition { get; init; }

  /// <summary>Gets the flat position after the change.</summary>
  public int FlatNewPosition { get; init; }

  /// <summary>Describes the row as it appears in the startup report.</summary>
  public override string ToString() =>
      $"{Key}: old=seg{OldSegmentIndex}[{OldIndexInsideSegment}] new=wave{NewLevel}[{NewIndexInsideLevel}] " +
      $"shift={Displacement:+#;-#;0}";
}

/// <summary>
/// The comparison between the segments a caller runs today and the waves a layered plan would
/// produce, as plain data.
/// </summary>
/// <remarks>
/// Side effects: none. The report is built once and only read afterwards.
/// </remarks>
/// <typeparam name="TKey">The stable identity of one registered system.</typeparam>
public sealed class EcsSegmentReport<TKey>
    where TKey : notnull
{
  private readonly List<DagLayerDisplacement<TKey>> _rows;

  internal EcsSegmentReport(List<DagLayerDisplacement<TKey>> rows)
  {
    _rows = rows;
    foreach (DagLayerDisplacement<TKey> row in _rows)
    {
      if (row.Displacement != 0)
      {
        _shifted++;
      }
    }
  }

  private readonly int _shifted;

  /// <summary>Gets one row per key, in the current segment order.</summary>
  public IReadOnlyList<DagLayerDisplacement<TKey>> Rows => _rows;

  /// <summary>Gets how many keys would move at all.</summary>
  public int ShiftedCount => _shifted;

  /// <summary>Gets whether every key would keep its current position (the D-7 stop condition).</summary>
  public bool AllDisplacementsZero => _shifted == 0;

  /// <summary>Renders the report as a header plus one line per key.</summary>
  public IReadOnlyList<string> Lines()
  {
    List<string> lines = new(_rows.Count + 1)
    {
      $"rows={_rows.Count} shifted={_shifted}"
    };
    foreach (DagLayerDisplacement<TKey> row in _rows)
    {
      lines.Add(row.ToString());
    }

    return lines;
  }
}

/// <summary>
/// Turns a layered plan into the segment plan the server actually runs, and reports what moved.
/// </summary>
/// <remarks>
/// This is a pure function of two inputs: the waves a layering produced and the set of keys that
/// write entity structure. It holds no state, reads no clock and touches no world.
/// <para>
/// The rule is the one the segmented-barrier design was built on: the barrier must come after the
/// last structural writer, so <c>k = max(level(writer))</c> and every wave up to and including
/// <c>k</c> becomes a before-barrier segment. Nothing else decides the split — in particular the
/// caller does not pass a barrier position, so the "where the segments are" and "where the barrier
/// is" answers cannot disagree.
/// </para>
/// <para>
/// Inside one wave, keys keep the order the layering gave them, which is declaration order. That is
/// the only ordering a pair of edge-free systems can have, and it is written into the contract
/// rather than left to whichever algorithm happens to run.
/// </para>
/// <para>
/// Side effects: none. Every result is fresh data.
/// </para>
/// </remarks>
public static class EcsSegmentCompiler
{
  /// <summary>
  /// Compiles waves plus the structural writers into a segment plan.
  /// </summary>
  /// <param name="layers">The waves, earliest first, each already in declaration order.</param>
  /// <param name="structuralWriters">
  /// Keys that create, destroy or restructure entities. Empty means the barrier runs before the
  /// whole tick, which is a valid but very restrictive position.
  /// </param>
  /// <param name="freshEntityReaders">
  /// Keys that require an entity created earlier in the same tick. They pull the barrier earlier:
  /// a reader that lands before the playback can never observe a same-tick creation.
  /// </param>
  /// <returns>The plan and the findings that made it questionable.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static (EcsSegmentPlan<TKey> Plan, IReadOnlyList<DagDiagnostic>) Compile<TKey>(
      DagLayerPlan<TKey> layers,
      IReadOnlyCollection<TKey> structuralWriters,
      IReadOnlyCollection<TKey> freshEntityReaders)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(layers);
    ArgumentNullException.ThrowIfNull(structuralWriters);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);

    List<DagDiagnostic> diagnostics = [];
    int barrierWave = BarrierWave(
        layers,
        structuralWriters,
        freshEntityReaders,
        diagnostics);

    List<IReadOnlyList<TKey>> beforeBarrier = [];
    List<IReadOnlyList<TKey>> afterBarrier = [];
    for (int wave = 0; wave < layers.WaveCount; wave++)
    {
      IReadOnlyList<TKey> nodes = layers.Waves[wave];
      if (nodes.Count == 0)
      {
        continue;
      }

      if (wave < barrierWave)
      {
        beforeBarrier.Add(nodes);
      }
      else
      {
        afterBarrier.Add(nodes);
      }
    }

    return (EcsSegmentPlan<TKey>.Create(beforeBarrier, afterBarrier), diagnostics);
  }

  /// <summary>
  /// Compiles waves into a plan and compares it with the segments a caller runs today.
  /// </summary>
  /// <param name="layers">The waves, earliest first.</param>
  /// <param name="current">The segments the server runs today, in order.</param>
  /// <param name="structuralWriters">Keys that restructure entities.</param>
  /// <returns>The plan, the findings and the per-key displacement report.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The two inputs do not name the same key set.</exception>
  public static (EcsSegmentPlan<TKey> Plan, IReadOnlyList<DagDiagnostic> Diagnostics,
      EcsSegmentReport<TKey> Report) CompileAndCompare<TKey>(
      DagLayerPlan<TKey> layers,
      EcsSegmentPlan<TKey> current,
      IReadOnlyCollection<TKey> structuralWriters,
      IReadOnlyCollection<TKey> freshEntityReaders)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(layers);
    ArgumentNullException.ThrowIfNull(current);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);

    (EcsSegmentPlan<TKey> plan, IReadOnlyList<DagDiagnostic> diagnostics) =
        Compile(layers, structuralWriters, freshEntityReaders);
    EcsSegmentReport<TKey> report = Compare(current, plan, layers);
    return (plan, diagnostics, report);
  }

  /// <summary>
  /// Compares two segment plans key by key using the wave levels as the "after" position.
  /// </summary>
  private static EcsSegmentReport<TKey> Compare<TKey>(
      EcsSegmentPlan<TKey> current,
      EcsSegmentPlan<TKey> next,
      DagLayerPlan<TKey> layers)
      where TKey : notnull
  {
    Dictionary<TKey, int> newFlat = Flatten(next);
    Dictionary<TKey, int> newLevel = [];
    Dictionary<TKey, int> newIndexInsideLevel = [];
    for (int wave = 0; wave < layers.WaveCount; wave++)
    {
      IReadOnlyList<TKey> nodes = layers.Waves[wave];
      for (int index = 0; index < nodes.Count; index++)
      {
        newLevel[nodes[index]] = wave;
        newIndexInsideLevel[nodes[index]] = index;
      }
    }

    List<DagLayerDisplacement<TKey>> rows = [];
    for (int segmentIndex = 0; segmentIndex < current.SegmentCount; segmentIndex++)
    {
      IReadOnlyList<TKey> segment = current[segmentIndex];
      for (int index = 0; index < segment.Count; index++)
      {
        TKey key = segment[index];
        if (!newFlat.TryGetValue(key, out int flatNew))
        {
          throw new ArgumentException(
              $"key '{key}' runs today but the layered plan does not name it.", nameof(layers));
        }

        rows.Add(new DagLayerDisplacement<TKey>(
            key,
            segmentIndex,
            index,
            newLevel[key],
            newIndexInsideLevel[key])
        {
          FlatOldPosition = FlatPosition(current, segmentIndex, index),
          FlatNewPosition = flatNew,
        });
      }
    }

    if (rows.Count != newFlat.Count)
    {
      throw new ArgumentException(
          $"the layered plan names {newFlat.Count} keys but the current plan names {rows.Count}.",
          nameof(layers));
    }

    return new EcsSegmentReport<TKey>(rows);
  }

  private static Dictionary<TKey, int> Flatten<TKey>(EcsSegmentPlan<TKey> plan)
      where TKey : notnull
  {
    Dictionary<TKey, int> positions = [];
    int flat = 0;
    for (int segmentIndex = 0; segmentIndex < plan.SegmentCount; segmentIndex++)
    {
      foreach (TKey key in plan[segmentIndex])
      {
        positions[key] = flat++;
      }
    }

    return positions;
  }

  private static int FlatPosition<TKey>(EcsSegmentPlan<TKey> plan, int segmentIndex, int index)
      where TKey : notnull
  {
    int flat = 0;
    for (int segment = 0; segment < segmentIndex; segment++)
    {
      flat += plan[segment].Count;
    }

    return flat + index;
  }

  /// <summary>
  /// Derives the wave the playback happens in front of.
  /// </summary>
  /// <remarks>
  /// Two constraints, and the earlier one wins:
  /// <list type="number">
  /// <item>every structural writer must be strictly before it, so the first allowed wave is
  /// <c>max(level(writer)) + 1</c>;</item>
  /// <item>every fresh-entity reader must be at or after it, so the last allowed wave is
  /// <c>min(level(reader))</c>.</item>
  /// </list>
  /// Taking the earlier of the two is what makes both barrier assertions hold by construction
  /// instead of by a hand-checked number. If the second bound is already below the first, the edge
  /// set and the role declarations contradict each other and no barrier position can satisfy both,
  /// so that is reported rather than resolved silently.
  /// </remarks>
  private static int BarrierWave<TKey>(
      DagLayerPlan<TKey> layers,
      IReadOnlyCollection<TKey> structuralWriters,
      IReadOnlyCollection<TKey> freshEntityReaders,
      List<DagDiagnostic> diagnostics)
      where TKey : notnull
  {
    int afterWriters = 0;
    foreach (TKey writer in structuralWriters)
    {
      int level;
      try
      {
        level = layers.LevelOf(writer);
      }
      catch (KeyNotFoundException)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.UnknownNode,
            $"structural writer '{writer}' is not part of the layered plan"));
        continue;
      }

      if (level + 1 > afterWriters)
      {
        afterWriters = level + 1;
      }
    }

    int beforeReaders = layers.WaveCount;
    foreach (TKey reader in freshEntityReaders)
    {
      int level;
      try
      {
        level = layers.LevelOf(reader);
      }
      catch (KeyNotFoundException)
      {
        diagnostics.Add(new DagDiagnostic(
            DagDiagnosticSeverity.Error,
            DagDiagnosticCode.UnknownNode,
            $"fresh-entity reader '{reader}' is not part of the layered plan"));
        continue;
      }

      if (level < beforeReaders)
      {
        beforeReaders = level;
      }
    }

    if (beforeReaders < afterWriters)
    {
      diagnostics.Add(new DagDiagnostic(
          DagDiagnosticSeverity.Error,
          DagDiagnosticCode.BarrierViolation,
          $"no barrier position satisfies both roles: the last structural writer needs wave " +
          $"{afterWriters - 1} or later, but the first fresh-entity reader sits in wave " +
          $"{beforeReaders}. The declared edges and the role sets contradict each other."));
      return afterWriters;
    }

    return Math.Min(afterWriters, beforeReaders);
  }
}
