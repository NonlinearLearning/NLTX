using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Tick-scoped queue of termination requests consumed at the lifecycle commit.</summary>
/// <remarks>
/// 队列挂在专职的世界级实体上，因此生命周期 owner、命中裁决、寿命推进和物理响应都观察同一份
/// 待终止清单，不需要宿主把可变缓冲交给任何一方。
/// <para>
/// 每个句柄维护自己的请求号序列：同一 tick 的多条请求按入队顺序保留，去重与原因优先级
/// 由提交方决定，队列本身不替它排序。
/// </para>
/// </remarks>
public sealed class EntityTerminationQueueComponent
{
  private readonly List<EntityTerminationRequest> _pending = [];
  private readonly Dictionary<EntityRuntimeHandle, long> _nextRequestIds = [];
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

  public long Enqueue(EntityRuntimeHandle handle, EntityTerminationReason reason, long tick)
  {
    BeginTick(tick);
    if (!_nextRequestIds.TryGetValue(handle, out long current))
    {
      current = 0;
    }

    if (current == long.MaxValue)
    {
      throw new InvalidOperationException("The termination request identity sequence is exhausted.");
    }

    long requestId = current + 1;
    _nextRequestIds[handle] = requestId;
    _pending.Add(new EntityTerminationRequest(handle, reason, tick, requestId));
    return requestId;
  }

  public IReadOnlyList<EntityTerminationRequest> Drain(long tick)
  {
    if (_tick != tick)
    {
      return Array.Empty<EntityTerminationRequest>();
    }

    EntityTerminationRequest[] requests = _pending.ToArray();
    _pending.Clear();
    return Array.AsReadOnly(requests);
  }

  public bool Contains(EntityRuntimeHandle handle, long tick)
  {
    if (!handle.IsValid || _tick != tick)
    {
      return false;
    }

    for (int index = 0; index < _pending.Count; index++)
    {
      if (_pending[index].Handle.Matches(handle))
      {
        return true;
      }
    }

    return false;
  }

  public void Clear()
  {
    _pending.Clear();
    _tick = -1;
  }
}
