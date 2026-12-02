namespace Terraria.Network;

/// <summary>Everything the gateway may read before deciding on one decoded message.</summary>
/// <remarks>
/// 输入是不可变快照：解码对象由网络模块拥有，阶段与绑定由调用方在评估当刻读取。
/// 网关不得反查 ECS、socket 或 codec，也不得把这里的字段当成权威玩家身份。
/// </remarks>
public sealed record GatewayFilterInput
{
  public GatewayFilterInput(
      InboundCommunicationPacket message,
      long ingressSequence,
      CommunicationSessionStage stage,
      bool hasBoundPlayer,
      long tick)
  {
    ArgumentNullException.ThrowIfNull(message);
    if (ingressSequence <= 0)
    {
      throw new ArgumentOutOfRangeException(nameof(ingressSequence));
    }

    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    Message = message;
    IngressSequence = ingressSequence;
    Stage = stage;
    HasBoundPlayer = hasBoundPlayer;
    Tick = tick;
  }

  public InboundCommunicationPacket Message { get; }

  public long IngressSequence { get; }

  public CommunicationSessionStage Stage { get; }

  public bool HasBoundPlayer { get; }

  public long Tick { get; }
}
