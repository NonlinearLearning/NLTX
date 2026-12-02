using System.Collections.Generic;

namespace Terraria.Unshared.Player;

/// <summary>Tick-scoped facts describing what the Player domain did with each input request.</summary>
/// <remarks>
/// 提交事实与请求分开：请求是"希望改成什么"，事实是"实际变成了什么"。只有事实可以进投影，
/// 否则客户端看到的是它自己发来的值，而不是被规则改写后的权威值。
/// </remarks>
public sealed class PlayerInputCommitFactQueueComponent
{
  private readonly List<PlayerInputCommitFact> _facts = [];

  public int Count => _facts.Count;

  public void Record(in PlayerInputCommitFact fact) => _facts.Add(fact);

  /// <summary>Read-only view used by callers that need the facts before the projection drains them.</summary>
  public IReadOnlyList<PlayerInputCommitFact> Snapshot() => _facts.ToArray();

  public IReadOnlyList<PlayerInputCommitFact> Drain()
  {
    if (_facts.Count == 0)
    {
      return [];
    }

    PlayerInputCommitFact[] drained = _facts.ToArray();
    _facts.Clear();
    return drained;
  }

  public void Clear() => _facts.Clear();
}
