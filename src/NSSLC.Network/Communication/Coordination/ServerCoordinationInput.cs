namespace Terraria.Network;

/// <summary>One allowed message, the session it came from, and its timing.</summary>
/// <remarks>
/// 可信玩家来自 <see cref="Session"/> 的绑定，而不是消息里的自述槽位；
/// 阶段也取评估当刻的会话值。调用方不得把这两个字段替换成包内数据。
/// </remarks>
public sealed record ServerCoordinationInput
{
  public ServerCoordinationInput(
      InboundCommunicationPacket accepted,
      CommunicationSessionComponent session,
      long ingressSequence,
      IngressTickAssignment timing)
  {
    ArgumentNullException.ThrowIfNull(accepted);
    ArgumentNullException.ThrowIfNull(session);
    ArgumentNullException.ThrowIfNull(timing);
    if (ingressSequence <= 0)
    {
      throw new ArgumentOutOfRangeException(nameof(ingressSequence));
    }

    if (session.Epoch != accepted.Envelope.Epoch)
    {
      throw new ArgumentException(
          "The accepted message must belong to the session it is handed over with.", nameof(session));
    }

    Accepted = accepted;
    Session = session;
    IngressSequence = ingressSequence;
    Timing = timing;
  }

  public InboundCommunicationPacket Accepted { get; }

  public CommunicationSessionComponent Session { get; }

  public long IngressSequence { get; }

  public IngressTickAssignment Timing { get; }
}
