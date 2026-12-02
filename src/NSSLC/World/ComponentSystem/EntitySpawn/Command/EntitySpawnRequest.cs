using System;
using System.Numerics;
using Terraria.Share.Combat;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Validated, source-neutral input for creating one entity instance.</summary>
/// <remarks>
/// 请求只携带<b>实例级</b>输入：用哪个定义、谁产生的、从哪来、在哪、属于哪个阵营。
/// 组件组合、碰撞体、速度与生命周期都是定义的一部分，生成方不提供几何也不解释内容。
/// </remarks>
public readonly record struct EntitySpawnRequest
{
  public EntitySpawnRequest(
      EntityId definition,
      EntityRuntimeHandle owner,
      EntitySourceMetadataComponent source,
      Vector2 origin,
      Faction faction,
      long tick)
  {
    if (string.IsNullOrWhiteSpace(definition.Value))
    {
      throw new ArgumentException("An entity definition id is required.", nameof(definition));
    }

    if (!owner.IsValid)
    {
      throw new ArgumentException("An entity owner handle is required.", nameof(owner));
    }

    if (string.IsNullOrWhiteSpace(source.SourceKind) ||
        string.IsNullOrWhiteSpace(source.SourceId) || source.SourceRevision < 0)
    {
      throw new ArgumentException("Entity source metadata is invalid.", nameof(source));
    }

    if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y))
    {
      throw new ArgumentOutOfRangeException(nameof(origin));
    }

    if (!Enum.IsDefined(faction))
    {
      throw new ArgumentOutOfRangeException(nameof(faction));
    }

    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    Definition = definition;
    Owner = owner;
    Source = source;
    Origin = origin;
    Faction = faction;
    Tick = tick;
  }

  /// <summary>Immutable composition to instantiate.</summary>
  public EntityId Definition { get; }

  /// <summary>Entity that owns this instance; used for attribution and collision exclusion.</summary>
  public EntityRuntimeHandle Owner { get; }

  /// <summary>Where the instance came from, in text form; survives owner destruction.</summary>
  public EntitySourceMetadataComponent Source { get; }

  /// <summary>Absolute world position of the new instance's origin.</summary>
  public Vector2 Origin { get; }

  /// <summary>Faction of the new instance; relationship rules stay in Combat.</summary>
  public Faction Faction { get; }

  /// <summary>Tick the request belongs to; the queue is tick-scoped.</summary>
  public long Tick { get; }
}
