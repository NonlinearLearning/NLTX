namespace Terraria.Network;

/// <summary>One ordered ingress candidate with the tick it entered and how often it was deferred.</summary>
/// <remarks>
/// <see cref="IngressTick"/> 是首次进入候选范围的 tick，延期不会改写它；
/// 交接时用新的目标 tick 构造请求，来源仍可追溯到最初那一条入站序号。
/// </remarks>
public sealed record CommunicationIngressCandidate
{
  public CommunicationIngressCandidate(
      CommunicationIngressEvent ingressEvent,
      long ingressTick,
      int deferralCount = 0)
  {
    ArgumentNullException.ThrowIfNull(ingressEvent);
    if (ingressTick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(ingressTick));
    }

    if (deferralCount < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(deferralCount));
    }

    Event = ingressEvent;
    IngressTick = ingressTick;
    DeferralCount = deferralCount;
  }

  public CommunicationIngressEvent Event { get; }

  public long IngressTick { get; }

  public int DeferralCount { get; }

  public CommunicationIngressCandidate WithDeferral()
  {
    return new CommunicationIngressCandidate(Event, IngressTick, DeferralCount + 1);
  }
}
