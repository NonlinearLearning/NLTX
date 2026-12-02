using System;

namespace Terraria.Share.Entities;

/// <summary>Lifecycle phase of one entity instance.</summary>
/// <remarks>
/// 实体是否有资格继续参与模拟，是<b>共享实体域</b>的事实，不是某个内容族的私有状态：
/// 物理响应、命中裁决、寿命推进和终止提交都读同一个相位，才能保证"已排队终止"的实体
/// 不会在同一 tick 里又被算一次命中。
/// </remarks>
public readonly record struct EntityLifecycleStateComponent
{
  public EntityLifecycleStateComponent(EntityLifecyclePhase phase)
  {
    if (!Enum.IsDefined(phase))
    {
      throw new ArgumentOutOfRangeException(nameof(phase));
    }

    Phase = phase;
  }

  public EntityLifecyclePhase Phase { get; }

  public bool IsActive => Phase == EntityLifecyclePhase.Active;
}

/// <summary>Ordered lifecycle phase of an entity instance.</summary>
public enum EntityLifecyclePhase : byte
{
  /// <summary>参与模拟。</summary>
  Active = 0,

  /// <summary>已排队终止，本 tick 不再产生新的响应。</summary>
  PendingTerminate = 1,

  /// <summary>已终止；实体可能尚未销毁。</summary>
  Terminated = 2
}
