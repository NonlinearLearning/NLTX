using ArchWorld = Arch.Core.World;
using Terraria.Share.Items;
using Terraria.Share.Movement;
using Terraria.Share.Relationships;
using Terraria.Unshared.Player;
using Terraria.Unshared.World;

namespace Terraria.Network;

/// <summary>Maps each allowed message to the request queue of its target domain owner.</summary>
/// <remarks>
/// 这是"数据如何更新"的唯一入口：它把解码后的消息翻成目标域认可的请求，写进该域的队列，
/// 领域节点随后在自己的调度位置做权威校验与提交。协作层本身不写任何领域状态。
/// <para>
/// 一批子请求先取得全部容量再一起交出：队列里只进一半会让同一条消息的语义半途生效，
/// 而且调用方已经无法回滚。容量不足时返回 <see cref="ServerCoordinationOutcome.Deferred"/>，
/// 消息留在候选序里的原位置，下一轮复验来源、绑定与阶段。
/// </para>
/// <para>
/// 有任何一条路由的语义还不该由本层解释时，它继续走原包处理器：解码与准入细节没搬完就改道，
/// 会同时改变行为与时序，而每一轮只证明被接管的那几条路径成立。
/// </para>
/// </remarks>
public sealed class ServerCoordinationIngress : IServerCoordinationIngress
{
  private readonly ArchWorld _world;
  private readonly ICommunicationPacketHandler _fallback;
  private readonly ServerCoordinationRouteCatalog _routes;
  private PlayerInputRequestQueueComponent? _playerInputs;
  private WorldInputRequestQueueComponent? _worldInputs;
  private ItemInputRequestQueueComponent? _itemInputs;

  public ServerCoordinationIngress(
      ArchWorld world,
      ICommunicationPacketHandler fallback,
      ServerCoordinationRouteCatalog routes)
  {
    _world = world ?? throw new ArgumentNullException(nameof(world));
    _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
    _routes = routes ?? throw new ArgumentNullException(nameof(routes));
  }

  /// <summary>Messages that produced a domain request in this ingress.</summary>
  public long RoutedCount { get; private set; }

  /// <summary>Messages handed to the unchanged packet handler instead.</summary>
  public long FallbackCount { get; private set; }

  /// <summary>Messages consumed here without producing any request.</summary>
  public long RefusedCount { get; private set; }

  /// <summary>Messages that produced no request because a queue had no capacity.</summary>
  public long DeferredCount { get; private set; }

  private PlayerInputRequestQueueComponent PlayerInputs =>
      _playerInputs ??= PlayerInputRequestQueue.Require(_world);

  private WorldInputRequestQueueComponent WorldInputs =>
      _worldInputs ??= WorldInputRequestQueue.Require(_world);

  private ItemInputRequestQueueComponent ItemInputs =>
      _itemInputs ??= ItemInputRequestQueue.Require(_world);

  public ServerCoordinationResult Accept(ServerCoordinationInput input)
  {
    ArgumentNullException.ThrowIfNull(input);
    InboundCommunicationPacket packet = input.Accepted;
    if (!_routes.IsRegistered(packet.Envelope.MessageId))
    {
      FallbackCount++;
      IReadOnlyList<OutboundPacketIntent> intents =
          _fallback.Handle(packet, input.Session, input.Timing.TargetTick);
      return ServerCoordinationResult.Accepted(0, intents);
    }

    if (input.Session.Player is not EntityRuntimeHandle handle)
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    return packet.Envelope.MessageId switch
    {
      GameCommunicationAdapter.TileManipulationMessageId =>
          HandOverTileManipulation(handle, packet, input, WorldInputs),
      GameCommunicationAdapter.PlayerControlsMessageId =>
          HandOverPlayerControls(handle, packet, input, PlayerInputs),
      GameCommunicationAdapter.SyncEquipmentMessageId =>
          HandOverInventorySlot(handle, packet, input, PlayerInputs),
      GameCommunicationAdapter.SyncItemMessageId =>
          HandOverWorldItem(handle, packet, input, ItemInputs),
      GameCommunicationAdapter.ReleaseItemOwnershipMessageId =>
          HandOverWorldItemRelease(handle, packet, input, ItemInputs),
      GameCommunicationAdapter.SyncItemDespawnMessageId =>
          HandOverWorldItemRetirement(handle, packet, input, ItemInputs),
      _ => Refuse(),
    };
  }

  private ServerCoordinationResult HandOverPlayerControls(
      EntityRuntimeHandle handle,
      InboundCommunicationPacket packet,
      ServerCoordinationInput input,
      PlayerInputRequestQueueComponent queue)
  {
    RoutedCount++;
    if (!PlayerControlsMessage.TryDecode(
            packet.Frame.Payload.Span,
            out PlayerControlsMessage controls))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    MovementIntent intent = new(
        controls.Velocity,
        input.Timing.TargetTick,
        priority: 0,
        jumpRequested: controls.JumpRequested,
        hasDesiredVelocity: controls.HasVelocity,
        source: MovementIntentSource.Input,
        sourceRevision: input.IngressSequence);
    PlayerInputRequest[] batch =
    [
      new PlayerInputRequest(
          PlayerInputRequestKind.SetPosition,
          Player: handle,
          Position: controls.Position,
          Movement: intent,
          IngressSequence: input.IngressSequence),
      new PlayerInputRequest(
          PlayerInputRequestKind.SelectHeldSlot,
          Player: handle,
          Slot: controls.SelectedSlot,
          IngressSequence: input.IngressSequence),
    ];
    return queue.TryEnqueueAll(batch)
        ? ServerCoordinationResult.Accepted(batch.Length)
        : Defer();
  }

  private ServerCoordinationResult HandOverInventorySlot(
      EntityRuntimeHandle handle,
      InboundCommunicationPacket packet,
      ServerCoordinationInput input,
      PlayerInputRequestQueueComponent queue)
  {
    RoutedCount++;
    if (!InventorySlotMessage.TryDecode(packet.Frame.Payload.Span, out InventorySlotMessage slot))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    PlayerInputRequest[] batch =
    [
      new PlayerInputRequest(
          PlayerInputRequestKind.SetInventorySlot,
          Player: handle,
          Slot: slot.Slot,
          ItemType: slot.ItemType,
          Stack: slot.Stack,
          Prefix: slot.Prefix,
          IngressSequence: input.IngressSequence),
    ];
    return queue.TryEnqueueAll(batch)
        ? ServerCoordinationResult.Accepted(batch.Length)
        : Defer();
  }

  private ServerCoordinationResult HandOverTileManipulation(
      EntityRuntimeHandle handle,
      InboundCommunicationPacket packet,
      ServerCoordinationInput input,
      WorldInputRequestQueueComponent queue)
  {
    RoutedCount++;
    if (!TileManipulationMessage.TryDecode(packet.Frame.Payload.Span, out TileManipulationMessage message))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    WorldInteractionOperation operation = message.IsBreak
        ? WorldInteractionOperation.BreakTile
        : WorldInteractionOperation.PlaceTile;
    WorldInputRequest request = new(
        Player: handle,
        Operation: operation,
        Coordinate: new WorldTileCoordinate(message.X, message.Y),
        TileType: message.IsBreak ? (ushort)0 : checked((ushort)message.TileType),
        Style: message.Style,
        Tick: input.Timing.TargetTick,
        IngressSequence: input.IngressSequence,
        Epoch: packet.Envelope.Epoch);
    if (!queue.TryEnqueueAll([request]))
    {
      DeferredCount++;
      return ServerCoordinationResult.Deferred();
    }

    return ServerCoordinationResult.Accepted(1);
  }

  private ServerCoordinationResult HandOverWorldItem(
      EntityRuntimeHandle handle,
      InboundCommunicationPacket packet,
      ServerCoordinationInput input,
      ItemInputRequestQueueComponent queue)
  {
    RoutedCount++;
    if (!WorldItemMessage.TryDecode(packet.Frame.Payload.Span, out WorldItemMessage item))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    if (item.Stack > 0 && !ItemIdRules.TryFromNetworkType(item.ItemType, out _))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    ItemRequest request = item.Slot == 400
        ? new ItemRequest(
            ItemRequestKind.Create,
            Slot: item.Slot,
            Actor: packet.Envelope.Epoch,
            ItemType: item.ItemType,
            Stack: item.Stack,
            Prefix: item.Prefix,
            Position: item.Position,
            Velocity: item.Velocity,
            ReservedFor: item.ReservedFor(packet.Envelope.Epoch))
        : new ItemRequest(
            ItemRequestKind.Update,
            Slot: item.Slot,
            Actor: packet.Envelope.Epoch,
            ItemType: item.ItemType,
            Stack: item.Stack,
            Prefix: item.Prefix,
            Position: item.Position,
            Velocity: item.Velocity);
    return EnqueueItem(queue, request, handle, input);
  }

  private ServerCoordinationResult HandOverWorldItemRelease(
      EntityRuntimeHandle handle,
      InboundCommunicationPacket packet,
      ServerCoordinationInput input,
      ItemInputRequestQueueComponent queue)
  {
    RoutedCount++;
    if (!WorldItemReleaseMessage.TryDecode(packet.Frame.Payload.Span, out short slot))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    return EnqueueItem(
        queue,
        new ItemRequest(ItemRequestKind.Release, Slot: slot, Actor: packet.Envelope.Epoch),
        handle,
        input);
  }

  private ServerCoordinationResult HandOverWorldItemRetirement(
      EntityRuntimeHandle handle,
      InboundCommunicationPacket packet,
      ServerCoordinationInput input,
      ItemInputRequestQueueComponent queue)
  {
    RoutedCount++;
    if (!WorldItemRetirementMessage.TryDecode(packet.Frame.Payload.Span, out short slot))
    {
      RefusedCount++;
      return ServerCoordinationResult.Rejected();
    }

    return EnqueueItem(
        queue,
        new ItemRequest(ItemRequestKind.Retire, Slot: slot, Actor: packet.Envelope.Epoch),
        handle,
        input);
  }

  private ServerCoordinationResult EnqueueItem(
      ItemInputRequestQueueComponent queue,
      in ItemRequest request,
      EntityRuntimeHandle handle,
      ServerCoordinationInput input)
  {
    ItemInputRequest[] batch =
    [
      new ItemInputRequest(
          request,
          Player: handle,
          IngressSequence: input.IngressSequence,
          TargetTick: input.Timing.TargetTick),
    ];
    if (!queue.TryEnqueueAll(batch))
    {
      return Defer();
    }

    return ServerCoordinationResult.Accepted(1);
  }

  private ServerCoordinationResult Defer()
  {
    DeferredCount++;
    return ServerCoordinationResult.Deferred();
  }

  private ServerCoordinationResult Refuse()
  {
    RefusedCount++;
    return ServerCoordinationResult.Rejected();
  }
}