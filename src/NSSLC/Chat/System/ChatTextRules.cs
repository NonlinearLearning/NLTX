using System;
using System.Text;

namespace Terraria.Unshared.Chat;

/// <summary>Text rules for one chat line, extracted from the reference chat pipeline.</summary>
/// <remarks>
/// Version4 stores the typed line in <c>ChatMessage.Text</c> and sends it as one protocol string.
/// The server normalizes it first: chat renders on a single line, so line breaks and tabs collapse
/// into single spaces and other control characters are dropped. The length bound is a server policy
/// (the reference bounds the client editor, not the server), chosen to keep one line inside one
/// text-module packet.
/// </remarks>
public static class ChatTextRules
{
  /// <summary>Server policy: maximum characters of one chat line.</summary>
  public const int MaximumLength = 512;

  /// <summary>Server policy: maximum characters of one command name.</summary>
  /// <remarks>
  /// The reference command names are a handful of characters (<c>Say</c>, <c>Playing</c>, ...);
  /// the bound only has to be long enough for the catalog and short enough to keep the parse cheap.
  /// </remarks>
  public const int MaximumCommandNameLength = 32;

  /// <summary>Server policy: maximum share of control characters before a line is refused.</summary>
  /// <remarks>
  /// Control characters are dropped rather than refused, because a client can put a tab in a line
  /// without meaning anything by it. A line made mostly of them is not text, so it is refused
  /// instead of being normalized into something the player never wrote.
  /// </remarks>
  public const int MaximumControlCharacterCount = 32;

  /// <summary>The reference's command prefix (<c>/</c>).</summary>
  public const char CommandPrefix = '/';

  /// <summary>Normalizes a typed line; rejects empty and overlong input.</summary>
  public static bool TrySanitize(string? text, out string sanitized)
    => TryNormalize(text, out sanitized, out _);

  /// <summary>Normalizes a typed line and says why it was refused.</summary>
  /// <remarks>
  /// The caller answers the two failures differently — overlong text earns a private reply, an empty
  /// line is dropped — so the reason is part of the contract rather than a log message.
  /// </remarks>
  public static bool TryNormalize(string? text, out string sanitized, out ChatTextFailure failure)
  {
    sanitized = string.Empty;
    failure = ChatTextFailure.None;
    if (string.IsNullOrEmpty(text))
    {
      failure = ChatTextFailure.Empty;
      return false;
    }

    if (text.Length > MaximumLength)
    {
      failure = ChatTextFailure.TooLong;
      return false;
    }

    StringBuilder builder = new(text.Length);
    bool pendingSpace = false;
    int controlCharacters = 0;
    for (int index = 0; index < text.Length; index++)
    {
      char value = text[index];
      if (char.IsWhiteSpace(value))
      {
        pendingSpace = builder.Length > 0;
        continue;
      }

      if (char.IsControl(value))
      {
        controlCharacters++;
        if (controlCharacters > MaximumControlCharacterCount)
        {
          return false;
        }

        continue;
      }

      if (pendingSpace)
      {
        builder.Append(' ');
        pendingSpace = false;
      }

      builder.Append(value);
    }

    if (builder.Length == 0)
    {
      failure = ChatTextFailure.Empty;
      return false;
    }

    if (builder.Length > MaximumLength)
    {
      failure = ChatTextFailure.TooLong;
      return false;
    }

    sanitized = builder.ToString();
    return true;
  }

  /// <summary>Private reply the server sends when a line breaks the length policy.</summary>
  public static string FormatTooLong()
    => $"Message is too long (maximum {MaximumLength} characters).";

  /// <summary>Splits a sanitized line into a command name and its arguments.</summary>
  public static bool TryParseCommand(string text, out string name, out string arguments)
  {
    name = string.Empty;
    arguments = string.Empty;
    if (text.Length < 2 || text[0] != CommandPrefix)
    {
      return false;
    }

    int end = text.IndexOf(' ', 1);
    string rawName = end < 0 ? text[1..] : text[1..end];
    if (rawName.Length == 0 || rawName.Length > MaximumCommandNameLength)
    {
      return false;
    }

    name = rawName.ToLowerInvariant();
    arguments = end < 0 ? string.Empty : text[(end + 1)..].Trim();
    return true;
  }
}