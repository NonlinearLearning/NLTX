using System;

namespace Terraria.Share.Attributes;

/// <summary>Declares one non-numeric, non-periodic behavior produced by a status effect.</summary>
/// <remarks>
/// 周期行为（<see cref="BuffBehaviorKind.DamageOverTime"/>、<see cref="BuffBehaviorKind.PeriodicHeal"/>）
/// 不属于这里：它们有周期与强度两个参数，由 <see cref="BuffPeriodicEffect"/> 单独声明。
/// 一个种类只有一个声明处，改数值就不会有两份可能互相覆盖的来源。
/// </remarks>
public readonly record struct BuffBehaviorContribution
{
  public BuffBehaviorContribution(BuffBehaviorKind kind)
  {
    if (!Enum.IsDefined(kind))
    {
      throw new ArgumentOutOfRangeException(nameof(kind));
    }

    if (!BuffBehaviorKinds.IsOrdinary(kind))
    {
      throw new ArgumentException(
          "Periodic behavior belongs to BuffPeriodicEffect, not to a behavior contribution.",
          nameof(kind));
    }

    Kind = kind;
  }

  public BuffBehaviorKind Kind { get; }
}
