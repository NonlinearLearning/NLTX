using System;
using System.Collections.Generic;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Ai;
using Terraria.Share.Attributes;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Inventory;
using Terraria.Share.Movement;
using Terraria.Share.Physics;

namespace Terraria.Unshared.Npc;

/// <summary>Captures the component values and observations requested by an NPC behavior.</summary>
public sealed class NpcAiSnapshotProvider : IAiSnapshotProvider<ArchEntity> {
  private const float MaximumTargetDistance = 3_000f;
  private readonly ArchWorld _world;
  private readonly QueryDescription _targetQuery = new QueryDescription().WithAll<
      EntityFactionComponent, LifeComponent, LocationComponent, InventoryComponent>();
  private readonly (Type Type, Func<ArchEntity, AiSnapshot, AiSnapshot> Read)[] _inputs;

  public NpcAiSnapshotProvider(
      ArchWorld world,
      Func<NpcAiWorldFact>? worldFacts = null) {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _inputs = [
      (typeof(LocationComponent), CopyComponent<LocationComponent>),
      (typeof(VelocityComponent), CopyComponent<VelocityComponent>),
      (typeof(GroundingComponent), CopyComponent<GroundingComponent>),
      (typeof(NpcAiTargetFact), CaptureTarget),
      (typeof(LifeComponent), CaptureLife),
      (typeof(NpcAiWorldFact), (_, snapshot) => snapshot.With(worldFacts?.Invoke() ?? default))
    ];
    FactTypes = Array.AsReadOnly(Array.ConvertAll(_inputs, static input => input.Type));
  }

  public IReadOnlyList<Type> FactTypes { get; }

  public AiSnapshot Capture(ArchEntity entity, IReadOnlyList<Type> requiredComponents) {
    ArgumentNullException.ThrowIfNull(requiredComponents);
    AiSnapshot snapshot = AiSnapshot.Empty;
    foreach (var (type, read) in _inputs) {
      if (requiredComponents.Contains(type)) {
        snapshot = read.Invoke(entity, snapshot);
      }
    }
    return snapshot;
  }

  private AiSnapshot CopyComponent<T>(ArchEntity entity, AiSnapshot snapshot) where T : unmanaged {
    return _world.TryGet(entity, out T value) ? snapshot.With(value) : snapshot;
  }

  private AiSnapshot CaptureLife(ArchEntity entity, AiSnapshot snapshot) {
    if (!_world.TryGet(entity, out LifeComponent life)) {
      // Missing life keeps the normal Slime jump timer active.
      return snapshot.With(default(LifeComponent));
    }
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(life.Maximum);
    return snapshot.With(life);
  }

  private AiSnapshot CaptureTarget(ArchEntity source, AiSnapshot snapshot) {
    if (!_world.TryGet(source, out LocationComponent location) ||
        !NearestEntityQuery.TryFind(
            _world, in _targetQuery, location.Coordinates, MaximumTargetDistance,
            (ArchEntity entity, in EntityFactionComponent faction, in LifeComponent life) =>
                entity != source && faction.Value == Faction.Friendly && life.IsAlive,
            out NearestEntityCandidate nearest)) {
      return snapshot.With(default(NpcAiTargetFact));
    }

    // Visibility is checked after selection. A nearer invisible player still takes precedence.
    bool hidden = _world.Has<InvisibilityComponent>(nearest.Entity) &&
        _world.Get<InvisibilityComponent>(nearest.Entity).IsActive;
    return snapshot.With(new NpcAiTargetFact(nearest.Position, IsVisible: !hidden, IsAlive: true));
  }
}
