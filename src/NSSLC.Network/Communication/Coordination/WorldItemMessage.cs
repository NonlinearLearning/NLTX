using System.Buffers.Binary;
using System.Numerics;

namespace Terraria.Network;

/// <summary>The wire body of packet 21, decoded at the network boundary.</summary>
/// <remarks>
/// 布局取自参考客户端 <c>MessageBuffer.GetData</c> 对 packet 21 的读取顺序：槽位、位置、速度、
/// 数量、前缀、状态标志、物品类型，随后是两个可选块。可选块按同一规则跳过，
/// 否则长度校验会把合法包判成尾随字节。
/// <para>
/// 归属位取状态标志的低两位；只有 1 或 2 表示"该槽预约给来源会话"。
/// 服务器不从包里的玩家身份取值，预约对象由调用方用会话纪元决定。
/// </para>
/// </remarks>
public readonly record struct WorldItemMessage(
    short Slot,
    Vector2 Position,
    Vector2 Velocity,
    short Stack,
    byte Prefix,
    short ItemType,
    byte Ownership)
{
  public const short WorldSlotBase = 400;

  public static bool TryDecode(ReadOnlySpan<byte> payload, out WorldItemMessage message)
  {
    message = default;
    if (payload.Length < 24 || payload.Length > 30)
    {
      return false;
    }

    int offset = 0;
    short slot = BinaryPrimitives.ReadInt16LittleEndian(payload[offset..]);
    offset += sizeof(short);
    Vector2 position = ReadVector(payload, ref offset);
    Vector2 velocity = ReadVector(payload, ref offset);
    short stack = BinaryPrimitives.ReadInt16LittleEndian(payload[offset..]);
    offset += sizeof(short);
    byte prefix = payload[offset++];
    byte stateFlags = payload[offset++];
    short itemType = BinaryPrimitives.ReadInt16LittleEndian(payload[offset..]);
    offset += sizeof(short);
    if ((stateFlags & 4) != 0)
    {
      offset++; // owner byte
      offset += sizeof(float); // grab delay
    }

    if ((stateFlags & 8) != 0)
    {
      offset++; // shimmered flag
    }

    if (offset != payload.Length ||
        slot < 0 ||
        stack < 0 ||
        itemType < 0 ||
        !IsFinite(position) ||
        !IsFinite(velocity))
    {
      return false;
    }

    message = new WorldItemMessage(
        slot,
        position,
        velocity,
        stack,
        prefix,
        itemType,
        (byte)(stateFlags & 3));
    return true;
  }

  /// <summary>The reservation an ownership-bearing world slot carries, or <c>null</c>.</summary>
  public Terraria.Unshared.Session.SessionEpoch? ReservedFor(
      Terraria.Unshared.Session.SessionEpoch source)
  {
    return Ownership is 1 or 2 ? source : null;
  }

  private static Vector2 ReadVector(ReadOnlySpan<byte> payload, ref int offset)
  {
    float x = BitConverter.Int32BitsToSingle(
        BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]));
    offset += sizeof(float);
    float y = BitConverter.Int32BitsToSingle(
        BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]));
    offset += sizeof(float);
    return new Vector2(x, y);
  }

  private static bool IsFinite(Vector2 value)
  {
    return float.IsFinite(value.X) && float.IsFinite(value.Y);
  }
}
