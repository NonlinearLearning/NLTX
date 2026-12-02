namespace Terraria.Unshared.World;

/// <summary>
/// One committed tile change that still needs to be projected to connected clients.
/// </summary>
/// <remarks>
/// <para>
/// 地块变更只回答"这一格从什么变成什么"：首次已知的 <see cref="Previous"/>、
/// 最新的 <see cref="Current"/>，以及坐标。同一坐标上的后续变更折进同一条，抵消规则见
/// <see cref="WorldMutationRules"/>。
/// </para>
/// <para>
/// 掉落曾经也挂在这里，但它是**操作**的产物而不是地块的字段：一格"拆后放"恢复原值时，
/// 合并表会把那次拆除整条抵消，掉落却真实发生过。现在拆块把掉落随操作结果返回，由
/// <see cref="WorldDropFact"/> 逐操作记账。
/// </para>
/// <para>
/// 刻意不与 <c>Terraria.Share.Physics.LiquidTileChange</c> 合并：后者是液面步进传给调用方的
/// 内部日志记录，只有坐标与前后状态三个字段，含义是"这一步改写了哪些格子"，与
/// "要投影给客户端的变更"不是同一概念。
/// </para>
/// </remarks>
public readonly record struct WorldMutation(
    WorldTileCoordinate Coordinate,
    WorldTileState Previous,
    WorldTileState Current);
