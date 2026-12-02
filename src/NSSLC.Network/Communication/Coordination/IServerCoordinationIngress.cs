namespace Terraria.Network;

/// <summary>Turns one gateway-allowed message into requests owned by target domains.</summary>
/// <remarks>
/// 协作层是"数据如何更新"的唯一入口：它可以把一条消息拆成多个目标 owner 的请求，
/// 但每个请求只表达一个 owner 的语义，且不接受消息自述的权威身份。
/// </remarks>
public interface IServerCoordinationIngress
{
  ServerCoordinationResult Accept(ServerCoordinationInput input);
}
