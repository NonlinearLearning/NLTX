namespace Terraria.Network;

/// <summary>The three results a gateway route lookup can produce for one decoded message.</summary>
/// <remarks>
/// 结果分类先于服务器协作：网关只决定"这条消息能不能交给协作层"，不决定任何领域状态。
/// <see cref="Allowed"/> 不代表已经提交，<see cref="Closed"/> 才是来源生命周期结论。
/// </remarks>
public enum GatewayFilterOutcome : byte
{
  /// <summary>The message may be handed to the server coordination ingress.</summary>
  Allowed = 0,

  /// <summary>The message is consumed here and never reaches the coordination ingress.</summary>
  Dropped = 1,

  /// <summary>The source is no longer trustworthy; later input from this epoch is refused.</summary>
  Closed = 2
}
