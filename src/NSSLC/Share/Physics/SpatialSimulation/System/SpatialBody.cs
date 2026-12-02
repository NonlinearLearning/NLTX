using Terraria.Share.Entities;

namespace Terraria.Share.Physics;

/// <summary>Pairs one entity's contact-relevant components with its entity-collision policy.</summary>
/// <remarks>
/// 接触采集只需要四项：实体、位置、碰撞体、碰撞能力。速度、着地、液体与子步是运动求解的输入，
/// 不属于这里——把它们抄进一个完整快照，会让"接触判定到底读了什么"变得看不出来。
/// 运动求解仍使用完整的 <see cref="SpatialEntitySnapshot{TEntity}"/>。
/// </remarks>
public readonly record struct SpatialBody<TEntity>(
    TEntity Entity,
    LocationComponent Location,
    ColliderComponent Collider,
    EntityCollisionCapabilityComponent Collision)
    where TEntity : notnull;
