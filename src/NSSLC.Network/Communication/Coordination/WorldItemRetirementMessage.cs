using System.Buffers.Binary;

namespace Terraria.Network;

/// <summary>Decodes packet 151: remove one world slot the actor owns.</summary>
public static class WorldItemRetirementMessage
{
  /// <summary>Payload size the reference client writes for a despawn notice.</summary>
  public const int PayloadLength = 2;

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
