using System;
using System.Numerics;
using Terraria.Share.Ai;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Physics;

namespace Terraria.Unshared.Npc;

/// <summary>
/// Ordinary type-1 subset of the original AI_001_Slimes behavior.
///
/// The original slime counts grounded frames before jumping, accelerates toward its target while
/// airborne, and damps horizontal speed while resting. The spatial system applies gravity and
/// collision after this behavior emits the intent.
/// </summary>
public sealed class SlimeAiBehavior : AiBehavior<NpcAiIntent>
{
  public const string BehaviorId = "Slime";
  private const float SimulationTicksPerSecond = 60f;
  private const float InitialJumpTimer = -100f;
  private float _jumpTimer = InitialJumpTimer;
  private float _direction = 1f;

  /// <summary>
  /// Creates one runtime. The read contract comes from the composition-root declaration, so this
  /// behavior cannot disagree with what the catalog publishes.
  /// </summary>
  public SlimeAiBehavior(AiRequirements requirements) : base(requirements)
  {
  }

  internal static MovementIntent CreateMovementIntent(
      in NpcBehaviorStateComponent state, float direction, bool grounded, float velocityX, long tick)
  {
    if (state.Phase != NpcBehaviorPhase.Chase)
    {
      return new MovementIntent(Vector2.Zero, tick, source: MovementIntentSource.Ai);
    }

    float speed = velocityX / SimulationTicksPerSecond;
    float jumpSpeed = 0f;
    if (grounded)
    {
      speed *= 0.8f;
      if (MathF.Abs(speed) < 0.1f)
      {
        speed = 0f;
      }

      if (state.ActionPhase > 1)
      {
        bool highJump = state.ActionPhase == 4;
        speed += (highJump ? 3f : 2f) * direction;
        jumpSpeed = highJump ? 480f : 360f;
      }
    }
    else if (direction > 0f && speed < 3f)
    {
      speed = speed > -0.01f ? speed + 0.2f : speed * 0.93f;
    }
    else if (direction < 0f && speed > -3f)
    {
      speed = speed < 0.01f ? speed - 0.2f : speed * 0.93f;
    }

    return new MovementIntent(
        new Vector2(speed * SimulationTicksPerSecond, 0f), tick, jumpRequested: jumpSpeed > 0f,
        source: MovementIntentSource.Ai, jumpSpeed: jumpSpeed);
  }

  protected override void CalculateCore(
      AiSnapshot snapshot,
      float deltaTime,
      AiOutput<NpcAiIntent> output)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deltaTime);
    Vector2 position = snapshot.Get<LocationComponent>().Coordinates;
    NpcAiTargetFact target = snapshot.Get<NpcAiTargetFact>();
    if (target.IsUsable && target.Position.X != position.X) {
      _direction = MathF.Sign(target.Position.X - position.X);
    }

    int jump = 0;
    if (snapshot.Get<GroundingComponent>().IsGrounded) {
      LifeComponent life = snapshot.Get<LifeComponent>();
      NpcAiWorldFact world = snapshot.Get<NpcAiWorldFact>();
      bool aggressive = world.IsKnown && life.Maximum > 0 &&
          (!world.DayTime || life.Current < life.Maximum ||
           position.Y > world.WorldSurfaceY || world.SlimeRain);
      jump = AdvanceJumpTimer(deltaTime * SimulationTicksPerSecond * (aggressive ? 2f : 1f));
    }

    output.Emit(new NpcAiIntent(
        target.IsUsable ? NpcBehaviorPhase.Chase : NpcBehaviorPhase.Idle,
        actionPhase: 1 + jump,
        stateSlot0: _direction,
        stateSlot1: _jumpTimer));
  }

  protected override void StopCore(AiOutput<NpcAiIntent> output)
  {
    _jumpTimer = InitialJumpTimer;
    _direction = 1f;
    output.Emit(new NpcAiIntent());
  }

  private int AdvanceJumpTimer(float frames) {
    _jumpTimer += frames;
    switch (_jumpTimer) {
      case >= 0f:
        _jumpTimer = -1120f;
        return 1;
      case >= -1000f and <= -500f:
        _jumpTimer = -2120f;
        return 2;
      case >= -2000f and <= -1500f:
        _jumpTimer = -200f;
        return 3;
      default:
        return 0;
    }
  }
}
