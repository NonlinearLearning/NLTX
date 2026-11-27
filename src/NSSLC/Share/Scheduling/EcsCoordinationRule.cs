using System;

namespace Terraria.Share.Entities;

/// <summary>Identifies what one coordination rule constrains in an ECS schedule.</summary>
public enum EcsCoordinationRuleKind : byte
{
  /// <summary>One key must execute before another key in the same tick.</summary>
  Before = 0,

  // 1 曾是 RequiresPhase：阶段被外置成段之后，规则不能再点名一个阶段。
  // 该值保留不重用（错误处理约束：枚举值 append-only）。

  /// <summary>One key must carry a non-empty registration reason.</summary>
  RequiresReason = 2
}

/// <summary>
/// One declarative coordination rule evaluated against a schedule that has already been built.
/// </summary>
/// <remarks>
/// A rule states a property the schedule must hold; it never states an order by registration
/// index. Rules are data so the same scheduler can be checked against different collaboration
/// contracts without changing registration code, and so a violated contract fails at
/// construction instead of drifting silently.
/// <para>
/// Rules name systems with <see cref="ComponentSystemType"/> and carry no text form. There is no
/// parser and no key spelling: a rule that cannot be expressed with an enum member cannot be
/// expressed at all.
/// </para>
/// <para>
/// A rule cannot name a phase. Where a system runs is decided by the segment plan, and a rule that
/// repeated that decision would be a second source of truth for the same fact.
/// </para>
/// </remarks>
public readonly record struct EcsCoordinationRule
{
  private EcsCoordinationRule(
      EcsCoordinationRuleKind kind,
      ComponentSystemType key,
      ComponentSystemType? otherKey)
  {
    Kind = kind;
    Key = key;
    OtherKey = otherKey;
  }

  public EcsCoordinationRuleKind Kind { get; }

  /// <summary>The constrained key; for <see cref="EcsCoordinationRuleKind.Before"/> the earlier key.</summary>
  public ComponentSystemType Key { get; }

  /// <summary>The later key for <see cref="EcsCoordinationRuleKind.Before"/>; null otherwise.</summary>
  public ComponentSystemType? OtherKey { get; }

  /// <summary>Creates a rule requiring <paramref name="beforeKey"/> to run before <paramref name="afterKey"/>.</summary>
  public static EcsCoordinationRule Before(
      ComponentSystemType beforeKey,
      ComponentSystemType afterKey)
  {
    if (beforeKey == afterKey)
    {
      throw new ArgumentException(
          "A coordination rule cannot order one key before itself.", nameof(afterKey));
    }

    return new EcsCoordinationRule(
        EcsCoordinationRuleKind.Before,
        beforeKey,
        afterKey);
  }

  /// <summary>Creates a rule requiring <paramref name="key"/> to state a non-empty reason.</summary>
  public static EcsCoordinationRule RequiresReason(ComponentSystemType key)
  {
    return new EcsCoordinationRule(
        EcsCoordinationRuleKind.RequiresReason,
        key,
        otherKey: null);
  }
}
