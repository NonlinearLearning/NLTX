using System;
using Terraria.Share.Combat;

namespace Terraria.Share.Physics;

/// <summary>Declares how one entity responds to the physical contacts it participates in.</summary>
/// <remarks>
/// 这一件组件承接原先散落在投射物实例上的三项判定：是否参与瓦片接触、命中时是否排除自己的
/// owner、命中归属哪个攻击定义。它是<b>物理响应</b>的能力声明，不是投射物专属状态：
/// 任何需要在接触后反弹、终止或发起攻击的实体都可以装它。
/// <para>
/// 没有这件组件的实体在接触响应里被安全旁路，不会因为"不是投射物"而报错；
/// 缺 <see cref="AttackDefinitionId" /> 时只做几何响应，不产生攻击意图。
/// </para>
/// </remarks>
public readonly record struct PhysicsInteractionPolicyComponent
{
  public PhysicsInteractionPolicyComponent(
      bool collideWithTiles,
      bool ignoreOwner,
      CombatAttackId? attackDefinitionId = null,
      DamageCause cause = DamageCause.Environmental)
  {
    if (attackDefinitionId is { IsValid: false })
    {
      throw new ArgumentException(
          "An attack definition id must be valid when declared.", nameof(attackDefinitionId));
    }

    if (!Enum.IsDefined(cause))
    {
      throw new ArgumentOutOfRangeException(nameof(cause));
    }

    CollideWithTiles = collideWithTiles;
    IgnoreOwner = ignoreOwner;
    AttackDefinitionId = attackDefinitionId;
    Cause = cause;
  }

  /// <summary>Whether this entity's tile contacts are resolved by the physics response.</summary>
  public bool CollideWithTiles { get; }

  /// <summary>Whether this entity's entity contacts exclude the entity that owns it.</summary>
  public bool IgnoreOwner { get; }

  /// <summary>攻击定义引用；null 表示接触不产生伤害，只做几何响应。</summary>
  public CombatAttackId? AttackDefinitionId { get; }

  /// <summary>
  /// Which domain the produced attack is attributed to.
  /// </summary>
  /// <remarks>
  /// 归因是<b>内容</b>声明的事实，不由物理响应猜：同为弹体，召唤物与玩家射击的归因不同，
  /// 而物理只看到"两个实体碰上了"。缺省按环境伤害处理，避免把未声明的内容算成玩家攻击。
  /// </remarks>
  public DamageCause Cause { get; }

  /// <summary>Whether entity contacts from this entity can produce a combat attack intent.</summary>
  public bool ProducesAttack => AttackDefinitionId is not null;
}
