namespace Terraria.Network;

/// <summary>Which message ids the server coordination ingress maps to a domain request.</summary>
/// <remarks>
/// 协调层只认已登记的路由：网关把一条消息判为可放行，不等于协作层知道该把它交给谁。
/// 未登记的消息在这里被确定性拒绝（<see cref="ServerCoordinationOutcome.Rejected"/>），
/// 既不产生请求也不进入延期，避免一条"能过网关但没人认领"的消息反复占用预算。
/// </remarks>
public sealed class ServerCoordinationRouteCatalog
{
  private readonly HashSet<byte> _routes = [];

  public int Count => _routes.Count;

  public void Register(byte messageId)
  {
    if (!_routes.Add(messageId))
    {
      throw new InvalidOperationException(
          $"Message {messageId} already has a coordination route.");
    }
  }

  public bool IsRegistered(byte messageId)
  {
    return _routes.Contains(messageId);
  }
}
