using System;
using System.Collections.Generic;
using Terraria.Scheduling.Dag;
using Terraria.Scheduling;

namespace Terraria.Share.Entities;

/// <summary>
/// Proves that a segment plan puts every structural writer before the barrier and every reader of a
/// freshly created entity after it.
/// </summary>
/// <remarks>
/// This is the load-bearing check of the segmented model. A plan can be perfectly well formed —
/// every key exactly once, no empty segment — and still describe a tick that cannot work: a system
/// that creates entities placed after the playback means its creations are never played back, and a
/// system that reads a same-tick creation placed before the playback can never see one. Neither
/// shows up as an exception at run time; the first one silently drops entities and the second one
/// silently reads last tick's world. So both are construction-time failures here.
/// <para>
/// The two sets are hand-maintained on purpose: nothing in the code can tell whether a system
/// restructures entities, and a wrong guess in either direction is exactly the bug this check
/// exists to catch. The check is cheap because it runs once, and loud because the alternative is a
/// tick that half-works.
/// </para>
/// <para>
/// Position is measured against <see cref="EcsSegmentPlan{TKey}.BarrierAfterSegmentIndex"/>: a
/// segment with a smaller index runs before the playback, a segment at or after it runs after.
/// </para>
/// </remarks>
public static class EcsBarrierContract
{
  /// <summary>
  /// Checks a plan against the two role sets.
  /// </summary>
  /// <param name="plan">The plan the server is about to run.</param>
  /// <param name="structuralWriters">Keys that create, destroy or restructure entities.</param>
  /// <param name="freshEntityReaders">
  /// Keys that require an entity created earlier in the same tick. A reader that tolerates last
  /// tick's world must stay out: listing it would demand a barrier position the tick cannot give.
  /// </param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="EcsServerSchedulingException">
  /// At least one key is misplaced or missing from the plan.
  /// </exception>
  public static void Validate(
      EcsSegmentPlan<ComponentSystemType> plan,
      IReadOnlyCollection<ComponentSystemType> structuralWriters,
      IReadOnlyCollection<ComponentSystemType> freshEntityReaders)
  {
    ArgumentNullException.ThrowIfNull(plan);
    ArgumentNullException.ThrowIfNull(structuralWriters);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);

    Dictionary<ComponentSystemType, int> segmentOf = [];
    for (int segment = 0; segment < plan.SegmentCount; segment++)
    {
      foreach (ComponentSystemType key in plan[segment])
      {
        segmentOf[key] = segment;
      }
    }

    List<string> violations = [];
    foreach (ComponentSystemType writer in structuralWriters)
    {
      if (!segmentOf.TryGetValue(writer, out int segment))
      {
        violations.Add($"structural writer '{writer}' is not named by the plan");
        continue;
      }

      if (segment >= plan.BarrierAfterSegmentIndex)
      {
        violations.Add(
            $"structural writer '{writer}' runs in segment {segment}, at or after the barrier " +
            $"(after segment {plan.BarrierAfterSegmentIndex - 1}); its changes can never be played back");
      }
    }

    foreach (ComponentSystemType reader in freshEntityReaders)
    {
      if (!segmentOf.TryGetValue(reader, out int segment))
      {
        violations.Add($"fresh-entity reader '{reader}' is not named by the plan");
        continue;
      }

      if (segment < plan.BarrierAfterSegmentIndex)
      {
        violations.Add(
            $"fresh-entity reader '{reader}' runs in segment {segment}, before the barrier; it " +
            "cannot observe an entity created this tick");
      }
    }

    if (violations.Count == 0)
    {
      return;
    }

    throw new EcsServerSchedulingException(
        EcsServerSchedulingFailureKind.BarrierViolation,
        $"The segment plan places {violations.Count} key(s) on the wrong side of the barrier: " +
        string.Join(" | ", violations));
  }
}
