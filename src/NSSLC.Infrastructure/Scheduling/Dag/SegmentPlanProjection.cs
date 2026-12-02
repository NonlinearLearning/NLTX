using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Projects a <see cref="SegmentExecutionPlan"/> onto the ordered segments the current production
/// executor consumes.
/// </summary>
/// <remarks>
/// This is the bridge that lets the merged graph become the production ordering input without
/// changing the executor in the same batch. One layer becomes one segment, which is exactly the
/// partial order plus a tie-break: no node moves across a layer boundary, and a layer that contains
/// only reserved boundaries contributes no segment at all.
/// <para>
/// The projection is one-way on purpose. Nothing here writes a segment back into the graph, so the
/// graph hash stays a statement about declarations while the segment plan stays a statement about
/// this executor.
/// </para>
/// <para>
/// Side effects: none.
/// </para>
/// </remarks>
public static class SegmentPlanProjection
{
  /// <summary>
  /// Projects the plan onto before-barrier and after-barrier segments.
  /// </summary>
  /// <param name="plan">The derived plan.</param>
  /// <param name="keyOf">The execution key of every executable node of the plan.</param>
  /// <returns>The segment plan the current production executor runs.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">
  /// An executable node has no key, a key repeats, or a key belongs to a node the plan does not name.
  /// </exception>
  public static EcsSegmentPlan<TKey> ToSegmentPlan<TKey>(
      SegmentExecutionPlan plan,
      IReadOnlyDictionary<SegmentNodeRef, TKey> keyOf)
      where TKey : notnull
  {
    return ToSegmentPlan(plan, keyOf, static _ => true);
  }

  /// <summary>
  /// Projects only the nodes <paramref name="include"/> accepts, for an executor that runs a
  /// subset of the plan.
  /// </summary>
  /// <remarks>
  /// 生产执行器只跑逻辑键，网络节点由它们自己的执行绑定承担；把后者一起投影进来会让
  /// 段计划出现它跑不了的键。排除规则显式传入而不是按节点种类硬编码：
  /// 调用方必须说清"我这一版执行器负责哪些节点"。
  /// </remarks>
  /// <param name="plan">The derived plan.</param>
  /// <param name="keyOf">The execution key of every executable node of the plan.</param>
  /// <param name="include">Which executable nodes this projection covers.</param>
  public static EcsSegmentPlan<TKey> ToSegmentPlan<TKey>(
      SegmentExecutionPlan plan,
      IReadOnlyDictionary<SegmentNodeRef, TKey> keyOf,
      Func<SegmentNodeRef, bool> include)
      where TKey : notnull
  {
    ArgumentNullException.ThrowIfNull(plan);
    ArgumentNullException.ThrowIfNull(keyOf);
    ArgumentNullException.ThrowIfNull(include);

    List<IReadOnlyList<TKey>> beforeBarrier = [];
    List<IReadOnlyList<TKey>> afterBarrier = [];
    HashSet<TKey> used = [];
    for (int layer = 0; layer < plan.LayerCount; layer++)
    {
      List<TKey> segment = [];
      foreach (SegmentNodeRef node in plan.Layers[layer])
      {
        if (SegmentDag.IsBoundary(node) || !include(node))
        {
          continue;
        }

        if (!keyOf.TryGetValue(node, out TKey? key))
        {
          throw new ArgumentException(
              $"The plan runs '{node}', but no execution key was supplied for it.", nameof(keyOf));
        }

        if (!used.Add(key))
        {
          throw new ArgumentException(
              $"Key '{key}' is supplied for more than one node; one key can only run once per tick.",
              nameof(keyOf));
        }

        segment.Add(key);
      }

      if (segment.Count == 0)
      {
        continue;
      }

      if (layer < plan.BarrierAfterLayerIndex)
      {
        beforeBarrier.Add(segment);
      }
      else
      {
        afterBarrier.Add(segment);
      }
    }

    List<TKey> extra = [];
    foreach (KeyValuePair<SegmentNodeRef, TKey> entry in keyOf)
    {
      if (!used.Contains(entry.Value))
      {
        extra.Add(entry.Value);
      }
    }

    if (extra.Count != 0)
    {
      throw new ArgumentException(
          $"The plan does not run {extra.Count} supplied key(s): {string.Join(", ", extra)}.",
          nameof(keyOf));
    }

    return EcsSegmentPlan<TKey>.Create(beforeBarrier, afterBarrier);
  }
}