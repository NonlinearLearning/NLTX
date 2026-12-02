using Terraria.Share.Relationships;
using Terraria.Unshared.Session;

namespace Terraria.Unshared.World;

/// <summary>One world operation the server coordination layer asks the World domain to perform.</summary>
/// <remarks>
/// 请求只表达"谁、在哪、做什么"，不含地块快照、掉落结果或权限结论：
/// 权限校验与拆放仍由 World 域在执行时按当前权威状态裁决。
/// <see cref="IngressSequence"/> 是同一 tick 内冲突操作的确定性裁决键。
/// </remarks>
public readonly record struct WorldInputRequest(
    EntityRuntimeHandle Player,
    WorldInteractionOperation Operation,
    WorldTileCoordinate Coordinate,
    ushort TileType,
    byte Style,
    long Tick,
    long IngressSequence,
    SessionEpoch Epoch)
{
  public bool IsBreak => Operation == WorldInteractionOperation.BreakTile;
}
