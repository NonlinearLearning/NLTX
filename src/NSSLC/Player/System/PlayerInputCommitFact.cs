namespace Terraria.Unshared.Player;

/// <summary>What one player input request actually did when the Player domain applied it.</summary>
/// <remarks>
/// 事实记录提交后的权威值而不是原始请求：出站回显必须读这里，才能保证"客户端看到的槽值
/// 就是服务器真正写下的那一份"。拒绝也记事实，理由是内部原因码，不是自由文本。
/// <para>
/// <see cref="IngressSequence"/> 保留来源包的全局入站序号，用于把回执关联回具体那一条消息，
/// 也让后续物品距离判断能取"截至某序号时玩家提交的位置"。
/// <para>
/// <see cref="PreviousPosition"/> 是这次提交之前的坐标：若某个物品请求的序号早于本批任何一次
/// 位置提交，读取方应取最早那条位置事实的 PreviousPosition 作为"本批开始值"，
/// 而不是用提交后的位置去判距离。
/// </para>
/// </para>
/// </remarks>
public readonly record struct PlayerInputCommitFact(
    PlayerInputRequestKind Kind,
    Terraria.Share.Relationships.EntityRuntimeHandle Player,
    long IngressSequence,
    long AppliedTick,
    bool Succeeded,
    Terraria.Share.Inventory.InventoryTransferFailure Failure,
    int Slot,
    int ItemType,
    int Stack,
    byte Prefix,
    System.Numerics.Vector2 Position,
    System.Numerics.Vector2 PreviousPosition);