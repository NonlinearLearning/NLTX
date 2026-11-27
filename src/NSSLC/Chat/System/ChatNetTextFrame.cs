using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Unicode;

namespace Terraria.Unshared.Chat;

/// <summary>Framing of the chat line inside the reference's text net module.</summary>
/// <remarks>
/// Chat is not its own message id: Version4 sends it as <c>MessageID.NetModules</c> (82) carrying
/// <c>NetTextModule</c>, whose id is 1 because <c>NetworkInitializer</c> registers
/// <c>NetLiquidModule</c> (0) before <c>NetTextModule</c> (1).
/// <para>
/// The server-to-client frame is fully grounded in <c>NetTextModule.SerializeServerMessage</c>:
/// module id, author byte, a <c>NetworkText</c> in literal mode (a 7-bit-length-prefixed UTF-8
/// string) and the color as three bytes (<c>WriteRGB</c>).
/// </para>
/// <para>
/// The client-to-server frame is <c>NetTextModule.SerializeClientMessage</c>, which calls
/// <c>ChatMessage.Serialize</c>: <c>ChatCommandId</c> (one 7-bit-length-prefixed UTF-8 string
/// holding the <c>ChatCommandAttribute</c> name) followed by <c>ChatMessage.Text</c> (a second
/// string of the same shape). The command name is the client's own command identity — <c>Say</c>,
/// <c>Help</c>, <c>Playing</c>, <c>Roll</c>, <c>Party</c> — and the typed text is what the player
/// wrote after the localized command prefix, so a bare <c>/help</c> arrives with empty text.
/// </para>
/// </remarks>
public static class ChatNetTextFrame
{
  /// <summary><c>MessageID.NetModules</c>.</summary>
  public const byte NetModulesMessageId = 82;

  /// <summary><c>NetManager</c> id of <c>NetTextModule</c>.</summary>
  public const ushort TextModuleId = 1;

  /// <summary>Author byte used when the speaker is not one particular player.</summary>
  public const byte ServerAuthorId = byte.MaxValue;

  /// <summary>
  /// Protocol bound on one inbound string, in bytes. The reference client bounds the chat editor
  /// far below the 65535-byte frame limit; this keeps one frame from forcing a large allocation
  /// before any rule has run.
  /// </summary>
  public const int MaximumInboundStringBytes = 4096;

  private const byte LiteralMode = 0;

  /// <summary>Encodes one server-to-client chat line, as the reference does.</summary>
  public static byte[] EncodeServerMessage(byte authorId, string text, ChatColor color)
  {
    ArgumentNullException.ThrowIfNull(text);
    using MemoryStream stream = new(text.Length + 8);
    using (BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true))
    {
      writer.Write(TextModuleId);
      writer.Write(authorId);
      writer.Write(LiteralMode);
      writer.Write(text);
      writer.Write(color.R);
      writer.Write(color.G);
      writer.Write(color.B);
    }

    return stream.ToArray();
  }

  /// <summary>Decodes a client chat frame into its command name and typed text.</summary>
  /// <remarks>
  /// The rejection is a closed code rather than a bare <c>false</c>: the adapter has to tell a
  /// corrupt frame from a frame for another module, and the host needs a stable key for its
  /// diagnostic event. The code is internal diagnosis and never goes on the wire.
  /// </remarks>
  public static bool TryDecodeClientMessage(
      ReadOnlySpan<byte> payload,
      out string commandName,
      out string text,
      out ChatFrameRejection rejection)
  {
    commandName = string.Empty;
    text = string.Empty;
    rejection = ChatFrameRejection.Truncated;
    if (payload.Length < sizeof(ushort))
    {
      return false;
    }

    if (BinaryPrimitives.ReadUInt16LittleEndian(payload) != TextModuleId)
    {
      rejection = ChatFrameRejection.UnsupportedModule;
      return false;
    }

    int offset = sizeof(ushort);
    if (!TryReadString(payload, ref offset, out commandName, out rejection))
    {
      return false;
    }

    if (commandName.Length > ChatTextRules.MaximumCommandNameLength)
    {
      rejection = ChatFrameRejection.CommandNameTooLong;
      commandName = string.Empty;
      return false;
    }

    if (!TryReadString(payload, ref offset, out text, out rejection))
    {
      return false;
    }

    if (offset != payload.Length)
    {
      rejection = ChatFrameRejection.TrailingBytes;
      return false;
    }

    rejection = ChatFrameRejection.None;
    return true;
  }

  /// <summary>Decodes a client chat frame, or reports why it could not be decoded.</summary>
  public static bool TryDecodeClientMessage(
      ReadOnlySpan<byte> payload,
      out string commandName,
      out string text) =>
      TryDecodeClientMessage(payload, out commandName, out text, out _);

  private static bool TryReadString(
      ReadOnlySpan<byte> payload,
      ref int offset,
      out string text,
      out ChatFrameRejection rejection)
  {
    text = string.Empty;
    rejection = ChatFrameRejection.Truncated;
    int byteCount = 0;
    int shift = 0;
    while (true)
    {
      if (offset >= payload.Length || shift > 28)
      {
        rejection = ChatFrameRejection.InvalidLengthPrefix;
        return false;
      }

      byte value = payload[offset++];
      byteCount |= (value & 0x7F) << shift;
      if ((value & 0x80) == 0)
      {
        break;
      }

      shift += 7;
    }

    if (byteCount < 0 || byteCount > MaximumInboundStringBytes)
    {
      rejection = ChatFrameRejection.TextTooLong;
      return false;
    }

    if (byteCount > payload.Length - offset)
    {
      rejection = ChatFrameRejection.Truncated;
      return false;
    }

    ReadOnlySpan<byte> bytes = payload.Slice(offset, byteCount);
    offset += byteCount;
    if (!Utf8.IsValid(bytes))
    {
      rejection = ChatFrameRejection.InvalidUtf8;
      return false;
    }

    text = Encoding.UTF8.GetString(bytes);
    return true;
  }
}
