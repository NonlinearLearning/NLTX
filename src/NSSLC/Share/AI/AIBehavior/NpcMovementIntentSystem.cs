using System;
using System.Numerics;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Ai;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;
using MovementVelocityComponent = Terraria.Share.Movement.VelocityComponent;

namespace Terraria.Unshared.Npc;

/// <summary>Submits the selected behavior's movement request for the current tick.</summary>
public sealed class NpcMovementIntentSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly QueryDescription _query = new QueryDescription().WithAll<
      NpcBehaviorStateComponent,
      AiBehaviorSelectionComponent,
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
            ref AiBehaviorSelectionComponent selection,
            ref GroundingComponent grounding,
            ref MovementVelocityComponent velocity) =>
        {
          if (!_handles.TryGetHandle(entity, out EntityRuntimeHandle handle) || !handle.IsValid)
          {
            return;
          }

          float velocityX = velocity.LinearVelocity.X;
          float direction = state.StateSlot0;
          if (direction == 0f)
          {
            direction = velocityX < 0f ? -1f : 1f;
          }

          MovementIntent intent = selection.BehaviorId.Value switch
          {
            GuideAiBehavior.BehaviorId => GuideAiBehavior.CreateMovementIntent(
                in state, direction, grounding.IsGrounded, tick),
            SlimeAiBehavior.BehaviorId => SlimeAiBehavior.CreateMovementIntent(
                in state, direction, grounding.IsGrounded, velocityX, tick),
            _ => new MovementIntent(Vector2.Zero, tick, source: MovementIntentSource.Ai)
          };
          _ = movement.Write(entity, in intent);
        });
  }
}
