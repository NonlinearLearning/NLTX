using Terraria.Unshared.Session;

namespace Terraria.Unshared.World;

/// <summary>The outcome of one external world input, kept as a per-request fact.</summary>
/// <remarks>
/// 逐条保留而不是按坐标合并：同格两次操作各自有结果，第一条的输入就是第二条看到的地块。
/// 抛出/拒绝都要有稳定理由，否则"为什么没放上去"只能靠现场复现。
/// <para>
/// <see cref="DropItemType"/> 与 <see cref="DropStack"/> 是这次操作实际产出的掉落。
/// 它跟着**操作**走而不是跟着坐标合并结果走：一格"拆后放"恢复原值时合并表会把拆除抵消，
/// 但那次拆除确实掉过一份。
/// </para>
/// </remarks>
public readonly record struct WorldInputResult(
    long IngressSequence,
    SessionEpoch Epoch,
    long RequestedTick,
    long AppliedTick,
    WorldInteractionOperation Operation,
    WorldTileCoordinate Coordinate,
    WorldInteractionResultStatus Status,
    string? Failure,
    int DropItemType = 0,
    int DropStack = 0)
{
  public bool IsApplied => Status == WorldInteractionResultStatus.Succeeded;
}