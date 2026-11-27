using System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Emission;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Unshared.Projectiles;

/// <summary>
/// Resolves emission intents into Projectile spawn requests.
/// </summary>
/// <remarks>
/// This processor contains the Projectile-specific part of the emission seam: content lookup,
/// emitter validation, faction derivation and construction of the Projectile spawn request. The
/// shared <see cref="EmissionDrainSystem{TResult}" /> owns queue draining and invokes this type
/// once for each intent.
/// </remarks>
public sealed class ProjectileEmissionDrainProcessor
    : IEmissionDrainProcessor<EmissionDrainResult>
{
  private readonly ArchWorld _world;
  private readonly ProjectileCatalog _definitions;
  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly IEntityRuntimeResolver _resolver;

  public ProjectileEmissionDrainProcessor(
      ArchWorld world,
      ProjectileCatalog definitions,
      IEntityRuntimeHandleResolver handles,
      IEntityRuntimeResolver resolver)
  {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
    _handles = handles ?? throw new ArgumentNullException(nameof(handles));
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
  }

  public EmissionDrainResult Process(in EmissionRequest request, long tick)
  {
    ProjectileId definitionId = new(request.ContentId);
    if (!_definitions.TryGet(definitionId, out _))
    {
      return Record(request, EmissionDrainStatus.DefinitionUnknown);
    }

    // 发射者必须是本世界注册过的实体：归属与阵营都从它推导，解析不到就不猜。
    if (!_resolver.TryResolve(request.Emitter, out ArchEntity emitter) ||
        !_world.IsAlive(emitter) ||
        !_handles.TryGetHandle(emitter, out EntityRuntimeHandle emitterHandle))
    {
      return Record(request, EmissionDrainStatus.EmitterUnavailable);
    }

    ProjectileSpawnRequests.Enqueue(
        _world,
        new ProjectileSpawnRequest(
            definitionId,
            emitterHandle,
            new ProjectileSourceMetadataComponent(
                sourceKind: "emission",
                sourceId: request.ContentId),
            position: request.Origin,
            faction: ResolveFaction(emitter)),
        tick);
    return Record(request, EmissionDrainStatus.Enqueued);
  }

  /// <summary>
  /// 阵营跟随发射者：玩家发射的弹体属于 Friendly，敌对 NPC 发射的属于 Hostile，
  /// 缺阵营组件的按 Neutral 处理，与共享 <see cref="Faction" /> 的默认值一致。
  /// </summary>
  private Faction ResolveFaction(ArchEntity emitter)
  {
    return _world.Has<EntityFactionComponent>(emitter)
        ? _world.Get<EntityFactionComponent>(emitter).Value
        : Faction.Neutral;
  }

  private static EmissionDrainResult Record(
      in EmissionRequest request,
      EmissionDrainStatus status)
  {
    return new EmissionDrainResult(request.ContentId, status);
  }
}
