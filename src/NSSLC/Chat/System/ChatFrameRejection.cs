namespace Terraria.Unshared.Chat;

/// <summary>Why a client text module frame was refused at the protocol boundary.</summary>
/// <remarks>
/// Internal diagnostic codes: they are never written into a frame and carry no cross-version
/// stability promise. The values are append-only so a log reader can rely on them within a build.
/// </remarks>
public enum ChatFrameRejection : byte
{
  /// <summary>The frame was accepted.</summary>
  None = 0,

  /// <summary>The payload ended before a declared field or length prefix was complete.</summary>
  Truncated = 1,

  /// <summary>Packet 82 carried a net module id other than the text module.</summary>
  UnsupportedModule = 2,

  /// <summary>A string length prefix was malformed (too long or out of range).</summary>
  InvalidLengthPrefix = 3,

  /// <summary>The command name exceeded the protocol bound.</summary>
  CommandNameTooLong = 4,

  /// <summary>The typed text exceeded the protocol bound.</summary>
  TextTooLong = 5,

  /// <summary>A string was not valid UTF-8.</summary>
  InvalidUtf8 = 6,

  /// <summary>Bytes remained after the last declared field.</summary>
  TrailingBytes = 7,
}
