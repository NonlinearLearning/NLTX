using System.Collections.Generic;

namespace Terraria.Network;

/// <summary>The sealed route table the gateway filters against.</summary>
/// <remarks>
/// 封存后拒绝重复路由与运行时替换：网关的中心性来自"所有已解码对象都走同一张表"，
/// 一张可以随时改写的表会让两个 tick 用两套准入规则，计划哈希与验收记录都不再可比。
/// </remarks>
public sealed class CommunicationIngressRouteCatalog
{
  private readonly Dictionary<byte, GatewayRoute> _routes = [];
  private bool _sealed;

  public int Count => _routes.Count;

  public bool IsSealed => _sealed;

  /// <summary>Monotonic revision of the rule set; receipts quote it so a drop can be replayed.</summary>
  public long Revision { get; private set; } = 1;

  public void Register(GatewayRoute route)
  {
    ArgumentNullException.ThrowIfNull(route);
    if (_sealed)
    {
      throw new InvalidOperationException(
          "The gateway route catalog is sealed; a route cannot be added after sealing.");
    }

    if (!_routes.TryAdd(route.MessageId, route))
    {
      throw new InvalidOperationException(
          $"Message {route.MessageId} already has a gateway route; two routes must not compete.");
    }
  }

  public void Seal()
  {
    _sealed = true;
  }

  public bool TryGet(byte messageId, out GatewayRoute? route)
  {
    return _routes.TryGetValue(messageId, out route);
  }
}
