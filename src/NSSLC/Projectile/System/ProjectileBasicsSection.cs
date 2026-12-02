using System;
using System.Numerics;
using Terraria.Share.Attributes;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;

namespace Terraria.Unshared.Projectiles;

/// <summary>Contributes the flat-field family: identity, lifetime, speed and bounds.</summary>
/// <remarks>
/// 「平铺族」对应 JSON 顶层那组无嵌套对象的字段（extraUpdates / lifetimeTicks /
/// tileCollide / ignoreOwner / collider / attackId / baseDamage）。它们共享读者与变更原因，
/// 因此是一族，而不是十二个 part。
/// <para>
/// 本类型只持<b>标量与值对象</b>：没有任何运行时组件类型的字段。组件一律在
/// <see cref="Contribute" /> 里构造，碰撞体直接用内容声明的原始宽高创建——
/// 内容是"默认值"，不是"当前值"，这条区别靠类型系统兜住。
/// </para>
/// <para>
/// 同时承接两种读者，但每个值只有一个来源：实体模板（身份、寿命、碰撞策略）与
/// 启动期伤害来源（攻击 id 与伤害参数）。
/// </para>
/// </remarks>
public sealed class ProjectileBasicsSection : IProjectileSection
{
  /// <summary>子步数上限，来自共享空间管线的能力上限。</summary>
  public const int MaximumSubstepCount = SubstepCapabilityComponent.MaximumCount;

  /// <summary>extraUpdates 上限；子步数是它加一，因此比 <see cref="MaximumSubstepCount" /> 小一。</summary>
  public const int MaximumExtraUpdates = MaximumSubstepCount - 1;

  private readonly int _extraUpdates;
  private readonly int _lifetimeTicks;
  private readonly bool _collideWithTiles;
  private readonly bool _ignoreOwner;
  private readonly bool _collisionEnabled;
  private readonly uint _collisionLayer;
  private readonly uint _collisionMask;
  private readonly float _colliderWidth;
  private readonly float _colliderHeight;
  private readonly CombatAttackId _attackDefinitionId;
  private readonly DamageType _damageType;
  private readonly int _baseDamage;
  private readonly Vector2 _initialVelocity;

  public ProjectileBasicsSection(
      int extraUpdates,
      int lifetimeTicks,
      bool collideWithTiles,
      bool ignoreOwner,
      float colliderWidth,
      float colliderHeight,
      CombatAttackId attackDefinitionId,
      DamageType damageType,
      int baseDamage,
      Vector2 initialVelocity = default,
      bool collisionEnabled = true,
      uint collisionLayer = 1,
      uint collisionMask = uint.MaxValue)
  {
    if (extraUpdates < 0 || extraUpdates > MaximumExtraUpdates)
    {
      throw new ArgumentOutOfRangeException(nameof(extraUpdates));
    }

    if (lifetimeTicks < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(lifetimeTicks));
    }

    if (!float.IsFinite(colliderWidth) || colliderWidth <= 0f)
    {
      throw new ArgumentOutOfRangeException(nameof(colliderWidth));
    }

    if (!float.IsFinite(colliderHeight) || colliderHeight <= 0f)
    {
      throw new ArgumentOutOfRangeException(nameof(colliderHeight));
    }

    if (!attackDefinitionId.IsValid)
    {
      throw new ArgumentException(
          "A valid combat attack definition id is required.", nameof(attackDefinitionId));
    }

    if (!Enum.IsDefined(damageType))
    {
      throw new ArgumentOutOfRangeException(nameof(damageType));
    }

    if (baseDamage < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(baseDamage));
    }

    if (!float.IsFinite(initialVelocity.X) || !float.IsFinite(initialVelocity.Y))
    {
      throw new ArgumentOutOfRangeException(nameof(initialVelocity));
    }

    _extraUpdates = extraUpdates;
    _lifetimeTicks = lifetimeTicks;
    _collideWithTiles = collideWithTiles;
    _ignoreOwner = ignoreOwner;
    _collisionEnabled = collisionEnabled;
    _collisionLayer = collisionLayer;
    _collisionMask = collisionMask;
    _colliderWidth = colliderWidth;
    _colliderHeight = colliderHeight;
    _attackDefinitionId = attackDefinitionId;
    _damageType = damageType;
    _baseDamage = baseDamage;
    _initialVelocity = initialVelocity;
  }

  /// <summary>内容声明的碰撞体宽度；碰撞体组件按原值构造，不做取整。</summary>
  public float ColliderWidth => _colliderWidth;

  /// <summary>内容声明的碰撞体高度；碰撞体组件按原值构造，不做取整。</summary>
  public float ColliderHeight => _colliderHeight;

  /// <summary>Attack content this projectile's hits are attributed to.</summary>
  public CombatAttackId AttackDefinitionId => _attackDefinitionId;

  /// <summary>Damage family of the attack this projectile produces.</summary>
  public DamageType DamageType => _damageType;

  /// <summary>Base damage of the attack this projectile produces, before mitigation.</summary>
  public int BaseDamage => _baseDamage;

  /// <summary>
  /// 出厂速度：弹体生成时写入 <c>VelocityComponent</c> 的初始运动。
  /// </summary>
  /// <remarks>
  /// 速度是<b>内容属性</b>，不是发射参数：发射意图只回答"在哪、射什么"，出生速度由内容声明。
  /// 生成后共享 Spatial 管线从这个速度开始推进。
  /// </remarks>
  public Vector2 InitialVelocity => _initialVelocity;

  /// <summary>内容声明的额外更新次数；子步数是它加一。</summary>
  public int ExtraUpdates => _extraUpdates;

  /// <summary>出生时的剩余寿命 tick。</summary>
  public int LifetimeTicks => _lifetimeTicks;

  public void Collect(in ProjectileSectionContext context, ProjectileCompositionParameters parameters)
  {
    // 子步数来自内容 extraUpdates：高速弹体靠细分推进避免隧穿。
    parameters.DeclareSubstepCount(_extraUpdates + 1);
    parameters.DeclareTileCollision(_collideWithTiles);
  }

  public void Contribute(
      in ProjectileSectionContext context,
      ProjectileCompositionParameters parameters,
      EntityBuilder builder)
  {
    builder
        // 身份每次生成都新建；宿主据此分配并登记运行时句柄。
        .Add(() => new EntityIdentityComponent(EntityUuid.Create()))
        // 碰撞体属于实体定义，不属于生成请求：物理系统只读它，从不由生成方提供。
        // 与 NPC / 玩家的装配位置一致（见 NpcEntityDefinition.Add(ColliderComponent)）。
        .Add(() => new ColliderComponent(new Vector2(_colliderWidth, _colliderHeight)))
        .Add(() => new EntityCollisionCapabilityComponent(
            Enabled: _collisionEnabled,
            // 层号在构造期已校验非负，这里是唯一一次拓宽；能力组件按位存放，负值无意义。
            Layer: (uint)_collisionLayer,
            Mask: _collisionMask))
        // 出厂速度归内容定义，不归生成请求：发射接缝不携带速度（D2/D3）。
        // 共享 Spatial 管线从实体速度开始推进，因此实体必须生成即带这一项。
        .Add(() => new VelocityComponent(_initialVelocity))
        // 寿命、生命周期相位、接触响应策略、免疫窗口与交互预算都是共享能力：
        // 内容只提供初始值与参数，运行状态归各自的通用 owner。
        .Add(() => new LifetimeStateComponent(_lifetimeTicks))
        // 属性集每次生成新建：内容是只读模板，运行期会往里写每次生成的修正。
        // 不从内容克隆，因为内容侧已经没有可共享的实例。
        .Add(() => new AttributeSetComponent())
        .Add(() => new PhysicsContactImmunityStateComponent())
        .Add(() => new PhysicsInteractionPolicyComponent(
            collideWithTiles: _collideWithTiles,
            ignoreOwner: _ignoreOwner,
            attackDefinitionId: _attackDefinitionId,
            cause: DamageCause.Projectile))
        .Add(() => new EntityLifecycleStateComponent(EntityLifecyclePhase.Active));
  }
}
