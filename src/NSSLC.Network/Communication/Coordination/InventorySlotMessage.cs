using System.Buffers.Binary;

namespace Terraria.Network;

/// <summary>The wire body of packet 5, decoded at the network boundary.</summary>
/// <remarks>
/// 布局取自参考客户端 <c>MessageBuffer.GetData</c> 对 packet 5 的读取顺序：槽位、数量、前缀、
/// 物品类型，最后是客户端声明的标志位。服务器只采纳前四项；标志位不参与权威判定。
/// </remarks>
public readonly record struct InventorySlotMessage(
    short Slot,
    short Stack,
    byte Prefix,
    short ItemType)
{
  /// <summary>Payload size the reference client writes for one equipment slot.</summary>
  public const int PayloadLength = 9;

  public static bool TryDecode(ReadOnlySpan<byte> payload, out InventorySlotMessage message)
  {
    message = default;
    if (payload.Length != PayloadLength)
    {
      return false;
    }

    short slot = BinaryPrimitives.ReadInt16LittleEndian(payload[1..]);
    short stack = BinaryPrimitives.ReadInt16LittleEndian(payload[3..]);
    byte prefix = payload[5];
    short itemType = BinaryPrimitives.ReadInt16LittleEndian(payload[6..]);
    if (slot < 0 || stack < 0 || itemType < 0)
    {
      return false;
    }

    message = new InventorySlotMessage(slot, stack, prefix, itemType);
    return true;
  }
}
