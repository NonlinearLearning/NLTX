namespace Terraria.Unshared.World;

/// <summary>One drop an authoritative world operation actually produced.</summary>
/// <remarks>
/// 掉落跟着操作走，不跟着按坐标合并的待投影表走：一格"拆后放"恢复原值时合并表会把那次拆除
/// 抵消，而掉落已经真实发生过。每次有效掉落只进入一次后置物品提交路径。
/// </remarks>
public readonly record struct WorldDropFact(
    WorldTileCoordinate Coordinate,
    int ItemType,
    int Stack);
