using System;
using System.Numerics;

namespace Terraria.Unshared.Projectiles;

/// <summary>
/// One movement request emitted by a projectile AI calculation.
/// </summary>
/// <remarks>
/// This value belongs to the Movement-facing side of projectile AI. It carries no projectile
/// behavior state, lifecycle decision or other component payload. The projectile AI system turns it
/// into a <see cref="Terraria.Share.Movement.MovementAccess" />; Movement remains the only
/// writer of the installed <c>MovementIntent</c> component.
/// </remarks>
public readonly record struct ProjectileMovementIntent
{
  public ProjectileMovementIntent(Vector2 desiredVelocity)
  {
    if (!float.IsFinite(desiredVelocity.X) || !float.IsFinite(desiredVelocity.Y))
    {
      throw new ArgumentOutOfRangeException(nameof(desiredVelocity));
    }

    DesiredVelocity = desiredVelocity;
  }

  public Vector2 DesiredVelocity { get; }

  public static ProjectileMovementIntent Maintain(Vector2 velocity)
  {
    return new ProjectileMovementIntent(velocity);
  }
}
