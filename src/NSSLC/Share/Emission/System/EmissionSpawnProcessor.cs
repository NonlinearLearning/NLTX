using System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Share.Emission;

/// <summary>
/// Turns one shared emission intent into a generic entity spawn request.
/// </summary>
/// <remarks>
/// 这是<b>发射域到生成 owner 的唯一接缝</b>，也是 B2 要求的通用 emission processor。
/// 它只做三件事：内容 id → 实体定义 id、发射者 → 归属、发射者阵营 → 生成阵营。
/// 装配组件、登记句柄与创建实体都是 <see cref="EntitySpawnOwner" /> 的职责，
/// 本类型即使整个删掉也不会带走生成行为。
/// <para>
/// 内容族通过只读 <see cref="IEmissionContentResolver" /> 提供 id 映射，因此本类型不认识
/// 任何具体内容族：玩家物品、NPC 射击、链式弹共用同一条路。
/// </para>
/// <para>
/// 排空按 tick 号进行，所以本处理器必须与 <see cref="EntitySpawnRequestSystem" /> 处于
/// <b>同一段且排在它之前</b>——晚于生成排空会让请求停在队列里，下一次入队时被清掉。
/// </para>
/// </remarks>
public sealed class EmissionSpawnProcessor : IEmissionDrainProcessor<EmissionDrainResult>
{
  private readonly ArchWorld _world;
  private readonly IEmissionContentResolver _contents;
  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly IEntityRuntimeResolver _resolver;

  public EmissionSpawnProcessor(
      ArchWorld world,
      IEmissionContentResolver contents,
      IEntityRuntimeHandleResolver handles,
      IEntityRuntimeResolver resolver)
  {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _contents = contents ?? throw new ArgumentNullException(nameof(contents));
    _handles = handles ?? throw new ArgumentNullException(nameof(handles));
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
  }

  public EmissionDrainResult Process(in EmissionRequest request, long tick)
  {
    if (!_contents.TryResolve(request.ContentId, out EntityId definition))
    {
      return Record(request, EmissionDrainStatus.DefinitionUnknown);
    }

    // 发射者必须是本世界注册过的实体：归属与阵营都从它推导，解析不到就不猜。
    if (!_resolver.TryResolve(request.Emitter, out ArchEntity emitter) ||
        emitter == ArchEntity.Null ||
        !_world.IsAlive(emitter) ||
        !_handles.TryGetHandle(emitter, out EntityRuntimeHandle emitterHandle))
    {
      return Record(request, EmissionDrainStatus.EmitterUnavailable);
    }

    EntitySpawnQueue.Enqueue(
        _world,
        new EntitySpawnRequest(
            definition,
            emitterHandle,
            new EntitySourceMetadataComponent(
                sourceKind: "emission",
                sourceId: request.ContentId),
            origin: request.Origin,
            faction: ResolveFaction(emitter),
            tick: tick));
    return Record(request, EmissionDrainStatus.Enqueued);
  }

  /// <summary>
  /// 阵营跟随发射者：玩家发射的属于 Friendly，敌对 NPC 发射的属于 Hostile，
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
