using System;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>
/// Owns entity creation for every content domain: definition lookup, composition assembly,
/// deferred tickets, runtime-handle registration and failure cleanup.
/// </summary>
/// <remarks>
/// 生成 owner 不认识任何内容族：定义通过只读 <see cref="IEntityDefinitionResolver" /> 取得，
/// 实例级输入只有归属、归因、位置和阵营。跨域调用方（发射、刷怪、会话）只写
/// <see cref="EntitySpawnQueueComponent" />，不自己装配组件，也不自己登记句柄。
/// <para>
/// 这里刻意不持有 <see cref="EntitySystem{TEntity}" />：那个类型要求一个可写的定义注册表，
/// 而生成方只应看到封口后的只读定义。
/// </para>
/// </remarks>
public sealed class EntitySpawnOwner
{
  private readonly ArchWorld _world;
  private readonly IEntityDefinitionResolver _definitions;
  private readonly EntityRuntimeRegistry _registry;
  private readonly ArchEntityDefinitionHost _host;

  public EntitySpawnOwner(
      ArchWorld world,
      IEntityDefinitionResolver definitions,
      EntityRuntimeRegistry registry)
  {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
    _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    _host = new ArchEntityDefinitionHost(_world, _registry);
  }

  /// <summary>
  /// Creates one entity from its definition, either immediately or through the current command buffer.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// A deferred creation is requested after the ECS commit barrier has already played back.
  /// </exception>
  public EntitySpawnResult TrySpawn(
      in EntitySpawnRequest request,
      EcsServerCommandBuffer? commands = null)
  {
    if (!_definitions.TryResolve(request.Definition, out EntityDefinition definition))
    {
      return new EntitySpawnResult(
          EntitySpawnStatus.DefinitionUnknown,
          default,
          ArchEntity.Null,
          $"Entity definition {request.Definition} is not registered.");
    }

    if (!_registry.TryResolve(request.Owner, out _))
    {
      return new EntitySpawnResult(
          EntitySpawnStatus.OwnerUnavailable,
          default,
          ArchEntity.Null,
          "The entity owner is not registered in the current world.");
    }

    if (commands is not null)
    {
      return SpawnDeferred(in request, definition, commands);
    }

    return SpawnImmediate(in request, definition);
  }

  private EntitySpawnResult SpawnImmediate(
      in EntitySpawnRequest request,
      EntityDefinition definition)
  {
    ArchEntity entity = _host.Create(definition, definition.CreateComponents());
    if (!_registry.TryGetHandle(entity, out EntityRuntimeHandle handle))
    {
      throw new InvalidOperationException("实体创建后未登记运行时句柄。");
    }

    try
    {
      // 实例级输入只有四样：出生位置、阵营、归属与归因。
      // 出厂速度、几何与寿命都是内容属性，由实体定义装配；几何由物理系统只读消费。
      _world.Add(
          entity,
          new EntityFactionComponent(request.Faction),
          new LocationComponent(request.Origin),
          new EntityOwnerComponent(request.Owner),
          request.Source);

      return new EntitySpawnResult(EntitySpawnStatus.Applied, handle, entity, null);
    }
    catch
    {
      // Creation rollback is structural transaction cleanup; normal termination is committed elsewhere.
      _registry.Remove(handle, out _);
      if (_world.IsAlive(entity))
      {
        _world.Destroy(entity);
      }

      throw;
    }
  }

  private EntitySpawnResult SpawnDeferred(
      in EntitySpawnRequest request,
      EntityDefinition definition,
      EcsServerCommandBuffer commands)
  {
    if (commands.IsPlayedBack)
    {
      throw new InvalidOperationException(
          "Entity creation cannot be deferred after the ECS commit barrier.");
    }

    EcsServerEntityCreationTicket ticket = _host.CreateDeferred(
        definition,
        definition.CreateComponents(),
        commands);
    ArchEntity bufferedEntity = ticket.BufferedEntity;
    commands.Add(bufferedEntity, new EntityFactionComponent(request.Faction));
    commands.Add(bufferedEntity, new LocationComponent(request.Origin));
    commands.Add(bufferedEntity, new EntityOwnerComponent(request.Owner));
    commands.Add(bufferedEntity, request.Source);

    if (ticket.RuntimeHandle is not EntityRuntimeHandle handle)
    {
      throw new InvalidOperationException(
          $"Entity definition {request.Definition} declares no identity, so the deferred creation " +
          "cannot be addressed by a runtime handle.");
    }

    return new EntitySpawnResult(
        EntitySpawnStatus.Deferred,
        handle,
        ArchEntity.Null,
        "Entity creation is pending the current tick commit barrier.",
        ticket);
  }
}
