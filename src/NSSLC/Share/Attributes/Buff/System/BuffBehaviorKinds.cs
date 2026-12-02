namespace Terraria.Share.Attributes;

/// <summary>分类一个 <see cref="BuffBehaviorKind"/> 是普通行为还是周期效果。</summary>
/// <remarks>
/// 两个声明类型（<see cref="BuffBehaviorContribution"/> 与 <see cref="BuffPeriodicEffect"/>）各自
/// 只接受一半种类。这条边界写在一处，两边都引用它，避免两套各自的"是否包含周期"判断慢慢分叉。
/// </remarks>
public static class BuffBehaviorKinds
{
  /// <summary>True for the kinds a <see cref="BuffBehaviorContribution"/> may declare.</summary>
  public static bool IsOrdinary(BuffBehaviorKind kind)
  {
    return kind is BuffBehaviorKind.Stun
        or BuffBehaviorKind.Invisibility
        or BuffBehaviorKind.DamageImmunity
        or BuffBehaviorKind.MovementRestriction;
  }

  /// <summary>True for the kinds a <see cref="BuffPeriodicEffect"/> may declare.</summary>
  public static bool IsPeriodic(BuffBehaviorKind kind)
  {
    return kind is BuffBehaviorKind.DamageOverTime or BuffBehaviorKind.PeriodicHeal;
  }
}
