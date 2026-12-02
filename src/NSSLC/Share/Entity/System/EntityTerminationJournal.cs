using System;
using System.Collections.Generic;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Remembers which entity handles already reached the terminated state.</summary>
/// <remarks>
/// 实体存活时"已终止"由 <see cref="EntityLifecycleStateComponent" /> 承载，实体销毁后组件随之消失，
/// 只剩这份历史能把「已终止」与「陈旧句柄」区分开。没有它，重复终止会被误报成陈旧引用。
/// <para>
/// 边界与会话一致：只接受同一世界作用域的句柄；<see cref="Clear" /> 用于整世界回收。
/// </para>
/// </remarks>
public sealed class EntityTerminationJournal
{
  private readonly HashSet<EntityRuntimeHandle> _terminated = [];
  private readonly long _worldScope;

  public EntityTerminationJournal(long worldScope)
  {
    _worldScope = worldScope;
  }

  public long WorldScope => _worldScope;

  public int Count => _terminated.Count;

  public bool Contains(EntityRuntimeHandle handle)
  {
    return _terminated.Contains(handle);
  }

  public void Record(EntityRuntimeHandle handle)
  {
    if (!handle.IsValid || handle.WorldScope != _worldScope)
    {
      throw new ArgumentException("The runtime handle belongs to another world.", nameof(handle));
    }

    _terminated.Add(handle);
  }

  public void Clear()
  {
    _terminated.Clear();
  }
}
