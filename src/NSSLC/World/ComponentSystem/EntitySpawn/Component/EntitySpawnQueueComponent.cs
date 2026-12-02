using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Terraria.Share.Entities;

/// <summary>Tick-scoped queue of entity creation requests consumed by the spawn owner.</summary>
/// <remarks>
/// 与 <c>EmissionQueueComponent</c> 同形：队列挂在专职的世界级实体上（单例），生产方只入队，
/// 生成 owner 每 tick 排空一次。严格同 tick：<see cref="Drain"/> 只返回本 tick 的请求，
/// 跨 tick 未排空的直接丢弃。生产方与排空方必须同相位，否则请求会落到一个永远不会被排空的 tick 上。
/// </remarks>
public sealed class EntitySpawnQueueComponent
{
  private readonly List<EntitySpawnRequest> _pending = [];
  private long _tick = -1;

  public int Count => _pending.Count;

  public void BeginTick(long tick)
  {
    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    if (_tick != tick)
    {
      _pending.Clear();
      _tick = tick;
    }
  }

  public void Enqueue(in EntitySpawnRequest request)
  {
    BeginTick(request.Tick);
    _pending.Add(request);
  }

  public IReadOnlyList<EntitySpawnRequest> Drain(long tick)
  {
    if (_tick != tick)
    {
      return Array.Empty<EntitySpawnRequest>();
    }

    EntitySpawnRequest[] requests = _pending.ToArray();
    _pending.Clear();
    return Array.AsReadOnly(requests);
  }

  public void Clear()
  {
    _pending.Clear();
    _tick = -1;
  }
}
