namespace Terraria.Network;

/// <summary>Stable internal reason a gateway result is not <see cref="GatewayFilterOutcome.Allowed"/>.</summary>
/// <remarks>
/// 这些码只进诊断与收据，不自动成为线路协议码；对端可见的拒绝原因必须另走版本化协议字段。
/// </remarks>
public enum GatewayRejectionReason : byte
{
  /// <summary>No reason: the result is allowed.</summary>
  None = 0,

  /// <summary>No route is registered for this message id.</summary>
  UnknownRoute = 1,

  /// <summary>The session is in a stage the route does not accept.</summary>
  StageNotAllowed = 2,

  /// <summary>The route requires a bound actor and the session has none.</summary>
  UnboundActor = 3,

  /// <summary>The route's per-window budget is already spent.</summary>
  RateLimited = 4,

  /// <summary>The session is closing or closed, so the source is no longer trusted.</summary>
  SourceClosed = 5,

  /// <summary>The retained message exhausted its deferral allowance.</summary>
  DeferralExpired = 6
}
