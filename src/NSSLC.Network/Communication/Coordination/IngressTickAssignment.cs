namespace Terraria.Network;

/// <summary>Which tick a message entered the candidate range and which tick it is being handed over for.</summary>
/// <remarks>
/// 两个 tick 分开记：<see cref="IngressTick"/> 是首次进入候选的 tick（来源可追溯），
/// <see cref="TargetTick"/> 是本次交接的 tick（延期后重新构造请求时用它）。
/// </remarks>
public sealed record IngressTickAssignment
{
  public IngressTickAssignment(long ingressTick, long targetTick, int deferralCount)
  {
    if (ingressTick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(ingressTick));
    }

    if (targetTick < ingressTick)
    {
      throw new ArgumentOutOfRangeException(
          nameof(targetTick), "A handover cannot target a tick before the message entered.");
    }

    if (deferralCount < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(deferralCount));
    }

    IngressTick = ingressTick;
    TargetTick = targetTick;
    DeferralCount = deferralCount;
  }

  public long IngressTick { get; }

  public long TargetTick { get; }

  public int DeferralCount { get; }
}
