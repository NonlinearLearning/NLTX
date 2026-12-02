using System;

namespace Terraria.Share.Physics;

/// <summary>Tile-bounce parameters and remaining bounce count for one entity instance.</summary>
/// <remarks>
/// 反弹次数与交互预算共用同一份消耗计数（<see cref="InteractionBudgetComponent" />）：
/// 本组件只保留内容参数与"还能反弹几次"，避免同一件事有两个真源。
/// </remarks>
public readonly record struct PhysicsBouncePolicyComponent
{
  /// <summary>无限反弹的哨兵值：只受寿命约束。</summary>
  public const int UnlimitedBounces = -1;

  public PhysicsBouncePolicyComponent(
      int maximumBounces,
      int budgetCost,
      float speedScale,
      PhysicsBounceConsumeOrder consumeOrder)
  {
    if (maximumBounces < UnlimitedBounces)
    {
      throw new ArgumentOutOfRangeException(nameof(maximumBounces));
    }

    if (budgetCost < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(budgetCost));
    }

    if (!float.IsFinite(speedScale) || speedScale < 0f)
    {
      throw new ArgumentOutOfRangeException(nameof(speedScale));
    }

    if (!Enum.IsDefined(consumeOrder))
    {
      throw new ArgumentOutOfRangeException(nameof(consumeOrder));
    }

    MaximumBounces = maximumBounces;
    BudgetCost = budgetCost;
    SpeedScale = speedScale;
    ConsumeOrder = consumeOrder;
  }

  /// <summary>剩余反弹次数；<see cref="UnlimitedBounces" /> 表示无限。</summary>
  public int MaximumBounces { get; }

  /// <summary>每次反弹消耗多少交互预算；0 表示不消耗。</summary>
  public int BudgetCost { get; }

  /// <summary>反弹后速度保留的比例。</summary>
  public float SpeedScale { get; }

  /// <summary>何时把一次反弹计入预算。</summary>
  public PhysicsBounceConsumeOrder ConsumeOrder { get; }

  public bool HasBouncesLeft => MaximumBounces != 0;

  public PhysicsBouncePolicyComponent WithOneBounceConsumed()
  {
    return MaximumBounces <= 0
        ? this
        : new PhysicsBouncePolicyComponent(
            MaximumBounces - 1,
            BudgetCost,
            SpeedScale,
            ConsumeOrder);
  }
}
