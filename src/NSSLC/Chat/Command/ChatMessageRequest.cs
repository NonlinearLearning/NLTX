using Terraria.Share.Relationships;

namespace Terraria.Unshared.Chat;

/// <summary>One cross-domain intention to speak: text typed by an entity that can chat.</summary>
/// <remarks>
/// The Communication layer decodes the text module frame and raises this request. The Chat domain
/// owns the text rules, the command catalog and the broadcast facts; the sender is identified by
/// its runtime handle so the Chat domain never reads session state.
/// <para>
/// <see cref="Command"/> is the client's command id, not a parsed <c>/name</c> line: the reference
/// client strips the prefix itself, and commands such as <c>Help</c> legitimately carry no text.
/// </para>
/// </remarks>
public readonly record struct ChatMessageRequest(
    EntityRuntimeHandle Sender,
    ChatClientCommand Command,
    string Text);
