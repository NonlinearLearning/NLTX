using System.Buffers.Binary;
using System.Numerics;
using Arch.Core;
using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;
using Terraria.Unshared.Session;
using Terraria.Share.Items;
using Terraria.Unshared.World;


namespace Terraria.Network;

/// <summary>
/// Projects committed world mutations into the small server-to-client packets understood by the
/// current Version4 client. The world owner remains responsible for state and drop rules; this
/// system only serializes those committed facts and targets live sessions.
/// </summary>
public sealed class WorldNetworkProjectionSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private const byte AreaTileChangeMessageId = 20;
  private const byte SyncItemMessageId = 21;
  private const byte ItemOwnerMessageId = 22;
  private const byte SyncItemDespawnMessageId = 151;

  /// <summary>
  /// Upper bound on committed tile mutations taken per tick. This projection runs inside the tick,
  /// so an unbounded drain from a wide liquid pass would lengthen the tick and delay the next
  /// authoritative NPC snapshot. Mutations above the bound stay queued in the world owner and are
  /// merged with later changes to the same tile, so no update is lost.
  /// </summary>
  public const int DefaultMaximumTileMutationsPerTick = 128;

  private readonly IWorldProjectionSource _world;
  private readonly IItemProjectionSource _items;
  private readonly int _maximumTileMutationsPerTick;
  private ItemRequestQueueComponent? _itemRequests;
  private readonly IReadOnlyList<bool> _frameImportant;
  private readonly QueryDescription _sessionQuery = new QueryDescription().WithAll<
      CommunicationSessionComponent,
      CommunicationOutboundMessageBufferComponent>();
  public WorldNetworkProjectionSystem(
      ArchWorld ecsWorld,
      IWorldProjectionSource world,
      IItemProjectionSource items,
      IReadOnlyList<bool> frameImportant,
      int maximumTileMutationsPerTick = DefaultMaximumTileMutationsPerTick)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _items = items ?? throw new ArgumentNullException(nameof(items));
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumTileMutationsPerTick);
    _maximumTileMutationsPerTick = maximumTileMutationsPerTick;
    _frameImportant = frameImportant is null
        ? throw new ArgumentNullException(nameof(frameImportant))
        : Array.AsReadOnly(frameImportant.ToArray());
  }

  /// <summary>
  /// World-scoped item request queue, resolved on first use so construction order never decides
  /// which instance a system observes.
  /// </summary>
  private ItemRequestQueueComponent ItemRequests =>
      _itemRequests ??= ItemRequestQueue.Require(World);

  public override void Update(in EcsServerTickContext context)
  {
    // Drain committed mutations on every tick, even when no client is currently active.
    // A future client receives a full world snapshot, so retaining historical deltas while
    // sessions are connecting or synchronizing only creates an unbounded queue.
    IReadOnlyList<WorldMutation> drained =
        _world.DrainPendingMutations(_maximumTileMutationsPerTick);
    // 端口只交出真实世界槽上的变更：容器态改址在 ItemStore 里就被筛掉，
    // 因此下面的包型开关不会遇到没有槽号的记录。
    IReadOnlyList<ItemMutation> itemMutations = _items.DrainWorldMutations();

    List<SessionEpoch> activeSessions = [];
    World.Query(
        in _sessionQuery,
        (ref CommunicationSessionComponent session,
            ref CommunicationOutboundMessageBufferComponent _) =>
        {
          if (session.Stage == CommunicationSessionStage.Active)
          {
            activeSessions.Add(session.Epoch);
          }
        });

    if (activeSessions.Count == 0)
    {
      return;
    }

    Dictionary<WorldTileCoordinate, WorldMutation> latest = [];
    foreach (WorldMutation mutation in drained)
    {
      if (latest.TryGetValue(mutation.Coordinate, out WorldMutation existing))
      {
        // 同格只保留首次 Previous 与最终 Current：出站包 20 读的就是这两个值。
        latest[mutation.Coordinate] = existing with { Current = mutation.Current };
      }
      else
      {
        latest.Add(mutation.Coordinate, mutation);
      }
    }

    // 掉落来自逐操作的 WorldDropFact，不来自按坐标合并的待投影表：同格"拆后放"
    // 恢复原值时合并表会把那次拆除抵消，掉落却真实发生过。每次有效掉落只派发一次，
    // 合并只用于出站的地块快照。
    IReadOnlyList<WorldDropFact> drops = WorldDropFactQueue.Require(World).Drain();
    for (int index = 0; index < drops.Count; index++)
    {
      WorldDropFact drop = drops[index];
      // 只表达意图：掉落物由 World 域在下一 tick 的 Commit 阶段生成；Projection
      // 不直接触碰权威 ItemStore。
      ItemRequests.Enqueue(new ItemRequest(
          ItemRequestKind.Create,
          Slot: -1,
          Actor: activeSessions[0],
          ItemType: drop.ItemType,
          Stack: drop.Stack,
          Prefix: 0,
          Position: new System.Numerics.Vector2(
              drop.Coordinate.X * _world.TileSize + 8f,
              drop.Coordinate.Y * _world.TileSize + 8f),
          Velocity: new System.Numerics.Vector2(0f, -1.5f),
          ReservedFor: activeSessions[0]));
    }

    if (latest.Count == 0 && itemMutations.Count == 0)
    {
      return;
    }

    CommitVersion version = new(Math.Max(1, _world.CommitRevision));
    World.Query(
        in _sessionQuery,
        (ref CommunicationSessionComponent session,
            ref CommunicationOutboundMessageBufferComponent outbound) =>
        {
          if (session.Stage != CommunicationSessionStage.Active)
          {
            return;
          }

          foreach (WorldMutation mutation in latest.Values)
          {
            outbound.Enqueue(new OutboundPacketIntent(
                [session.Epoch],
                null,
                AreaTileChangeMessageId,
                CreateTileChangePayload(mutation.Coordinate, mutation.Current),
                version));

          }

          foreach (ItemMutation mutation in itemMutations)
          {
            // 四种世界槽变更各有自己的包型。默认分支曾经把包括 Transfer 在内的其余种类
            // 一律当成包 21，于是容器改址被编码成一条槽号 -1 的世界物品。
            byte messageId = mutation.Kind switch
            {
              ItemChangeKind.Spawn => SyncItemMessageId,
              ItemChangeKind.Update => SyncItemMessageId,
              ItemChangeKind.Ownership => ItemOwnerMessageId,
              ItemChangeKind.Retire => SyncItemDespawnMessageId,
              _ => throw new InvalidOperationException(
                  $"Item change kind '{mutation.Kind}' has no world-slot packet.")
            };
            outbound.Enqueue(new OutboundPacketIntent(
                [session.Epoch],
                null,
                messageId,
                CreateItemPayload(mutation),
                version));
          }
        });
  }

  private byte[] CreateTileChangePayload(WorldTileCoordinate coordinate, WorldTileState tile)
  {
    using var stream = new MemoryStream(capacity: 32);
    WriteInt16(stream, checked((short)coordinate.X));
    WriteInt16(stream, checked((short)coordinate.Y));
    stream.WriteByte(1);
    stream.WriteByte(1);
    stream.WriteByte(0);
    WriteTile(stream, tile);
    return stream.ToArray();
  }

  private void WriteTile(Stream stream, WorldTileState tile)
  {
    bool hasLiquid = tile.HasLiquid;
    bool hasTileColor = tile.Active && tile.TileColor > 0;
    bool hasWallColor = tile.Wall > 0 && tile.WallColor > 0;
    byte flags1 = 0;
    if (tile.Active) flags1 |= 1;
    if (tile.Wall > 0) flags1 |= 1 << 2;
    if (hasLiquid) flags1 |= 1 << 3;
    if ((tile.Wires & 1) != 0) flags1 |= 1 << 4;
    if (tile.HalfBlock) flags1 |= 1 << 5;
    if (tile.Actuator) flags1 |= 1 << 6;
    if (tile.Inactive) flags1 |= 1 << 7;

    byte flags2 = (byte)((tile.Slope & 7) << 4);
    if ((tile.Wires & 2) != 0) flags2 |= 1;
    if ((tile.Wires & 4) != 0) flags2 |= 1 << 1;
    if (hasTileColor) flags2 |= 1 << 2;
    if (hasWallColor) flags2 |= 1 << 3;
    if ((tile.Wires & 8) != 0) flags2 |= 1 << 7;

    byte flags3 = 0;
    if ((tile.TileHeader3 & 0x80) != 0) flags3 |= 1;
    if ((tile.WallHeader & 0x80) != 0) flags3 |= 1 << 1;
    if ((tile.TileHeader3 & 0x20) != 0) flags3 |= 1 << 2;
    if ((tile.TileHeader3 & 0x40) != 0) flags3 |= 1 << 3;
    stream.WriteByte(flags1);
    stream.WriteByte(flags2);
    stream.WriteByte(flags3);
    if (hasTileColor) stream.WriteByte(tile.TileColor);
    if (hasWallColor) stream.WriteByte(tile.WallColor);
    if (tile.Active)
    {
      WriteUInt16(stream, tile.Type);
      if (tile.Type < _frameImportant.Count && _frameImportant[tile.Type])
      {
        WriteInt16(stream, tile.FrameX);
        WriteInt16(stream, tile.FrameY);
      }
    }

    if (tile.Wall > 0) WriteUInt16(stream, tile.Wall);
    if (hasLiquid)
    {
      stream.WriteByte(tile.LiquidAmount);
      stream.WriteByte(tile.Liquid switch
      {
        Terraria.Share.Liquid.LiquidContactFlags.Water => 0,
        Terraria.Share.Liquid.LiquidContactFlags.Lava => 1,
        Terraria.Share.Liquid.LiquidContactFlags.Honey => 2,
        Terraria.Share.Liquid.LiquidContactFlags.Shimmer => 3,
        _ => 0
      });
    }
  }

  private static byte[] CreateItemPayload(ItemMutation mutation)
  {
    if (mutation.Kind == ItemChangeKind.Retire)
    {
      using var retired = new MemoryStream(capacity: 2);
      WriteInt16(retired, mutation.Item.Slot);
      return retired.ToArray();
    }

    if (mutation.Kind == ItemChangeKind.Ownership)
    {
      using var ownership = new MemoryStream(capacity: 24);
      WriteInt16(ownership, mutation.Item.Slot);
      ownership.WriteByte(mutation.Item.ReservedFor is null ? byte.MaxValue : (byte)0);
      Write7BitEncodedInt(ownership, mutation.Item.ReservedFor is null ? 0 : 15);
      ownership.WriteByte(byte.MaxValue);
      Write7BitEncodedInt(ownership, 0);
      WriteSingle(ownership, mutation.Item.Position.X);
      WriteSingle(ownership, mutation.Item.Position.Y);
      return ownership.ToArray();
    }

    using var stream = new MemoryStream(capacity: 24);
    WriteInt16(stream, mutation.Item.Slot);
    WriteSingle(stream, mutation.Item.Position.X);
    WriteSingle(stream, mutation.Item.Position.Y);
    WriteSingle(stream, mutation.Item.Velocity.X);
    WriteSingle(stream, mutation.Item.Velocity.Y);
    WriteInt16(stream, checked((short)Math.Clamp(mutation.Item.Item.Quantity, 1, short.MaxValue)));
    stream.WriteByte(mutation.Item.Item.Prefix);
    stream.WriteByte(0);
    WriteInt16(stream, Terraria.Share.Items.ItemIdRules.ToNetworkType(mutation.Item.Item.ItemId));
    return stream.ToArray();
  }

  private static void WriteInt16(Stream stream, short value)
  {
    Span<byte> buffer = stackalloc byte[2];
    BinaryPrimitives.WriteInt16LittleEndian(buffer, value);
    stream.Write(buffer);
  }

  private static void WriteUInt16(Stream stream, ushort value)
  {
    Span<byte> buffer = stackalloc byte[2];
    BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
    stream.Write(buffer);
  }

  private static void WriteSingle(Stream stream, float value)
  {
    Span<byte> buffer = stackalloc byte[4];
    BinaryPrimitives.WriteSingleLittleEndian(buffer, value);
    stream.Write(buffer);
  }

  private static void Write7BitEncodedInt(Stream stream, int value)
  {
    uint remaining = checked((uint)value);
    while (remaining >= 0x80)
    {
      stream.WriteByte((byte)(remaining | 0x80));
      remaining >>= 7;
    }

    stream.WriteByte((byte)remaining);
  }
}