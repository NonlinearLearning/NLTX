using System;
using System.Collections.Generic;
using Arch.System;
using ArchWorld = Arch.Core.World;

namespace Terraria.Share.Entities;

/// <summary>Drains queued creation requests into the spawn owner once per tick.</summary>
/// <remarks>
/// 这是<b>唯一的实体生成入口</b>：任何内容族想生成实体都只写
/// <see cref="EntitySpawnQueueComponent" />，由本系统在固定的生成边界落地。
/// 放在排空方之前的生产方必须与它同相位：队列按 tick 号排空，跨相位会让请求落到
/// 一个永远不会被排空的 tick 上。
/// <para>
/// 排空结果逐条保留在 <see cref="Results" /> 里，失败不会抛出也不会静默丢弃——
/// 调用方或日志侧可以据此发现"请求了但没生成"。
/// </para>
/// </remarks>
public sealed class EntitySpawnRequestSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly EntitySpawnOwner _owner;
  private readonly List<EntitySpawnResult> _results = [];

  public EntitySpawnRequestSystem(
      ArchWorld world,
      EntitySpawnOwner owner)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _owner = owner ?? throw new ArgumentNullException(nameof(owner));
  }

  /// <summary>The results produced by the most recent drain.</summary>
  public IReadOnlyList<EntitySpawnResult> Results => _results;

  public override void Update(in EcsServerTickContext context)
  {
    _results.Clear();
    EntitySpawnQueueComponent queue = EntitySpawnQueue.Require(World);
    IReadOnlyList<EntitySpawnRequest> requests = queue.Drain(context.Tick);
    for (int index = 0; index < requests.Count; index++)
    {
      _results.Add(_owner.TrySpawn(requests[index], context.Commands));
    }
  }
}
