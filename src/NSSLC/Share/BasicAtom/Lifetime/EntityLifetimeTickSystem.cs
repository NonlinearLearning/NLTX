using System;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Advances entity lifetime and queues expiry for the lifecycle commit.</summary>
/// <remarks>
/// 到期不直接销毁实体：它只写 <see cref="EntityTerminationQueueComponent" />，由
/// <see cref="EntityTerminationCommitSystem" /> 在生命周期边界统一提交。这样"到点消失"和
/// "命中耗尽消失"走同一条销毁路径，原因优先级也只有一处定义。
/// <para>
/// 已经在本 tick 排队的实体不再重复递减：同一 tick 里既到期又被命中打空的实体，
/// 预算耗尽那条证据更具体，递减到 0 也改变不了它已排队的事实。
/// </para>
/// </remarks>
public sealed class EntityLifetimeTickSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly QueryDescription _query = new QueryDescription()
      .WithAll<LifetimeStateComponent>();

  public EntityLifetimeTickSystem(
      ArchWorld world,
      IEntityRuntimeHandleResolver handles)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _handles = handles ?? throw new ArgumentNullException(nameof(handles));
  }

  /// <summary>Entities whose lifetime expired during the most recent update.</summary>
  public int ExpiredThisTick { get; private set; }

  public override void Update(in EcsServerTickContext context)
  {
    long tick = context.Tick;
    ExpiredThisTick = 0;
    // 在查询之外解析队列实体：Require 内部本身要跑一次查询。
    EntityTerminationQueueComponent terminations = EntityTerminationQueue.Require(World);
    World.Query(
        in _query,
        (ArchEntity entity, ref LifetimeStateComponent lifetime) =>
        {
          if (World.Has<EntityLifecycleStateComponent>(entity) &&
              !World.Get<EntityLifecycleStateComponent>(entity).IsActive)
          {
            return;
          }

          if (!lifetime.IsExpired)
          {
            lifetime = lifetime.Advance();
            if (!lifetime.IsExpired)
            {
              return;
            }
          }

          if (_handles.TryGetHandle(entity, out EntityRuntimeHandle handle))
          {
            _ = terminations.Enqueue(handle, EntityTerminationReason.Expired, tick);
            ExpiredThisTick++;
          }
        });
  }
}
