namespace Terraria.Scheduling.Dag;

/// <summary>Which of the valid barrier positions an executor prefers.</summary>
/// <remarks>
/// Both policies satisfy the same two hard constraints: every structural writer runs strictly before
/// the playback, and every fresh-entity reader runs at or after it. They differ in what happens in
/// the gap between the last writer and the first reader.
/// <list type="bullet">
/// <item><see cref="Earliest"/> puts the playback as early as the writers allow, so the largest
/// possible number of nodes observe entities created this tick.</item>
/// <item><see cref="Latest"/> puts it as late as the readers allow, so the fewest nodes change what
/// they observe when a plan is replaced.</item>
/// </list>
/// This is executor policy, not graph semantics: it enters the derived plan identity and never the
/// graph hash.
/// </remarks>
public enum SegmentBarrierPolicy : byte
{
  /// <summary>Play back immediately after the last structural writer.</summary>
  Earliest = 0,

  /// <summary>
  /// Play back immediately before the first fresh-entity reader. The default, because a plan
  /// replacement should change as little observable timing as the role declarations require.
  /// </summary>
  Latest = 1,
}
