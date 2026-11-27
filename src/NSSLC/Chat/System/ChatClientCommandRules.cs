namespace Terraria.Unshared.Chat;

/// <summary>Maps the text module's command name onto a chat intent, and rebuilds a server line.</summary>
/// <remarks>
/// The names are the reference's <c>ChatCommandAttribute</c> values, sent as
/// <c>ChatCommandId</c> strings: <c>Say</c>, <c>Party</c>, <c>Help</c>, <c>Playing</c>,
/// <c>Roll</c>. An unregistered name falls back to <see cref="ChatClientCommand.Say"/> because the
/// reference dispatches unknown ids to its default command
/// (<c>ChatCommandProcessor.ProcessIncomingMessage</c>); refusing would silently drop text the
/// client did send.
/// </remarks>
public static class ChatClientCommandRules
{
  /// <summary>Command name of <c>SayChatCommand</c>.</summary>
  public const string SayCommandName = "Say";

  /// <summary>Command name of <c>PartyChatCommand</c>.</summary>
  public const string PartyCommandName = "Party";

  /// <summary>Command name of <c>HelpCommand</c>.</summary>
  public const string HelpCommandName = "Help";

  /// <summary>Command name of <c>ListPlayersCommand</c>.</summary>
  public const string PlayingCommandName = "Playing";

  /// <summary>Command name of <c>RollCommand</c>.</summary>
  public const string RollCommandName = "Roll";

  /// <summary>Resolves a command name; unknown or empty names resolve to <c>Say</c>.</summary>
  public static bool TryResolve(string? commandName, out ChatClientCommand command)
  {
    command = ChatClientCommand.Say;
    if (string.IsNullOrEmpty(commandName))
    {
      return false;
    }

    if (Matches(commandName, PartyCommandName))
    {
      command = ChatClientCommand.Party;
      return true;
    }

    if (Matches(commandName, HelpCommandName))
    {
      command = ChatClientCommand.Help;
      return true;
    }

    if (Matches(commandName, PlayingCommandName))
    {
      command = ChatClientCommand.Playing;
      return true;
    }

    if (Matches(commandName, RollCommandName))
    {
      command = ChatClientCommand.Roll;
      return true;
    }

    return Matches(commandName, SayCommandName);
  }

  /// <summary>Rebuilds the server-side line one client command stands for.</summary>
  /// <remarks>
  /// The client strips the localized command prefix before sending
  /// (<c>ChatCommandProcessor.CreateOutgoingMessage</c>), so free-text commands keep the player's
  /// text as-is, while the text-free commands are re-expressed in the server's own <c>/name</c>
  /// grammar. That keeps exactly one command grammar — <see cref="ChatTextRules.TryParseCommand"/> —
  /// deciding whether a line is a command.
  /// </remarks>
  public static string ComposeLine(ChatClientCommand command, string text)
  {
    string? name = command switch
    {
      ChatClientCommand.Say => null,
      ChatClientCommand.Party => null,
      ChatClientCommand.Help => HelpCommandName,
      ChatClientCommand.Playing => PlayingCommandName,
      ChatClientCommand.Roll => RollCommandName,
      _ => null
    };

    if (name is null)
    {
      return text;
    }

    string lower = name.ToLowerInvariant();
    return text.Length == 0
        ? string.Concat(ChatTextRules.CommandPrefix, lower)
        : string.Concat(ChatTextRules.CommandPrefix, lower, " ", text);
  }

  private static bool Matches(string commandName, string expected)
  {
    return string.Equals(commandName, expected, System.StringComparison.OrdinalIgnoreCase);
  }
}
