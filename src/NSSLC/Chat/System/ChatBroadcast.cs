using Terraria.Share.Relationships;

namespace Terraria.Unshared.Chat;

/// <summary>One chat line the network layer must deliver, plus where it goes.</summary>
/// <remarks>
/// 消息内容只由 <see cref="Message"/> 持有：频道、作者、正文、作者字节和 tick 不再是广播的第二份
/// 字段。广播额外带的是投递信息——颜色与目标；<see cref="IsPrivate"/> 由目标派生。
/// 显示格式留在 <see cref="ChatMessage.DisplayText"/>，这里不再重复一遍。
/// </remarks>
public readonly record struct ChatBroadcast(
    ChatMessage Message,
    ChatColor Color,
    EntityRuntimeHandle? OnlyFor)
{
  /// <summary>True when this line goes to one session instead of everyone.</summary>
  public bool IsPrivate => OnlyFor is not null;
}
