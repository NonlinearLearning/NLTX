using System;
using System.Collections.Generic;
using Terraria.Scheduling.Dag;

namespace Terraria.Scheduling.Dag;

/// <summary>How one key's position changed between the baseline plan and the graph plan.</summary>
public enum SegmentDisplacementKind : byte
{
  /// <summary>Same segment, same index: the graph reproduced the baseline for this key.</summary>
  Unchanged = 0,

  /// <summary>Moved inside the same segment: same tick position relative to the barrier.</summary>
  WithinSegment = 1,

  /// <summary>Moved to another segment but stayed on the same side of the barrier.</summary>
  AcrossSegments = 2,

  /// <summary>Crossed the barrier: this key now runs on the other side of the structural playback.</summary>
  AcrossBarrier = 3,
}

/// <summary>One row of the double-run comparison: where a key ran and where the graph puts it.</summary>
public readonly record struct SegmentDisplacement(
    string Key,
    int BaselineSegment,
    int BaselineIndex,
    int BaselineFlat,
    int GraphSegment,
    int GraphIndex,
    int GraphFlat,
    SegmentDisplacementKind Kind)
{
  /// <summary>Gets how far the key moved in the flat order, graph minus baseline.</summary>
  public int Shift => GraphFlat - BaselineFlat;

  /// <inheritdoc/>
  public override string ToString() =>
      $"{Key}: baseline=seg{BaselineSegment}[{BaselineIndex}] " +
      $"graph=seg{GraphSegment}[{GraphIndex}] shift={Shift:+#;-#;0} {Kind}";
}

/// <summary>Compares two segment plans key by key and classifies every difference.</summary>
/// <remarks>
/// The comparison answers the one question a replacement decision needs: which keys change position,
/// and of those, which change which side of the barrier they run on. A key that only shuffles inside
/// one segment has no new ordering statement about it — the tie-break moved, the partial order did
/// not. A key that crosses the barrier is the kind of change that has to be argued for individually.
/// <para>
/// Side effects: none.
/// </para>
/// </remarks>
public static class SegmentDoubleRun
{
  /// <summary>Compares the baseline plan with the graph plan.</summary>
  /// <param name="baseline">The plan running today.</param>
  /// <param name="graph">The plan the two-DAG compilation produced.</param>
  /// <returns>One row per key, plus the aggregate counts.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">The two plans do not name the same keys.</exception>
  public static SegmentDoubleRunReport Compare<TKey>(
      EcsSegmentPlan<TKey> baseline,
      EcsSegmentPlan<TKey> graph)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(baseline);
    ArgumentNullException.ThrowIfNull(graph);

    Dictionary<TKey, (int Segment, int Index, int Flat)> baselinePositions = Flatten(baseline);
    Dictionary<TKey, (int Segment, int Index, int Flat)> graphPositions = Flatten(graph);

    List<string> missing = [];
    foreach (TKey key in baselinePositions.Keys)
    {
      if (!graphPositions.ContainsKey(key))
      {
        missing.Add(key.ToString()!);
      }
    }

    foreach (TKey key in graphPositions.Keys)
    {
      if (!baselinePositions.ContainsKey(key))
      {
        missing.Add(key.ToString()!);
      }
    }

    if (missing.Count != 0)
    {
      throw new ArgumentException(
          $"The two plans do not name the same key set: {string.Join(", ", missing)}.",
          nameof(graph));
    }

    List<SegmentDisplacement> rows = [];
    int withinSegment = 0;
    int acrossSegments = 0;
    int acrossBarrier = 0;
    foreach (KeyValuePair<TKey, (int Segment, int Index, int Flat)> entry in baselinePositions)
    {
      (int baselineSegment, int baselineIndex, int baselineFlat) = entry.Value;
      (int graphSegment, int graphIndex, int graphFlat) = graphPositions[entry.Key];
      bool baselineBeforeBarrier = baselineSegment < baseline.BarrierAfterSegmentIndex;
      bool graphBeforeBarrier = graphSegment < graph.BarrierAfterSegmentIndex;

      SegmentDisplacementKind kind;
      if (baselineSegment == graphSegment && baselineIndex == graphIndex)
      {
        kind = SegmentDisplacementKind.Unchanged;
      }
      else if (baselineBeforeBarrier != graphBeforeBarrier)
      {
        kind = SegmentDisplacementKind.AcrossBarrier;
        acrossBarrier++;
      }
      else if (baselineSegment == graphSegment)
      {
        kind = SegmentDisplacementKind.WithinSegment;
        withinSegment++;
      }
      else
      {
        kind = SegmentDisplacementKind.AcrossSegments;
        acrossSegments++;
      }

      rows.Add(new SegmentDisplacement(
          entry.Key.ToString()!,
          baselineSegment,
          baselineIndex,
          baselineFlat,
          graphSegment,
          graphIndex,
          graphFlat,
          kind));
    }

    return new SegmentDoubleRunReport(
        rows.AsReadOnly(),
        withinSegment,
        acrossSegments,
        acrossBarrier,
        PairDivergence(baselinePositions, graphPositions));
  }

  /// <summary>
  /// Counts ordered key pairs whose relative order flipped, which is the size of the actual
  /// scheduling change rather than the size of the displacement list.
  /// </summary>
  private static int PairDivergence<TKey>(
      Dictionary<TKey, (int Segment, int Index, int Flat)> baseline,
      Dictionary<TKey, (int Segment, int Index, int Flat)> graph)
      where TKey : notnull
  {
    List<TKey> keys = [.. baseline.Keys];
    int flipped = 0;
    for (int left = 0; left < keys.Count; left++)
    {
      for (int right = left + 1; right < keys.Count; right++)
      {
        int baselineOrder = baseline[keys[left]].Flat.CompareTo(baseline[keys[right]].Flat);
        int graphOrder = graph[keys[left]].Flat.CompareTo(graph[keys[right]].Flat);
        if (baselineOrder != graphOrder && baselineOrder != 0 && graphOrder != 0)
        {
          flipped++;
        }
      }
    }

    return flipped;
  }

  private static Dictionary<TKey, (int Segment, int Index, int Flat)> Flatten<TKey>(
      EcsSegmentPlan<TKey> plan)
      where TKey : notnull
  {
    Dictionary<TKey, (int Segment, int Index, int Flat)> positions = [];
    int flat = 0;
    for (int segment = 0; segment < plan.SegmentCount; segment++)
    {
      IReadOnlyList<TKey> keys = plan[segment];
      for (int index = 0; index < keys.Count; index++)
      {
        positions[keys[index]] = (segment, index, flat++);
      }
    }

    return positions;
  }
}

/// <summary>The per-key and aggregate result of a double-run comparison.</summary>
public sealed class SegmentDoubleRunReport
{
  internal SegmentDoubleRunReport(
      IReadOnlyList<SegmentDisplacement> rows,
      int withinSegment,
      int acrossSegments,
      int acrossBarrier,
      int flippedPairs)
  {
    Rows = rows;
    WithinSegmentCount = withinSegment;
    AcrossSegmentsCount = acrossSegments;
    AcrossBarrierCount = acrossBarrier;
    FlippedPairCount = flippedPairs;
  }

  /// <summary>Gets one row per key.</summary>
  public IReadOnlyList<SegmentDisplacement> Rows { get; }

  /// <summary>Gets how many keys moved inside their own segment.</summary>
  public int WithinSegmentCount { get; }

  /// <summary>Gets how many keys moved to another segment on the same side of the barrier.</summary>
  public int AcrossSegmentsCount { get; }

  /// <summary>Gets how many keys crossed the barrier; each one needs its own justification.</summary>
  public int AcrossBarrierCount { get; }

  /// <summary>Gets how many ordered key pairs swapped relative order.</summary>
  public int FlippedPairCount { get; }

  /// <summary>Gets how many keys kept their exact position.</summary>
  public int UnchangedCount => Rows.Count - WithinSegmentCount - AcrossSegmentsCount - AcrossBarrierCount;

  /// <summary>Gets whether the graph plan reproduces the baseline exactly.</summary>
  public bool IsIdentical => UnchangedCount == Rows.Count;

  /// <summary>Gets the keys that crossed the barrier, which is the review list for a replacement.</summary>
  public IReadOnlyList<SegmentDisplacement> BarrierCrossings
  {
    get
    {
      List<SegmentDisplacement> crossings = [];
      foreach (SegmentDisplacement row in Rows)
      {
        if (row.Kind == SegmentDisplacementKind.AcrossBarrier)
        {
          crossings.Add(row);
        }
      }

      return crossings.AsReadOnly();
    }
  }

  /// <summary>Renders the report as a header plus one line per changed key.</summary>
  public IReadOnlyList<string> Lines()
  {
    List<string> lines =
    [
      $"keys={Rows.Count} unchanged={UnchangedCount} within={WithinSegmentCount} " +
      $"across={AcrossSegmentsCount} barrierCrossings={AcrossBarrierCount} " +
      $"flippedPairs={FlippedPairCount}",
    ];
    foreach (SegmentDisplacement row in Rows)
    {
      if (row.Kind != SegmentDisplacementKind.Unchanged)
      {
        lines.Add(row.ToString());
      }
    }

    return lines;
  }
}
