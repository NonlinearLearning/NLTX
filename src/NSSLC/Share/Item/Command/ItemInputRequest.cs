using Terraria.Share.Relationships;

namespace Terraria.Share.Items;

/// <summary>One world-item change the communication boundary asks the Item domain to perform.</summary>
/// <remarks>
/// 与 <see cref="ItemRequest"/> 的区别是它带可信玩家句柄与来源入站序号：距离校验要读"截至这条
/// 序号时玩家提交的位置"，而不是"当前这一刻的位置"。归属、槽位与规则仍由 Item 域执行时裁决。
/// </remarks>
public readonly record struct ItemInputRequest(
    ItemRequest Request,
    EntityRuntimeHandle Player,
    long IngressSequence,
    long TargetTick);
