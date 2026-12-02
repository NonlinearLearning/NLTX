using System;
using System.Numerics;
using Terraria.Share.Ai;
using Terraria.Share.Movement;
using Terraria.Share.Physics;

namespace Terraria.Unshared.Npc;

/// <summary>
/// Homeless Guide subset of the original AI_007_TownEntities behavior.
///
/// The ECS movement system owns gravity and collision. This behavior supplies the same
/// observable idle/walk intent, acceleration target and the small jump used to recover from a
/// horizontal obstruction.
/// </summary>
public sealed class GuideAiBehavior : AiBehavior<NpcAiIntent>
{
  public const string BehaviorId = "Guide";
  private const float ModeDurationSeconds = 4f;

  private float _modeTime;
  private int _direction = 1;
  private bool _walking;
  private bool _blockedLastTick;

  /// <summary>
  /// Creates one runtime. The read contract comes from the composition-root declaration, so this
  /// behavior cannot disagree with what the catalog publishes.
  /// </summary>
  public GuideAiBehavior(AiRequirements requirements) : base(requirements)
  {
  }

  internal static MovementIntent CreateMovementIntent(
      in NpcBehaviorStateComponent state, float direction, bool grounded, long tick)
  {
    float desiredX = state.Phase == NpcBehaviorPhase.Wander ? direction * 60f : 0f;
    bool jump = grounded && state.ActionPhase == 2;
    return new MovementIntent(
        new Vector2(desiredX, 0f), tick, jumpRequested: jump,
        source: MovementIntentSource.Ai, jumpSpeed: jump ? 300f : 0f);
  }

  protected override void CalculateCore(
      AiSnapshot snapshot,
      float deltaTime,
      AiOutput<NpcAiIntent> output)
  {
    GroundingComponent grounding = snapshot.Get<GroundingComponent>();
    VelocityComponent velocity = snapshot.Get<VelocityComponent>();
    _modeTime += deltaTime;
    if (_modeTime >= ModeDurationSeconds)
    {
      _modeTime = 0f;
      _walking = !_walking;
      if (_walking)
      {
        _direction = -_direction;
      }
    }

    NpcBehaviorPhase phase = _walking ? NpcBehaviorPhase.Wander : NpcBehaviorPhase.Idle;
    bool blocked = _walking && grounding.IsGrounded && _modeTime > 0.25f &&
        MathF.Abs(velocity.LinearVelocity.X) < 0.05f;
    bool jumpRequested = blocked && !_blockedLastTick;
    if (jumpRequested)
    {
      _direction = -_direction;
    }
    _blockedLastTick = blocked;
    output.Emit(new NpcAiIntent(
        phase,
        actionPhase: jumpRequested ? 2 : 0,
        stateSlot0: _direction,
        stateSlot1: _modeTime));
  }

  protected override void StopCore(AiOutput<NpcAiIntent> output)
  {
    _modeTime = 0f;
    _direction = 1;
    _walking = false;
    _blockedLastTick = false;
    output.Emit(new NpcAiIntent());
  }
}
