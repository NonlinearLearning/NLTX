using System;
using System.Collections.Generic;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Ai;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Physics;

namespace Terraria.Unshared.Npc;

/// <summary>Creates and owns the shared AI registry used by server NPC entities.</summary>
/// <remarks>
/// Behaviors are registered from a sealed <see cref="AiBehaviorCatalog{TIntent}"/>: the catalog is
/// the single statement of which NPC behaviors exist and what each reads. Construction proves the
/// declared reads are projectable before any entity is bound.
/// </remarks>
public sealed class NpcAiRuntime : IDisposable
{
  private bool _disposed;

  public NpcAiRuntime(ArchWorld world, NpcAiSnapshotProvider? snapshots = null)
      : this(CreateCatalog(), snapshots ?? new NpcAiSnapshotProvider(world))
  {
    ArgumentNullException.ThrowIfNull(world);
  }

  public NpcAiRuntime(
      AiBehaviorCatalog<NpcAiIntent> catalog,
      NpcAiSnapshotProvider snapshots)
  {
    ArgumentNullException.ThrowIfNull(catalog);
    ArgumentNullException.ThrowIfNull(snapshots);
    if (!catalog.IsSealed)
    {
      throw new ArgumentException(
          "Seal the NPC AI catalog before creating the runtime.", nameof(catalog));
    }

    EnsureProjectable(catalog, snapshots);
    AiSystem<NpcAiIntent> system = new();
    foreach (AiBehaviorDeclaration<NpcAiIntent> declaration in catalog.Declarations)
    {
      system.Register(declaration);
    }

    Entities = new AiEntitySystem<ArchEntity, NpcAiIntent>(system);
    Catalog = catalog;
    Snapshots = snapshots;
  }

  /// <summary>The declarations this runtime registers.</summary>
  public AiBehaviorCatalog<NpcAiIntent> Catalog { get; }

  public AiEntitySystem<ArchEntity, NpcAiIntent> Entities { get; }

  public NpcAiSnapshotProvider Snapshots { get; }

  public void Attach(ArchEntity entity, in AiComponent component)
  {
    ObjectDisposedException.ThrowIf(_disposed, this);
    Entities.Attach(entity, component);
  }

  public bool TryDetach(
      ArchEntity entity,
      out AiEntityResult<ArchEntity, NpcAiIntent> result)
  {
    ObjectDisposedException.ThrowIf(_disposed, this);
    return Entities.TryDetach(entity, out result);
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    Entities.Dispose();
  }

  private static AiBehaviorCatalog<NpcAiIntent> CreateCatalog() {
    // Both bindings stop if any movement component is missing, including position for the Guide.
    AiRequirements movement = AiRequirements.Empty
        .Require<LocationComponent>()
        .Require<VelocityComponent>()
        .Require<GroundingComponent>();
    AiBehaviorCatalog<NpcAiIntent> catalog = new();
    catalog.Add(AiBehaviorDeclaration<NpcAiIntent>.For<GuideAiBehavior>(
        static reads => new GuideAiBehavior(reads), movement));
    catalog.Add(AiBehaviorDeclaration<NpcAiIntent>.For<SlimeAiBehavior>(
        static reads => new SlimeAiBehavior(reads),
        movement.Require<NpcAiTargetFact>().Require<LifeComponent>().Require<NpcAiWorldFact>()));
    catalog.Seal();
    return catalog;
  }

  private static void EnsureProjectable(
      AiBehaviorCatalog<NpcAiIntent> catalog,
      NpcAiSnapshotProvider snapshots)
  {
    List<string> unprojectable = [];
    foreach (AiBehaviorDeclaration<NpcAiIntent> declaration in catalog.Declarations)
    {
      foreach (Type factType in declaration.Reads.Components)
      {
        if (!snapshots.FactTypes.Contains(factType))
        {
          unprojectable.Add(
              $"{declaration.BehaviorType.FullName} reads {factType.FullName}");
        }
      }
    }

    if (unprojectable.Count != 0)
    {
      throw new InvalidOperationException(
          "The NPC snapshot provider cannot project declared AI inputs: " +
          string.Join("; ", unprojectable));
    }
  }
}
