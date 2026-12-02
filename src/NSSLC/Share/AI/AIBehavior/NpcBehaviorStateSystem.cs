using System;
using System.Collections.Generic;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Ai;
using Terraria.Share.Entities;

namespace Terraria.Unshared.Npc;

/// <summary>Runs NPC AI and commits only the NPC behavior-state component.</summary>
/// <remarks>
/// A disabled NPC stops its binding so the behavior's cancellation intents run, then publishes the
/// default state: nothing may keep observing the phase or slots a disabled NPC had before.
/// </remarks>
public sealed class NpcBehaviorStateSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly AiEntitySystem<ArchEntity, NpcAiIntent> _ai;
  private readonly IAiSnapshotProvider<ArchEntity> _snapshots;
  private readonly QueryDescription _query = new QueryDescription().WithAll<
      AiComponent, AiBehaviorSelectionComponent, NpcBehaviorStateComponent>();

  public NpcBehaviorStateSystem(
      ArchWorld world,
      AiEntitySystem<ArchEntity, NpcAiIntent> ai,
      IAiSnapshotProvider<ArchEntity> snapshots)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _ai = ai ?? throw new ArgumentNullException(nameof(ai));
    _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
  }

  public override void Update(in EcsServerTickContext context)
  {
    float deltaTime = context.DeltaTime;
    World.Query(
        in _query,
        (ArchEntity entity, ref AiComponent aiComponent, ref NpcBehaviorStateComponent state) =>
        {
          if (!aiComponent.Enabled)
          {
            if (_ai.IsAttached(entity))
            {
              IReadOnlyList<NpcAiIntent> stopIntents = _ai.Stop(entity).Result.Intents;
              foreach (NpcAiIntent intent in stopIntents)
              {
                state = state.WithDecision(
                    intent.Phase,
                    intent.ActionPhase,
                    intent.StateSlot0,
                    intent.StateSlot1);
              }
            }

            // Stop emits the behavior's own reset values; the component still has to end at default.
            state = new NpcBehaviorStateComponent();
            return;
          }

          if (!_ai.IsAttached(entity))
          {
            return;
          }

          IReadOnlyList<NpcAiIntent> intents =
              _ai.Calculate(entity, in aiComponent, _snapshots, deltaTime).Result.Intents;
          foreach (NpcAiIntent intent in intents)
          {
            state = state.WithDecision(
                intent.Phase,
                intent.ActionPhase,
                intent.StateSlot0,
                intent.StateSlot1);
          }
        });
  }
}
