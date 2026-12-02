using System.Numerics;
using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>What the physics response did with one tile contact.</summary>
public enum TileContactResponseOutcome : byte
{
  /// <summary>已按策略反射，实体继续运动。</summary>
  Bounced = 0,

  /// <summary>反弹完成同时预算耗尽，已入队终止。</summary>
  BouncedAndExhausted = 1,

  /// <summary>不可反弹或预算不足，已入队终止。</summary>
  Terminated = 2,

  /// <summary>实体没有接触响应策略或不参与瓦片接触，接触被旁路。</summary>
  Bypassed = 3
}

/// <summary>One tile contact's response, kept for diagnostics and verification.</summary>
/// <remarks>
/// 结果里带反射后的速度，是为了让验证能直接断言"反弹方向对不对"，
/// 而不必再去世界里翻 <see cref="Terraria.Share.Movement.VelocityComponent" />。
/// </remarks>
public readonly record struct TileContactResponseResult(
    EntityRuntimeHandle Entity,
    TileContactResponseOutcome Outcome,
    Vector2 ReflectedVelocity);
