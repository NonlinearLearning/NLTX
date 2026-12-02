namespace Terraria.Network;

/// <summary>Generic admission for already-decoded inbound messages.</summary>
/// <remarks>
/// 网关不接收 socket、帧租约或 codec 内部对象，也不写 ECS。它只回答"这条已解码消息是否
/// 可以交给服务器协作层"，并把结论与规则修订一起返回。
/// </remarks>
public interface ICommunicationIngressGateway
{
  GatewayFilterResult Evaluate(GatewayFilterInput input);
}
