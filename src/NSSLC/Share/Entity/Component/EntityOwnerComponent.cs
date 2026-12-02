using System;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Stores the entity handle that owns this entity, for attribution and exclusion.</summary>
/// <remarks>
/// 归属不是投射物特有的概念：任何由另一个实体产生的实体都需要"谁产生的"这一条，
/// 用来做伤害归属、碰撞排除和按 owner 清理。因此它属于共享实体域，而不是某个内容族。
/// </remarks>
public readonly record struct EntityOwnerComponent
{
  public EntityOwnerComponent(EntityRuntimeHandle owner)
  {
    if (!owner.IsValid)
    {
      throw new ArgumentException("An entity owner handle is required.", nameof(owner));
    }

    Owner = owner;
  }

  public EntityRuntimeHandle Owner { get; }
}
