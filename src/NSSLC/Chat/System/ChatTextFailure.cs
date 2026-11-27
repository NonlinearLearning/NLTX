namespace Terraria.Unshared.Chat;

/// <summary>Why a typed line was refused by the server's text rules.</summary>
/// <remarks>
/// Internal diagnostic codes. The distinction matters because the server answers the two cases
/// differently: overlong text earns a private reply, an empty line is dropped without one.
/// </remarks>
public enum ChatTextFailure : byte
{
  /// <summary>The line passed the text rules.</summary>
  None = 0,

  /// <summary>The line was empty after normalization.</summary>
  Empty = 1,

  /// <summary>The normalized line exceeded <see cref="ChatTextRules.MaximumLength"/>.</summary>
  TooLong = 2,
}
