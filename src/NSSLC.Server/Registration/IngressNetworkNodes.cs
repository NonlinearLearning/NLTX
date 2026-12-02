using System.Collections.Generic;
using Terraria.Scheduling.Dag;

namespace Terraria.Server;

/// <summary>The network processing nodes the production tick declares, and where each one sits.</summary>
/// <remarks>
/// 四个节点对应通信时点：`IngressCutoff` 冻结本轮入站上界，`Receive` 逐包 `Evaluate → Accept`，
/// `Forward` 承接提交后投影，`Send` 承接出站提交。名称是图里的身份，不是 wire 概念。
/// <para>
/// 锚点只表达位置：`IngressCutoff` 在全部逻辑节点之前，`Forward` 与 `Send` 在全部逻辑节点之后，
/// 并由网络图自身的边决定 `Receive → Forward → Send` 的顺序。边界节点不携带实现。
/// </para>
/// </remarks>
public static class IngressNetworkNodes
{
  /// <summary>Freezes this tick's inbound cutoff before any logical node runs.</summary>
  public static readonly NetworkNodeId IngressCutoff = new("IngressCutoff");

  /// <summary>Runs `Evaluate → Accept` for this tick's ordered candidates.</summary>
  public static readonly NetworkNodeId Receive = new("Receive");

  /// <summary>Turns committed facts into authoritative forwarding plans.</summary>
  public static readonly NetworkNodeId Forward = new("Forward");

  /// <summary>Hands forwarding plans and control objects to the outbound queues.</summary>
  public static readonly NetworkNodeId Send = new("Send");

  /// <summary>The declared network graph the production bridge compiles with.</summary>
  public static NetworkDag CreateDag()
  {
    return NetworkDag.Create(
        [IngressCutoff, Receive, Forward, Send],
        [
            new DagEdge<NetworkNodeId>(IngressCutoff, Receive),
            new DagEdge<NetworkNodeId>(Receive, Forward),
            new DagEdge<NetworkNodeId>(Forward, Send),
        ]);
  }

  /// <summary>Where each declared network node sits relative to the logical update.</summary>
  public static IReadOnlyList<NetworkPlacement> CreatePlacements()
  {
    return
    [
        new NetworkPlacement(IngressCutoff, new NetworkAnchor.BeforeLogicalStart()),
        new NetworkPlacement(Receive, new NetworkAnchor.BeforeLogicalStart()),
        new NetworkPlacement(Forward, new NetworkAnchor.AfterLogicalEnd()),
        new NetworkPlacement(Send, new NetworkAnchor.AfterLogicalEnd()),
    ];
  }
}
