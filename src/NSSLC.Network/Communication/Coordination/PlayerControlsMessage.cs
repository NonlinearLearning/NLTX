using System.Buffers.Binary;
using System.Numerics;

namespace Terraria.Network;

/// <summary>The wire body of packet 13, decoded at the network boundary.</summary>
/// <remarks>
/// 布局取自参考客户端 <c>MessageBuffer.GetData</c> 对 packet 13 的读取顺序：槽位、控制位、
/// 移动位、玩家特征位、动作位、选中槽，随后是位置；位移向量只在移动位的第 2 位置位时存在。
/// 后面的可选块（坐骑、钓竿、目标等）本轮不解释，但必须按同样规则跳过，
/// 否则长度校验会把合法包判成尾随字节。
/// </remarks>
public readonly record struct PlayerControlsMessage(
    int SelectedSlot,
    Vector2 Position,
    Vector2 Velocity,
    bool HasVelocity,
    bool JumpRequested)
{
  private const int MinimumLength = 14;
  private const int MaximumLength = 48;
  private const int SelectedSlotOffset = 5;
  private const int PositionOffset = 6;

  public static bool TryDecode(ReadOnlySpan<byte> payload, out PlayerControlsMessage message)
  {
    message = default;
    if (payload.Length < MinimumLength || payload.Length > MaximumLength)
    {
      return false;
    }

    int offset = 0;
    _ = payload[offset++]; // Player slot is scoped to the authenticated session.
    byte controlFlags = payload[offset++];
    byte movementFlags = payload[offset++];
    byte playerFeatureFlags = payload[offset++];
    byte actionFlags = payload[offset++];
    int selectedSlot = payload[SelectedSlotOffset];
    // 选中槽与位置之间没有额外字段：位置从第 6 字节开始，游标必须对齐到这里再读。
    offset = PositionOffset;
    if (payload.Length < PositionOffset + sizeof(float) * 2)
    {
      return false;
    }

    Vector2 position = ReadVector(payload, ref offset);
    if (!IsFiniteCoordinate(position))
    {
      return false;
    }

    Vector2 velocity = Vector2.Zero;
    bool hasVelocity = (movementFlags & (1 << 2)) != 0;
    if (hasVelocity)
    {
      if (payload.Length < offset + sizeof(float) * 2)
      {
        return false;
      }

      velocity = ReadVector(payload, ref offset);
      if (!IsFiniteCoordinate(velocity))
      {
        return false;
      }
    }

    if ((movementFlags & (1 << 7)) != 0)
    {
      offset += sizeof(ushort);
    }

    if ((playerFeatureFlags & (1 << 6)) != 0)
    {
      offset += sizeof(float) * 4;
    }

    if ((actionFlags & (1 << 5)) != 0)
    {
      offset += sizeof(float) * 2;
    }

    if (offset != payload.Length)
    {
      return false;
    }

    message = new PlayerControlsMessage(
        selectedSlot,
        position,
        velocity,
        hasVelocity,
        JumpRequested: (controlFlags & (1 << 4)) != 0);
    return true;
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

  private static bool IsFiniteCoordinate(Vector2 value)
  {
    return float.IsFinite(value.X) && float.IsFinite(value.Y) &&
        MathF.Abs(value.X) <= 1_000_000f && MathF.Abs(value.Y) <= 1_000_000f;
  }
}
