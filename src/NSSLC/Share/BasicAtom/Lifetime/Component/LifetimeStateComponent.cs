using System;

namespace Terraria.Share.Entities;

/// <summary>Tracks finite entity lifetime in simulation ticks.</summary>
/// <remarks>
/// 寿命是<b>实体生命周期</b>的事实，不是某个内容族的私有状态：任何"到点就消失"的实体
/// （弹体、临时召唤物、持续效果载体）都用同一份状态和同一个推进点。
/// 内容只提供初始 tick 数与到期原因映射。
/// </remarks>
public readonly record struct LifetimeStateComponent
{
  public LifetimeStateComponent(int remainingTicks)
  {
    if (remainingTicks < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(remainingTicks));
    }

    RemainingTicks = remainingTicks;
  }

  public int RemainingTicks { get; }

  public bool IsExpired => RemainingTicks == 0;

  public LifetimeStateComponent Advance()
  {
    return new LifetimeStateComponent(Math.Max(0, RemainingTicks - 1));
  }
}
