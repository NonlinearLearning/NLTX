namespace Terraria.Network;

/// <summary>The gateway's decision for one message, with the rule revision that produced it.</summary>
/// <remarks>
/// 收据只记录路由键、来源序号、原因码与规则集修订；认证内容与原始载荷不进入收据。
/// </remarks>
public sealed record GatewayFilterResult
{
  private GatewayFilterResult(
      GatewayFilterOutcome outcome,
      GatewayRejectionReason reason,
      long ruleRevision)
  {
    Outcome = outcome;
    Reason = reason;
    RuleRevision = ruleRevision;
  }

  public GatewayFilterOutcome Outcome { get; }

  public GatewayRejectionReason Reason { get; }

  public long RuleRevision { get; }

  public bool IsAllowed => Outcome == GatewayFilterOutcome.Allowed;

  public static GatewayFilterResult Allow(long ruleRevision)
  {
    return new GatewayFilterResult(GatewayFilterOutcome.Allowed, GatewayRejectionReason.None, ruleRevision);
  }

  public static GatewayFilterResult Drop(GatewayRejectionReason reason, long ruleRevision)
  {
    if (reason is GatewayRejectionReason.None)
    {
      throw new ArgumentOutOfRangeException(nameof(reason), "A drop must state why.");
    }

    return new GatewayFilterResult(GatewayFilterOutcome.Dropped, reason, ruleRevision);
  }

  public static GatewayFilterResult Close(GatewayRejectionReason reason, long ruleRevision)
  {
    if (reason is not GatewayRejectionReason.SourceClosed)
    {
      throw new ArgumentOutOfRangeException(nameof(reason), "Only a closed source closes a session.");
    }

    return new GatewayFilterResult(GatewayFilterOutcome.Closed, reason, ruleRevision);
  }
}
