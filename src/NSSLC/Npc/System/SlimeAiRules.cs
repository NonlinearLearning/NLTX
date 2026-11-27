using System;
using System.Collections.Generic;
using System.Numerics;

namespace Terraria.Unshared.Npc;

/// <summary>Calculates the supported ordinary type-1 slime movement step from captured facts.</summary>
public static class SlimeAiRules
{
  private const float SimulationTicksPerSecond = 60f;

  public static IReadOnlyList<NpcAiIntent> Calculate(
      NpcAiMovementFact movement,
      NpcAiTargetFact target,
      NpcAiLifeFact life,
      NpcAiWorldFact world,
      float jumpTimer,
      bool initialized,
      float previousDirection,
      float deltaTime)
  {
    if (!float.IsFinite(jumpTimer) || !float.IsFinite(previousDirection) ||
        !float.IsFinite(deltaTime) || deltaTime <= 0f)
    {
      throw new ArgumentOutOfRangeException(nameof(deltaTime));
    }

    bool aggressive = IsAggressive(movement.Position, life, world);
    float direction = target.IsUsable
        ? MathF.Sign(target.Position.X - movement.Position.X)
        : 0f;
    if (direction == 0f)
    {
      direction = previousDirection == 0f
          ? movement.Velocity.X < 0f ? -1f : 1f
          : MathF.Sign(previousDirection);
    }

    float nextJumpTimer = initialized ? jumpTimer : -100f;
    int jump = 0;
    if (movement.IsGrounded)
    {
      float frameCount = deltaTime * SimulationTicksPerSecond;
      nextJumpTimer += frameCount * (aggressive ? 2f : 1f);
      jump = ResolveJump(nextJumpTimer);
      if (jump > 0)
      {
        if (jump == 3)
        {
          nextJumpTimer = -200f;
        }
        else
        {
          nextJumpTimer = jump == 1 ? -1120f : -2120f;
        }
      }
    }

    NpcBehaviorPhase phase = target.IsUsable
        ? NpcBehaviorPhase.Chase
        : NpcBehaviorPhase.Idle;
    return
    [
      new NpcAiIntent(
          NpcAiIntentKind.SetBehaviorState,
          phase,
          actionPhase: 1 + jump,
          stateSlot0: direction,
          stateSlot1: nextJumpTimer)
    ];
  }

  private static int ResolveJump(float jumpTimer)
  {
    if (jumpTimer >= 0f)
    {
      return 1;
    }

    if (jumpTimer >= -1000f && jumpTimer <= -500f)
    {
      return 2;
    }

    return jumpTimer >= -2000f && jumpTimer <= -1500f ? 3 : 0;
  }

  private static bool IsAggressive(
      Vector2 position,
      NpcAiLifeFact life,
      NpcAiWorldFact world)
  {
    return world.IsKnown && life.IsKnown &&
        (!world.DayTime || life.CurrentLife != life.MaximumLife ||
         position.Y > world.WorldSurfaceY || world.SlimeRain);
  }
}
