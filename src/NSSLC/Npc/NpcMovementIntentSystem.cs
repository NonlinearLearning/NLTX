using System;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;
using MovementVelocityComponent = Terraria.Share.Movement.VelocityComponent;

namespace Terraria.Unshared.Npc;

/// <summary>Turns committed NPC behavior state and current facts into Movement requests.</summary>
/// <remarks>
/// This is the Movement owner for NPC movement. It does not consume AI output values and never
/// writes NPC behavior state, Combat queues, location or velocity.
/// </remarks>
public sealed class NpcMovementIntentSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private const float SimulationTicksPerSecond = 60f;

  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly QueryDescription _query = new QueryDescription().WithAll<
      NpcBehaviorStateComponent,
      GroundingComponent,
      MovementVelocityComponent>();

  public NpcMovementIntentSystem(ArchWorld world, IEntityRuntimeHandleResolver handles)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _handles = handles ?? throw new ArgumentNullException(nameof(handles));
  }

  public override void Update(in EcsServerTickContext context)
  {
    long tick = context.Tick;
    MovementAccess movement = MovementRuntimeAccess.For(
        in context,
        new Terraria.Scheduling.NodeId("npc.movement.intent"),
        stableNodeOrder: 30);
    World.Query(
        in _query,
        (ArchEntity entity,
            ref NpcBehaviorStateComponent state,
            ref GroundingComponent grounding,
            ref MovementVelocityComponent velocity) =>
        {
          if (!_handles.TryGetHandle(entity, out EntityRuntimeHandle handle) || !handle.IsValid)
          {
            return;
          }

          bool isGuide = state.Phase is NpcBehaviorPhase.Idle or NpcBehaviorPhase.Wander;
          float direction = state.StateSlot0 == 0f
              ? MathF.Sign(velocity.LinearVelocity.X)
              : state.StateSlot0;
          if (direction == 0f)
          {
            direction = 1f;
          }

          float horizontalSpeed = velocity.LinearVelocity.X / SimulationTicksPerSecond;
          bool jumpRequested = false;
          float jumpSpeed = 0f;
          float desiredX;
          if (isGuide)
          {
            desiredX = state.Phase == NpcBehaviorPhase.Wander ? direction * 60f : 0f;
            jumpRequested = grounding.IsGrounded && state.ActionPhase == 2;
            jumpSpeed = jumpRequested ? 300f : 0f;
          }
          else if (state.Phase == NpcBehaviorPhase.Chase && grounding.IsGrounded)
          {
            horizontalSpeed *= 0.8f;
            if (MathF.Abs(horizontalSpeed) < 0.1f)
            {
              horizontalSpeed = 0f;
            }

            jumpRequested = state.ActionPhase > 1;
            if (jumpRequested)
            {
              horizontalSpeed += (state.ActionPhase == 4 ? 3f : 2f) * direction;
            }

            desiredX = horizontalSpeed * SimulationTicksPerSecond;
            jumpSpeed = jumpRequested
                ? state.ActionPhase == 4 ? 480f : 360f
                : 0f;
          }
          else if (state.Phase == NpcBehaviorPhase.Chase)
          {
            if (direction > 0f ? horizontalSpeed < 3f : horizontalSpeed > -3f)
            {
              horizontalSpeed = direction > 0f
                  ? horizontalSpeed > -0.01f ? horizontalSpeed + 0.2f : horizontalSpeed * 0.93f
                  : horizontalSpeed < 0.01f ? horizontalSpeed - 0.2f : horizontalSpeed * 0.93f;
            }

            desiredX = horizontalSpeed * SimulationTicksPerSecond;
          }
          else
          {
            desiredX = 0f;
          }

          MovementIntent intent = new(
              new System.Numerics.Vector2(desiredX, 0f),
              tick,
              jumpRequested: jumpRequested,
              source: MovementIntentSource.Ai,
              jumpSpeed: jumpSpeed);
          _ = movement.Write(entity, in intent);
        });
  }
}
