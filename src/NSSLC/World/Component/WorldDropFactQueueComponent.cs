using System.Collections.Generic;

namespace Terraria.Unshared.World;

/// <summary>Tick-scoped drops produced by authoritative world operations.</summary>
/// <remarks>
/// 两个提交点（外部输入的 <c>WorldInputApply</c> 与内部请求的 <c>WorldInteractionCommit</c>）
/// 都写它，投影在屏障后每 tick 消费一次，因此掉落最早进入下一 tick 的 Item 提交。
/// </remarks>
public sealed class WorldDropFactQueueComponent
{
  private readonly List<WorldDropFact> _facts = [];

  public int Count => _facts.Count;

  public void Record(in WorldDropFact fact)
  {
    if (fact.ItemType <= 0 || fact.Stack <= 0)
    {
      return;
    }

    _facts.Add(fact);
  }

  public IReadOnlyList<WorldDropFact> Drain()
  {
    if (_facts.Count == 0)
    {
      return [];
    }

    WorldDropFact[] drained = _facts.ToArray();
    _facts.Clear();
    return drained;
  }

  public void Clear() => _facts.Clear();
}
