namespace Terraria.Unshared.Chat;

/// <summary>What the client asked the chat to do, as carried by the text module frame.</summary>
/// <remarks>
/// The reference client resolves the command prefix locally
/// (<c>ChatCommandProcessor.CreateOutgoingMessage</c>) and sends the command name instead of the
/// typed <c>/name</c> text, so a frame expresses an intent that may carry no text at all.
/// </remarks>
public enum ChatClientCommand : byte
{
  /// <summary>Chat to the world, or the reference's default command for unknown names.</summary>
  Say = 0,

  /// <summary>Team chat; the team model does not exist yet, so the server refuses it explicitly.</summary>
  Party = 1,

  /// <summary>The reference's <c>HelpCommand</c>.</summary>
  Help = 2,

  /// <summary>The reference's <c>ListPlayersCommand</c>.</summary>
  Playing = 3,

  /// <summary>The reference's <c>RollCommand</c>.</summary>
  Roll = 4,
}
