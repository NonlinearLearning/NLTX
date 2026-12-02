using System.Buffers.Binary;

namespace Terraria.Network;

/// <summary>The wire body of packet 17, decoded at the network boundary.</summary>
/// <remarks>
/// 布局取自参考客户端 <c>MessageBuffer.GetData</c> 对 packet 17 的读取顺序：
/// action、x、y、tileType 各为小端整数，最后是 style。网关只处理解码结果，
/// 因此这份翻译留在网络侧，协作层拿到的是已经验证过长度与值域的字段。
/// </remarks>
public readonly record struct TileManipulationMessage(
    byte Action,
    int X,
    int Y,
    int TileType,
    byte Style)
{
  /// <summary>Payload size the reference client reads for this message.</summary>
  public const int PayloadLength = 8;

  /// <summary>Reference action value for breaking a tile.</summary>
  public const byte BreakAction = 0;

  /// <summary>Reference action value for placing a tile.</summary>
  public const byte PlaceAction = 1;

  public bool IsBreak => Action == BreakAction;

  public static bool TryDecode(ReadOnlySpan<byte> payload, out TileManipulationMessage message)
  {
    message = default;
    if (payload.Length != PayloadLength)
    {
      return false;
    }

    byte action = payload[0];
    int x = BinaryPrimitives.ReadInt16LittleEndian(payload[1..]);
    int y = BinaryPrimitives.ReadInt16LittleEndian(payload[3..]);
    int tileType = BinaryPrimitives.ReadInt16LittleEndian(payload[5..]);
    byte style = payload[7];
    if (action is not (BreakAction or PlaceAction) || x < 0 || y < 0 || tileType < 0)
    {
      return false;
    }

    if (action == BreakAction && tileType != 0)
    {
      return false;
    }

    message = new TileManipulationMessage(action, x, y, tileType, style);
    return true;
  }
}
