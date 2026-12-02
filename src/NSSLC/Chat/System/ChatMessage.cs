namespace Terraria.Unshared.Chat;

/// <summary>One chat line: what was said, by whom, in which channel, on which tick.</summary>
/// <remarks>
/// 这条值既是历史条目，也是出站事实携带的消息本身。显示格式只在这里定义一次：
/// 说话频道带作者名，服务器文本按原样显示。
/// </remarks>
public readonly record struct ChatMessage(
    ChatChannel Channel,
    string AuthorName,
    string Text,
    byte AuthorId,
    long Tick)
{
  public bool IsValid => Text.Length > 0 && Tick >= 0;

  /// <summary>The text as the client will render it.</summary>
  /// <remarks>
  /// 作者字节是参考端的显示开关：真实玩家下标会让客户端自己给正文加名字前缀，
  /// <see cref="ChatNetTextFrame.ServerAuthorId"/> 表示"服务器文本，原样显示"。
  /// 服务器还没有玩家下标映射，因此说话频道由服务端自己拼名字，服务器回复不加前缀。
  /// </remarks>
  public string DisplayText
    => MentionsSpeaker && AuthorName.Length > 0 ? $"{AuthorName}: {Text}" : Text;

  private bool MentionsSpeaker
    => Channel is ChatChannel.Say or ChatChannel.Party or ChatChannel.Announce;
}
