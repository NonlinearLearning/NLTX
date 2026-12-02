using System.Collections.Generic;

namespace Terraria.Network;

/// <summary>The result of one <see cref="IServerCoordinationIngress.Accept"/> call.</summary>
/// <remarks>
/// <see cref="Outbound"/> 只携带"提交后才有意义"的出站意图：B1 里它恒为空，
/// 因为包 5 的权威回显要等库存真正提交之后（B2）。
/// </remarks>
public sealed record ServerCoordinationResult
{
  private ServerCoordinationResult(
      ServerCoordinationOutcome outcome,
      int handedOverRequestCount,
      IReadOnlyList<OutboundPacketIntent> outbound)
  {
    if (handedOverRequestCount < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(handedOverRequestCount));
    }

    Outcome = outcome;
    HandedOverRequestCount = handedOverRequestCount;
    Outbound = outbound;
  }

  public ServerCoordinationOutcome Outcome { get; }

  /// <summary>How many domain requests this call actually queued.</summary>
  public int HandedOverRequestCount { get; }

  /// <summary>Outbound intents produced by this handover; empty when nothing was accepted.</summary>
  public IReadOnlyList<OutboundPacketIntent> Outbound { get; }

  public static ServerCoordinationResult Accepted(
      int handedOverRequestCount,
      IReadOnlyList<OutboundPacketIntent>? outbound = null)
  {
    return new ServerCoordinationResult(
        ServerCoordinationOutcome.Accepted,
        handedOverRequestCount,
        outbound ?? []);
  }

  public static ServerCoordinationResult Deferred()
  {
    return new ServerCoordinationResult(ServerCoordinationOutcome.Deferred, 0, []);
  }

  public static ServerCoordinationResult Rejected()
  {
    return new ServerCoordinationResult(ServerCoordinationOutcome.Rejected, 0, []);
  }

  public static ServerCoordinationResult Unknown()
  {
    return new ServerCoordinationResult(ServerCoordinationOutcome.OutcomeUnknown, 0, []);
  }
}
