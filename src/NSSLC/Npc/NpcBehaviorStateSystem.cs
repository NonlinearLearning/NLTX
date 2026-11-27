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
public sealed class NpcBehaviorStateSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly AiEntitySystem<ArchEntity, NpcAiIntent>? _ai;
  private readonly AiRequirements? _manualRequirements;
  private readonly Func<
      AiComponent,
      NpcBehaviorStateComponent,
      AiSnapshot,
      float,
      IReadOnlyList<NpcAiIntent>>? _manualCalculator;
  private readonly IAiSnapshotProvider<ArchEntity> _snapshots;
  private readonly QueryDescription _query = new QueryDescription().WithAll<
      AiComponent, AiBehaviorSelectionComponent, NpcBehaviorStateComponent>();

  public NpcBehaviorStateSystem(
      ArchWorld world,
      AiEntitySystem<ArchEntity, NpcAiIntent> ai,
      IAiSnapshotProvider<ArchEntity> snapshots,
      NpcAiCatalog catalog)
      : this(world, ai ?? throw new ArgumentNullException(nameof(ai)), snapshots, null, null)
  {
    ArgumentNullException.ThrowIfNull(catalog);
    NpcAiIntentCommitTable.EnsureComplete();
    foreach (NpcAiBehaviorDeclaration declaration in catalog.Declarations)
    {
      NpcAiIntentCommitTable.EnsureDispatches(declaration.Emits, declaration.Behavior.BehaviorType);
    }
  }

  public NpcBehaviorStateSystem(
      ArchWorld world,
      IAiSnapshotProvider<ArchEntity> snapshots,
      AiRequirements manualRequirements,
      Func<
          AiComponent,
          NpcBehaviorStateComponent,
          AiSnapshot,
          float,
          IReadOnlyList<NpcAiIntent>> manualCalculator)
      : this(world, null, snapshots, manualRequirements, manualCalculator)
  {
  }

  private NpcBehaviorStateSystem(
      ArchWorld world,
      AiEntitySystem<ArchEntity, NpcAiIntent>? ai,
      IAiSnapshotProvider<ArchEntity> snapshots,
      AiRequirements? manualRequirements,
      Func<
          AiComponent,
          NpcBehaviorStateComponent,
          AiSnapshot,
          float,
          IReadOnlyList<NpcAiIntent>>? manualCalculator)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    if ((ai is null) == (manualCalculator is null) ||
        (manualRequirements is null) != (manualCalculator is null))
    {
      throw new ArgumentException(
          "Provide either the shared AI runtime or a direct calculator with requirements.");
    }

    _ai = ai;
    _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
    _manualRequirements = manualRequirements;
    _manualCalculator = manualCalculator;
  }

  public override void Update(in EcsServerTickContext context)
  {
    long tick = context.Tick;
    float deltaTime = context.DeltaTime;
    World.Query(
        in _query,
        (ArchEntity entity, ref AiComponent aiComponent, ref NpcBehaviorStateComponent state) =>
        {
          if (!aiComponent.Enabled)
          {
            return;
          }

          IReadOnlyList<NpcAiIntent> intents;
          if (_manualCalculator is not null)
          {
            intents = _manualCalculator(
                aiComponent,
                state,
                _snapshots.Capture(entity, _manualRequirements!.Components),
                deltaTime);
          }
          else
          {
            if (_ai is null || !_ai.IsAttached(entity))
            {
              return;
            }

            intents = _ai.Calculate(entity, in aiComponent, _snapshots, deltaTime).Result.Intents;
          }

          foreach (NpcAiIntent intent in intents)
          {
            NpcAiIntentCommit commit = NpcAiIntentCommitTable.Get(intent.Kind);
            NpcAiCommitContext commitContext = new(tick, ref state);
            commit.Handler(ref commitContext, in intent);
          }
        });
  }
}
