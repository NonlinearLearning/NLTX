using System;
using System.Collections.Generic;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>
/// Owns entity termination for every content domain: eligibility, the terminated-handle journal
/// and the CommandBuffer destroy.
/// </summary>
/// <remarks>
/// 终止是<b>实体生命周期</b>的事实，不是某个内容族的私有语义。内容族只写
/// <see cref="EntityTerminationQueueComponent" />；去重、原因排序、句柄历史与结构提交都在这里。
/// </remarks>
public sealed class EntityLifecycleOwner
{
  private readonly ArchWorld _world;
  private readonly EntityRuntimeRegistry _registry;
  private readonly EntityTerminationJournal _journal;
  private EntityTerminationQueueComponent? _terminations;

  public EntityLifecycleOwner(
      ArchWorld world,
      EntityRuntimeRegistry registry,
      EntityTerminationJournal? journal = null)
  {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    _journal = journal ?? new EntityTerminationJournal(_registry.WorldScope);
  }

  /// <summary>Gets the termination history of this world.</summary>
  public EntityTerminationJournal Journal => _journal;

  private EntityTerminationQueueComponent Terminations =>
      _terminations ??= EntityTerminationQueue.Require(_world);

  /// <summary>Whether this owner shares its runtime registry with the given adapters.</summary>
  public bool SharesRuntimeRegistryWith(
      IEntityRuntimeResolver resolver,
      IEntityRuntimeHandleResolver handleResolver)
  {
    return ReferenceEquals(resolver, _registry) && ReferenceEquals(handleResolver, _registry);
  }

  /// <summary>Queues one termination for the lifecycle commit at the end of the tick.</summary>
  /// <exception cref="ArgumentOutOfRangeException">
  /// <paramref name="reason"/> is not a defined member, or <paramref name="tick"/> is negative.
  /// </exception>
  public EntityTerminationResult TryTerminate(
      EntityRuntimeHandle handle,
      EntityTerminationReason reason,
      long tick)
  {
    if (!Enum.IsDefined(reason))
    {
      throw new ArgumentOutOfRangeException(nameof(reason));
    }

    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    if (!_registry.TryResolve(handle, out ArchEntity entity))
    {
      if (_journal.Contains(handle))
      {
        return new EntityTerminationResult(
            EntityTerminationStatus.AlreadyTerminated, handle, reason, null);
      }

      return new EntityTerminationResult(
          EntityTerminationStatus.StaleReference, handle, reason,
          "The handle is stale or belongs to another world.");
    }

    if (!_world.IsAlive(entity) || !_world.Has<EntityLifecycleStateComponent>(entity))
    {
      return new EntityTerminationResult(
          EntityTerminationStatus.Rejected, handle, reason,
          "The resolved entity does not contain lifecycle state.");
    }

    if (_world.Get<EntityLifecycleStateComponent>(entity).Phase == EntityLifecyclePhase.Terminated)
    {
      return new EntityTerminationResult(
          EntityTerminationStatus.AlreadyTerminated, handle, reason, null);
    }

    Terminations.Enqueue(handle, reason, tick);
    return new EntityTerminationResult(
        EntityTerminationStatus.Applied, handle, reason, null);
  }

  /// <summary>Queues termination for every live entity owned by <paramref name="owner"/>.</summary>
  /// <returns>How many handles were newly queued.</returns>
  public int TerminateOwnedBy(
      EntityRuntimeHandle owner,
      EntityTerminationReason reason,
      long tick)
  {
    if (!owner.IsValid || !Enum.IsDefined(reason) || tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    EntityRuntimeHandle[] handles = new EntityRuntimeHandle[_registry.Count];
    int count = 0;
    foreach (KeyValuePair<EntityRuntimeHandle, ArchEntity> entry in _registry.Entities)
    {
      EntityRuntimeHandle handle = entry.Key;
      ArchEntity entity = entry.Value;
      if (_world.IsAlive(entity) && _world.Has<EntityOwnerComponent>(entity) &&
          _world.Get<EntityOwnerComponent>(entity).Owner.Matches(owner))
      {
        handles[count++] = handle;
      }
    }

    int terminated = 0;
    for (int index = 0; index < count; index++)
    {
      if (TryTerminate(handles[index], reason, tick).Succeeded)
      {
        terminated++;
      }
    }

    return terminated;
  }

  /// <summary>Commits one queued termination: marks the state, unregisters, destroys.</summary>
  /// <remarks>
  /// 句柄在**标记之后**立刻从注册表移除：同一 tick 后续系统再拿到旧句柄时，
  /// 解析失败比"解析到一个正在销毁的实体"更容易解释。
  /// </remarks>
  public EntityTerminationResult CommitTermination(
      EntityRuntimeHandle handle,
      EntityTerminationReason reason,
      EcsServerCommandBuffer? commands = null)
  {
    if (!_registry.TryResolve(handle, out ArchEntity entity))
    {
      return _journal.Contains(handle)
          ? new EntityTerminationResult(
              EntityTerminationStatus.AlreadyTerminated, handle, reason, null)
          : new EntityTerminationResult(
              EntityTerminationStatus.StaleReference, handle, reason, null);
    }

    if (!_world.IsAlive(entity) || !_world.Has<EntityLifecycleStateComponent>(entity))
    {
      return new EntityTerminationResult(
          EntityTerminationStatus.Rejected, handle, reason, "Entity is unavailable.");
    }

    ref EntityLifecycleStateComponent lifecycle =
        ref _world.Get<EntityLifecycleStateComponent>(entity);
    if (lifecycle.Phase == EntityLifecyclePhase.Terminated)
    {
      return new EntityTerminationResult(
          EntityTerminationStatus.AlreadyTerminated, handle, reason, null);
    }

    lifecycle = new EntityLifecycleStateComponent(EntityLifecyclePhase.Terminated);
    _registry.Remove(handle, out _);
    commands?.Destroy(entity);
    if (commands is null)
    {
      _world.Destroy(entity);
    }

    _journal.Record(handle);
    return new EntityTerminationResult(
        EntityTerminationStatus.Applied, handle, reason, null);
  }
}
