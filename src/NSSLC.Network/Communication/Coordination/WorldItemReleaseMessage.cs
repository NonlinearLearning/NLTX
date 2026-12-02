using System.Buffers.Binary;

namespace Terraria.Network;

/// <summary>Decodes packet 39: drop the actor's claim on one world slot.</summary>
public static class WorldItemReleaseMessage
{
  /// <summary>Payload size the reference client writes for an ownership release.</summary>
  public const int PayloadLength = 3;

  public static bool TryDecode(ReadOnlySpan<byte> payload, out short slot)
  {
    slot = 0;
    if (payload.Length != PayloadLength)
    {
      return false;
    }

    slot = BinaryPrimitives.ReadInt16LittleEndian(payload);
    return slot >= 0;
  }
}
