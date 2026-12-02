using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>Declares per-target contact immunity windows owned by one entity instance.</summary>
/// <remarks>
/// 这是"本实体对某个目标还能不能再命中一次"的状态，按目标句柄 + generation 记录：
/// 目标重建后旧记录靠句柄代际自然失效，不需要额外的清理协议。
/// <para>
/// 边界与 <see cref="Terraria.Share.Combat.ImmunityWindowComponent" /> 一致：授予于 N、时长 D，
/// AppliesTo 在 N..N+D-1 为真，N+D 起放行。参考端 localNPCImmunity 是递减计数，
/// 授予后先递减再判定，受保护 tick 数恰好等于配置值。
/// </para>
/// </remarks>
public sealed class PhysicsContactImmunityStateComponent
{
  private readonly List<PhysicsContactImmunity> _immunities = [];
  private readonly ReadOnlyCollection<PhysicsContactImmunity> _readOnlyImmunities;

  public PhysicsContactImmunityStateComponent()
  {
    _readOnlyImmunities = _immunities.AsReadOnly();
  }

  public IReadOnlyList<PhysicsContactImmunity> Immunities => _readOnlyImmunities;

  /// <summary>True when the target's recorded window still covers the given tick.</summary>
  public bool AppliesTo(EntityRuntimeHandle target, long tick)
  {
    if (!target.IsValid || tick < 0)
    {
      return false;
    }

    for (int index = 0; index < _immunities.Count; index++)
    {
      if (_immunities[index].AppliesTo(target, tick))
      {
        return true;
      }
    }

    return false;
  }

  public void Record(EntityRuntimeHandle target, long currentTick, long untilTick)
  {
    if (!target.IsValid)
    {
      throw new ArgumentException("A contact immunity target handle is required.", nameof(target));
    }

    if (currentTick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(currentTick));
    }

    if (untilTick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(untilTick));
    }

    Prune(currentTick);
    PhysicsContactImmunity immunity = new(target, untilTick);
    for (int index = 0; index < _immunities.Count; index++)
    {
      if (_immunities[index].Target.Matches(target))
      {
        _immunities[index] = immunity;
        return;
      }
    }

    _immunities.Add(immunity);
  }

  public int Prune(long tick)
  {
    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    return _immunities.RemoveAll(immunity => immunity.UntilTick <= tick);
  }
}

/// <summary>One generation-scoped target immunity window owned by an entity.</summary>
public readonly record struct PhysicsContactImmunity
{
  public PhysicsContactImmunity(EntityRuntimeHandle target, long untilTick)
  {
    if (!target.IsValid)
    {
      throw new ArgumentException("A contact immunity target handle is required.", nameof(target));
    }

    if (untilTick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(untilTick));
    }

    Target = target;
    UntilTick = untilTick;
  }

  public EntityRuntimeHandle Target { get; }

  public long UntilTick { get; }

  public bool AppliesTo(EntityRuntimeHandle target, long tick)
  {
    return Target.Matches(target) && tick < UntilTick;
  }
}
