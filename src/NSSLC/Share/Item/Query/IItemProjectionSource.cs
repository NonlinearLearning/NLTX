using System.Collections.Generic;

namespace Terraria.Share.Items;

/// <summary>
/// Narrow feed for the committed world-slot item changes that still need network publication.
/// </summary>
/// <remarks>
/// <para>
/// Consuming, not read-only: <see cref="DrainWorldMutations"/> takes the batch and clears it.
/// </para>
/// <para>
/// 只有真实世界槽上的记录会出现在这里：<see cref="ItemChangeKind.Spawn"/>、Update、
/// Ownership、Retire，按提交顺序。容器态（<see cref="ItemPresence.Dormant"/>）改址属于物品与
/// 它所在容器之间的私事，客户端从背包同步里看到结果；把它顺着世界物品广播发出去，会让一场
/// "只改背包"的操作在其它会话里凭空多出一条槽号 -1 的世界物品。
/// </para>
/// <para>
/// Item creation is deliberately absent — a foreign domain states its intent through
/// <see cref="WorldItemSpawnRequestComponent"/> and the World domain performs the spawn, so the
/// authoritative item store never leaves its owner.
/// </para>
/// </remarks>
public interface IItemProjectionSource
{
  /// <summary>
  /// Takes the changes committed on real world slots since the previous drain and clears the
  /// pending queue. Container-resident records are filtered out before the batch is returned.
  /// </summary>
  IReadOnlyList<ItemMutation> DrainWorldMutations();
}
