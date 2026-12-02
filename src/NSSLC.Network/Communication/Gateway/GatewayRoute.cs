using System.Collections.Generic;

namespace Terraria.Network;

/// <summary>One sealed gateway route: which messages are admitted, in what stage, with what budget.</summary>
/// <remarks>
/// 路由登记的是"已解码的消息如何进入协作层"的准入事实，不是 wire 布局目录。
/// 未登记的消息默认丢弃，只有显式关闭规则才关闭来源。
/// </remarks>
public sealed record GatewayRoute
{
  public GatewayRoute(
      byte messageId,
      IReadOnlyCollection<CommunicationSessionStage> allowedStages,
      bool requiresBoundPlayer = false,
      int maximumPerWindow = 0)
  {
    ArgumentNullException.ThrowIfNull(allowedStages);
    if (allowedStages.Count == 0)
    {
      throw new ArgumentException("A gateway route must allow at least one stage.", nameof(allowedStages));
    }

    if (maximumPerWindow < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(maximumPerWindow));
    }

    MessageId = messageId;
    AllowedStages = Array.AsReadOnly([.. allowedStages]);
    RequiresBoundPlayer = requiresBoundPlayer;
    MaximumPerWindow = maximumPerWindow;
  }

  public byte MessageId { get; }

  public IReadOnlyList<CommunicationSessionStage> AllowedStages { get; }

  public bool RequiresBoundPlayer { get; }

  /// <summary>Zero means the route declares no per-window limit.</summary>
  public int MaximumPerWindow { get; }

  public bool AllowsStage(CommunicationSessionStage stage)
  {
    for (int index = 0; index < AllowedStages.Count; index++)
    {
      if (AllowedStages[index] == stage)
      {
        return true;
      }
    }

    return false;
  }
}
