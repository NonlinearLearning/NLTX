using System.Collections.Generic;

namespace Terraria.Network;

/// <summary>The production gateway: sealed routes, stage/binding admission and per-window quota.</summary>
/// <remarks>
/// 时间片就是 tick：配额窗口在每个新 tick 开始时归零，因此同一 tick 内的准入结论与执行序无关，
/// 而跨 tick 不会累积成"越跑越松"的配额。
/// <para>
/// 网关自身不延期：B1 只把一条已放行消息原样交给协作层，队列容量不足由协作层返回
/// <see cref="ServerCoordinationResult.Deferred"/>，网关不保留副本。
/// </para>
/// </remarks>
public sealed class CommunicationIngressGateway : ICommunicationIngressGateway
{
  private readonly CommunicationIngressRouteCatalog _catalog;
  private readonly Dictionary<(ulong Epoch, byte MessageId), int> _windowCounts = [];
  private long _windowTick = -1;

  public CommunicationIngressGateway(CommunicationIngressRouteCatalog catalog)
  {
    _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
  }

  public long AllowedCount { get; private set; }

  public long DroppedCount { get; private set; }

  public long ClosedCount { get; private set; }

  public GatewayFilterResult Evaluate(GatewayFilterInput input)
  {
    ArgumentNullException.ThrowIfNull(input);
    long revision = _catalog.Revision;
    if (input.Stage is CommunicationSessionStage.Closing or CommunicationSessionStage.Closed)
    {
      ClosedCount++;
      return GatewayFilterResult.Close(GatewayRejectionReason.SourceClosed, revision);
    }

    if (!_catalog.TryGet(input.Message.Envelope.MessageId, out GatewayRoute? route) || route is null)
    {
      DroppedCount++;
      return GatewayFilterResult.Drop(GatewayRejectionReason.UnknownRoute, revision);
    }

    if (!route.AllowsStage(input.Stage))
    {
      DroppedCount++;
      return GatewayFilterResult.Drop(GatewayRejectionReason.StageNotAllowed, revision);
    }

    if (route.RequiresBoundPlayer && !input.HasBoundPlayer)
    {
      DroppedCount++;
      return GatewayFilterResult.Drop(GatewayRejectionReason.UnboundActor, revision);
    }

    if (route.MaximumPerWindow > 0 && !TryTakeWindowSlot(input, route))
    {
      DroppedCount++;
      return GatewayFilterResult.Drop(GatewayRejectionReason.RateLimited, revision);
    }

    AllowedCount++;
    return GatewayFilterResult.Allow(revision);
  }

  private bool TryTakeWindowSlot(GatewayFilterInput input, GatewayRoute route)
  {
    if (input.Tick != _windowTick)
    {
      _windowCounts.Clear();
      _windowTick = input.Tick;
    }

    (ulong Epoch, byte MessageId) key =
        (input.Message.Envelope.Epoch.Value, route.MessageId);
    _windowCounts.TryGetValue(key, out int used);
    if (used >= route.MaximumPerWindow)
    {
      return false;
    }

    _windowCounts[key] = used + 1;
    return true;
  }
}
