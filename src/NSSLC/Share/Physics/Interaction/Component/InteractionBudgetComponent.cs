using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>
/// Interaction budget: how many more contacts this entity may resolve (its "hit points").
/// </summary>
/// <remarks>
/// 三个计数各有分工，缺一不可：
/// <list type="bullet">
/// <item><see cref="Remaining" /> 是<b>已确认</b>的剩余额度，<see cref="Unlimited" /> 表示无限；</item>
/// <item><see cref="Pending" /> 是本 tick 已入队、等伤害回执的预扣；</item>
/// <item><see cref="Consumed" /> 是累计已确认消耗，供伤害衰减与诊断使用。</item>
/// </list>
/// 为什么需要预扣：接触在 Simulation 入队、回执在 Commit 才确认，同一 tick 的两次命中若读同一个
/// <see cref="Consumed" />，"还剩几次"与衰减都会失准。
/// <para>
/// 预扣按 <c>(target, requestId)</c> 记账，而不是只按实体句柄：同一 tick 多次命中时，
/// 只有带上稳定请求身份才能区分"哪一笔已确认、哪一笔被拒、哪一笔回执重复或过期"。
/// 找不到对应预扣的回执返回 <see cref="InteractionBudgetSettlementStatus.Unknown" />，
/// 既不会二次确认，也不会按拒绝回滚——结果未知不等于失败。
/// </para>
/// <para>
/// 预算是<b>物理交互</b>的事实，不是某个内容族的私有状态：反弹与命中共用同一份计数，
/// 命中回执被拒时必须能回滚，否则"打空也扣穿透"。
/// </para>
/// </remarks>
public sealed class InteractionBudgetComponent
{
  /// <summary>无限预算的哨兵值，与属性侧的负值约定一致。</summary>
  public const int Unlimited = -1;

  private readonly List<InteractionBudgetPending> _pending = [];
  private readonly ReadOnlyCollection<InteractionBudgetPending> _readOnlyPending;

  public InteractionBudgetComponent(int remaining, bool suppressesDamage = true)
  {
    if (remaining < Unlimited)
    {
      throw new ArgumentOutOfRangeException(nameof(remaining));
    }

    Remaining = remaining;
    SuppressesDamage = suppressesDamage;
    _readOnlyPending = _pending.AsReadOnly();
  }

  /// <summary>已确认的剩余额度；<see cref="Unlimited" /> 表示无限。</summary>
  public int Remaining { get; private set; }

  /// <summary>累计已确认消耗。</summary>
  public int Consumed { get; private set; }

  /// <summary>打空后是否停止造成伤害。</summary>
  /// <remarks>
  /// 对齐参考端 <c>stopsDealingDamageAfterPenetrateHits</c>：为真时"穿完即哑火"，
  /// 为假时实体继续飞、继续造成伤害，只是不再穿透。两者都叫"预算 0"，行为相反，
  /// 所以必须显式区分——用一个布尔判断，而不是让调用方各自解释"耗尽"。
  /// </remarks>
  public bool SuppressesDamage { get; }

  /// <summary>本 tick 已入队、仍在等回执的预扣。</summary>
  public IReadOnlyList<InteractionBudgetPending> Pending => _readOnlyPending;

  public int PendingConsumed => _pending.Count;

  public bool IsUnlimited => Remaining == Unlimited;

  public bool IsExhausted => Remaining == 0;

  /// <summary>衰减查表的步数：已确认 + 未结算预扣。</summary>
  public int DecaySteps => Consumed + _pending.Count;

  /// <summary>是否还有额度可以再命中一次（穿透/反弹的判据）。</summary>
  public bool CanConsume => IsUnlimited || Remaining > 0;

  /// <summary>是否还能造成伤害（伤害判据，与穿透判据分开）。</summary>
  public bool CanDealDamage => !IsExhausted || !SuppressesDamage;

  /// <summary>把内容侧上限解析成生成时快照；负值保持无限。</summary>
  public static InteractionBudgetComponent FromLimit(float limit, bool suppressesDamage = true)
  {
    if (!float.IsFinite(limit))
    {
      throw new ArgumentOutOfRangeException(nameof(limit));
    }

    return limit < 0f
        ? new InteractionBudgetComponent(Unlimited, suppressesDamage)
        : new InteractionBudgetComponent((int)MathF.Ceiling(limit), suppressesDamage);
  }

  /// <summary>入队一次命中：登记预扣，不动剩余额度。额度只由回执确认或拒绝结算。</summary>
  /// <returns>false when this entity may no longer deal damage at all.</returns>
  public bool TryPreview(EntityRuntimeHandle target, long requestId, long tick)
  {
    if (!target.IsValid || requestId < 0 || tick < 0)
    {
      throw new ArgumentException("A preview needs a target, a request id and a tick.");
    }

    // 伤害判据与穿透判据分开：打空只表示"不能再穿"，是否继续造成伤害由内容策略决定。
    if (!CanDealDamage)
    {
      return false;
    }

    for (int index = 0; index < _pending.Count; index++)
    {
      InteractionBudgetPending existing = _pending[index];
      if (existing.Target.Matches(target) && existing.RequestId == requestId)
      {
        // 同一身份重复预扣不再叠加：请求身份是幂等键。
        return true;
      }
    }

    _pending.Add(new InteractionBudgetPending(target, requestId, tick));
    return true;
  }

  /// <summary>回执为 <c>Applied</c>：扣剩余额度并转成已确认消耗。</summary>
  public InteractionBudgetSettlement Confirm(EntityRuntimeHandle target, long requestId)
  {
    int index = IndexOf(target, requestId);
    if (index < 0)
    {
      return new InteractionBudgetSettlement(
          InteractionBudgetSettlementStatus.Unknown, Remaining, IsExhausted, PendingConsumed);
    }

    _pending.RemoveAt(index);
    if (!IsUnlimited)
    {
      Remaining = Math.Max(0, Remaining - 1);
    }

    Consumed++;
    return new InteractionBudgetSettlement(
        InteractionBudgetSettlementStatus.Applied, Remaining, IsExhausted, PendingConsumed);
  }

  /// <summary>回执为 <c>Rejected</c>：只撤预扣，剩余额度不动。</summary>
  public InteractionBudgetSettlement Rollback(EntityRuntimeHandle target, long requestId)
  {
    int index = IndexOf(target, requestId);
    if (index < 0)
    {
      return new InteractionBudgetSettlement(
          InteractionBudgetSettlementStatus.Unknown, Remaining, IsExhausted, PendingConsumed);
    }

    _pending.RemoveAt(index);
    return new InteractionBudgetSettlement(
        InteractionBudgetSettlementStatus.RolledBack, Remaining, IsExhausted, PendingConsumed);
  }

  /// <summary>反弹消耗预算：反弹是立即结算的，没有回执要等，所以直接扣剩余额度。</summary>
  public void ConsumeImmediate(int cost)
  {
    if (cost < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(cost));
    }

    if (!IsUnlimited)
    {
      Remaining = Math.Max(0, Remaining - cost);
    }

    Consumed += cost;
  }

  /// <summary>Drops pending entries from earlier ticks and returns how many became unknown.</summary>
  /// <remarks>
  /// 过期预扣**不回滚**：回执可能已经发出而我们没收到，按"结果未知"保留已扣的事实，
  /// 只把它们从待结算清单里取出并计数，让"回执长期不到"可观测。
  /// </remarks>
  public int PrunePendingBefore(long tick)
  {
    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    int pruned = 0;
    for (int index = _pending.Count - 1; index >= 0; index--)
    {
      if (_pending[index].Tick < tick)
      {
        _pending.RemoveAt(index);
        pruned++;
      }
    }

    return pruned;
  }

  private int IndexOf(EntityRuntimeHandle target, long requestId)
  {
    for (int index = 0; index < _pending.Count; index++)
    {
      InteractionBudgetPending candidate = _pending[index];
      if (candidate.Target.Matches(target) && candidate.RequestId == requestId)
      {
        return index;
      }
    }

    return -1;
  }
}

/// <summary>One reserved contact waiting for its combat receipt.</summary>
public readonly record struct InteractionBudgetPending(
    EntityRuntimeHandle Target,
    long RequestId,
    long Tick);

/// <summary>How one receipt settled against the budget.</summary>
public enum InteractionBudgetSettlementStatus : byte
{
  /// <summary>预扣转成已确认消耗。</summary>
  Applied = 0,

  /// <summary>预扣被撤销，剩余额度不变。</summary>
  RolledBack = 1,

  /// <summary>找不到对应预扣：重复、过期或不属于本实体。</summary>
  Unknown = 2
}

/// <summary>Outcome of settling one receipt against the budget.</summary>
public readonly record struct InteractionBudgetSettlement(
    InteractionBudgetSettlementStatus Status,
    int Remaining,
    bool IsExhausted,
    int PendingConsumed);
