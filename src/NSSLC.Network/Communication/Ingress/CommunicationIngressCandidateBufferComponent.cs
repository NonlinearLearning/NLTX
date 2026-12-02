using System.Collections.Generic;

namespace Terraria.Network;

/// <summary>This tick's ordered ingress candidates, the cutoff that closed them, and any deferral.</summary>
/// <remarks>
/// 准备节点只填候选、不消费；会话节点按全局入站序号逐条取用。延期的消息留在队首而不是被
/// 追加到队尾：后来的冲突请求必须排在它后面，否则一次预算不足就会改写因果顺序。
/// </remarks>
public sealed class CommunicationIngressCandidateBufferComponent
{
  private readonly List<CommunicationIngressCandidate> _candidates = [];
  private readonly List<CommunicationIngressCandidate> _retained = [];

  /// <summary>Highest ingress sequence this candidate range covers; zero before the first tick.</summary>
  public long CutoffSequence { get; private set; }

  public int Count => _candidates.Count;

  public int RetainedCount => _retained.Count;

  public IReadOnlyList<CommunicationIngressCandidate> Candidates => _candidates;

  /// <summary>
  /// Starts this tick's range: deferred messages go back in front, then the cutoff is recorded.
  /// </summary>
  public void Begin(long cutoffSequence)
  {
    _candidates.Clear();
    if (_retained.Count > 0)
    {
      _candidates.AddRange(_retained);
      _retained.Clear();
    }

    CutoffSequence = cutoffSequence;
  }

  public void Add(CommunicationIngressCandidate candidate)
  {
    ArgumentNullException.ThrowIfNull(candidate);
    _candidates.Add(candidate);
  }

  /// <summary>Removes and returns the candidate at <paramref name="index"/>.</summary>
  public CommunicationIngressCandidate TakeAt(int index)
  {
    CommunicationIngressCandidate taken = _candidates[index];
    _candidates.RemoveAt(index);
    return taken;
  }

  /// <summary>Keeps a candidate for the next tick, at its current position in the order.</summary>
  /// <remarks>
  /// 延期次数随消息一起留存：来源序号只被消费一次，因此"这一条已经验过序"也必须能跨轮读到，
  /// 否则下一轮重验会把合法延期判成重复包。
  /// </remarks>
  public void Retain(int index)
  {
    _retained.Add(_candidates[index].WithDeferral());
    _candidates.RemoveAt(index);
  }

  public void Clear()
  {
    _candidates.Clear();
    _retained.Clear();
    CutoffSequence = 0;
  }
}
