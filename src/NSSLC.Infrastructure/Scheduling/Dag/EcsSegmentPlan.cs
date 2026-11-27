using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// The execution contract of one tick: an ordered list of segments and the single point where the
/// structural barrier runs.
/// </summary>
/// <remarks>
/// A segment is an ordered list of keys. There is deliberately no <c>Order</c> field: the position
/// in <see cref="Segments"/> is the order, because a second order field is a second source of truth
/// that can disagree with the list it belongs to.
/// <para>
/// The barrier sits between <see cref="BeforeBarrier"/> and <see cref="AfterBarrier"/>. It is not an
/// input: <see cref="BarrierAfterSegmentIndex"/> is derived from the number of before-barrier
/// segments, so a caller cannot describe "where the segments are" and "where the barrier is" in two
/// inconsistent ways.
/// </para>
/// <para>
/// Inside one segment the order is the order the keys are listed. That is the same rule as
/// declaration order, written into the contract instead of being implied by an implementation
/// detail: two keys with no edge between them have no other ordering principle, and a tick that
/// cannot be replayed is not a tick.
/// </para>
/// <para>
/// Side effects: none. The plan is immutable data built once, read every tick.
/// </para>
/// </remarks>
/// <typeparam name="TKey">The stable identity of one registered system.</typeparam>
public sealed class EcsSegmentPlan<TKey>
    where TKey : notnull
{
  private readonly IReadOnlyList<IReadOnlyList<TKey>> _segments;
  private readonly HashSet<TKey> _keys;

  private EcsSegmentPlan(
      IReadOnlyList<IReadOnlyList<TKey>> beforeBarrier,
      IReadOnlyList<IReadOnlyList<TKey>> afterBarrier)
  {
    BeforeBarrier = beforeBarrier;
    AfterBarrier = afterBarrier;
    List<IReadOnlyList<TKey>> segments = new(beforeBarrier.Count + afterBarrier.Count);
    segments.AddRange(beforeBarrier);
    segments.AddRange(afterBarrier);
    _segments = segments.AsReadOnly();
    _keys = [];
    foreach (IReadOnlyList<TKey> segment in _segments)
    {
      foreach (TKey key in segment)
      {
        _keys.Add(key);
      }
    }
  }

  /// <summary>Gets the segments that run before the barrier, in order.</summary>
  public IReadOnlyList<IReadOnlyList<TKey>> BeforeBarrier { get; }

  /// <summary>Gets the segments that run after the barrier, in order.</summary>
  public IReadOnlyList<IReadOnlyList<TKey>> AfterBarrier { get; }

  /// <summary>Gets every segment, before-barrier first.</summary>
  public IReadOnlyList<IReadOnlyList<TKey>> Segments => _segments;

  /// <summary>Gets how many segments one tick runs.</summary>
  public int SegmentCount => _segments.Count;

  /// <summary>
  /// Gets the index of the first segment that runs after the barrier; equals the number of
  /// before-barrier segments.
  /// </summary>
  /// <remarks>
  /// <c>0</c> means the barrier is at the very front of the tick (nothing may buffer structure
  /// before it), and <see cref="SegmentCount"/> means the barrier is at the very end.
  /// </remarks>
  public int BarrierAfterSegmentIndex => BeforeBarrier.Count;

  /// <summary>Gets the keys of one segment, in run order.</summary>
  public IReadOnlyList<TKey> this[int segmentIndex] => _segments[segmentIndex];

  /// <summary>Gets whether the plan names <paramref name="key"/> in any segment.</summary>
  public bool ContainsKey(TKey key) => _keys.Contains(key);

  /// <summary>
  /// Creates a plan from before-barrier and after-barrier segments.
  /// </summary>
  /// <param name="beforeBarrier">Segments that run before the barrier, in order.</param>
  /// <param name="afterBarrier">Segments that run after the barrier, in order.</param>
  /// <exception cref="ArgumentException">
  /// A segment is null or empty, a segment repeats a key inside itself, or two segments name the
  /// same key. An empty segment is rejected rather than dropped: a caller that wrote one is
  /// describing an intent the plan cannot represent.
  /// </exception>
  public static EcsSegmentPlan<TKey> Create(
      IEnumerable<IReadOnlyList<TKey>> beforeBarrier,
      IEnumerable<IReadOnlyList<TKey>> afterBarrier)
  {
    ArgumentNullException.ThrowIfNull(beforeBarrier);
    ArgumentNullException.ThrowIfNull(afterBarrier);
    IReadOnlyList<IReadOnlyList<TKey>> before = CopySegments(beforeBarrier, nameof(beforeBarrier));
    IReadOnlyList<IReadOnlyList<TKey>> after = CopySegments(afterBarrier, nameof(afterBarrier));

    HashSet<TKey> seen = [];
    int total = 0;
    for (int segment = 0; segment < before.Count; segment++)
    {
      ValidateSegment(before[segment], segment, isBeforeBarrier: true, seen);
      total += before[segment].Count;
    }

    for (int segment = 0; segment < after.Count; segment++)
    {
      ValidateSegment(after[segment], before.Count + segment, isBeforeBarrier: false, seen);
      total += after[segment].Count;
    }

    _ = total;
    return new EcsSegmentPlan<TKey>(before, after);
  }

  /// <summary>
  /// Proves that the plan names every expected key exactly once and nothing else.
  /// </summary>
  /// <param name="expectedKeys">The keys a caller is about to build systems for.</param>
  /// <returns>The findings; empty means the plan covers the expected set exactly.</returns>
  public IReadOnlyList<string> ValidateCoverage(IReadOnlyCollection<TKey> expectedKeys)
  {
    ArgumentNullException.ThrowIfNull(expectedKeys);
    List<string> findings = [];
    HashSet<TKey> expected = [.. expectedKeys];
    foreach (TKey key in expectedKeys)
    {
      if (!_keys.Contains(key))
      {
        findings.Add($"key '{key}' is registered but no segment names it");
      }
    }

    foreach (TKey key in _keys)
    {
      if (!expected.Contains(key))
      {
        findings.Add($"segment names '{key}', which is not registered");
      }
    }

    return findings;
  }

  /// <summary>Describes the plan as <c>[a b][c] | [d]</c>, for diagnostics.</summary>
  public override string ToString()
  {
    return Describe(BeforeBarrier) + " | " + Describe(AfterBarrier);
  }

  private static string Describe(IReadOnlyList<IReadOnlyList<TKey>> segments)
  {
    if (segments.Count == 0)
    {
      return "<empty>";
    }

    List<string> parts = new(segments.Count);
    foreach (IReadOnlyList<TKey> segment in segments)
    {
      parts.Add("[" + string.Join(" ", segment) + "]");
    }

    return string.Join(string.Empty, parts);
  }

  private static IReadOnlyList<IReadOnlyList<TKey>> CopySegments(
      IEnumerable<IReadOnlyList<TKey>> segments,
      string parameterName)
  {
    List<IReadOnlyList<TKey>> copied = [];
    foreach (IReadOnlyList<TKey>? segment in segments)
    {
      if (segment is null)
      {
        throw new ArgumentException("A segment cannot be null.", parameterName);
      }

      copied.Add([.. segment]);
    }

    return copied.AsReadOnly();
  }

  private static void ValidateSegment(
      IReadOnlyList<TKey> segment,
      int segmentIndex,
      bool isBeforeBarrier,
      HashSet<TKey> seen)
  {
    if (segment.Count == 0)
    {
      throw new ArgumentException(
          $"Segment {segmentIndex} ({(isBeforeBarrier ? "before" : "after")} the barrier) is empty; " +
          "drop it instead of writing an empty segment.");
    }

    HashSet<TKey> insideSegment = [];
    foreach (TKey key in segment)
    {
      if (!insideSegment.Add(key))
      {
        throw new ArgumentException(
            $"Segment {segmentIndex} names '{key}' more than once.");
      }

      if (!seen.Add(key))
      {
        throw new ArgumentException(
            $"Key '{key}' appears in more than one segment; one key can only run once per tick.");
      }
    }
  }
}
