using System;
using Arch.System;
using ArchWorld = Arch.Core.World;
using ArchEntity = Arch.Core.Entity;
using Terraria.Share.Entities;
using Terraria.Share.Inventory;
using Terraria.Share.Items;
using Terraria.Share.Movement;
using Terraria.Share.Relationships;
using Terraria.Scheduling;

namespace Terraria.Unshared.Player;

/// <summary>Applies the player state changes other domains asked for.</summary>
/// <remarks>
/// Registered at the start of the simulation phase, so positions and inventory slots taken from
/// inbound packets in the preparation phase are in place before any movement or attribute system
/// reads them — the same tick ordering packet handling had when it wrote components directly.
/// <para>
/// 每次应用都写一条提交事实：投影与回执只认事实里的权威值，不认原始请求。
/// </para>
/// </remarks>
public sealed class PlayerInputRequestSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeResolver _resolver;
  private readonly InventorySystem _inventories;
  private PlayerInputCommitFactQueueComponent? _facts;

  public PlayerInputRequestSystem(
      ArchWorld ecsWorld,
      IEntityRuntimeResolver resolver,
      InventorySystem inventories)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _inventories = inventories ?? throw new ArgumentNullException(nameof(inventories));
    // 提交事实由本系统产出，宿主存在性由自己在组合期保证（tick 内建实体是结构写）。
    _facts = PlayerInputCommitFactQueue.Ensure(ecsWorld);
  }

  /// <summary>Facts recorded by this system; the projection node reads them after the barrier.</summary>
  public PlayerInputCommitFactQueueComponent Facts =>
      _facts ??= PlayerInputCommitFactQueue.Ensure(World);

  public override void Update(in EcsServerTickContext context)
  {
    // 在查询之外解析队列实体：Require 内部本身要跑一次查询。
    PlayerInputRequestQueueComponent queue = PlayerInputRequestQueue.Require(World);
    IReadOnlyList<PlayerInputRequest> pending = queue.Drain();
    MovementAccess? movement = null;
    if (pending.Count > 0)
    {
      movement = MovementRuntimeAccess.For(
          in context,
          new NodeId("player.input.apply"),
          stableNodeOrder: 10);
    }

    PlayerInputCommitFactQueueComponent facts = Facts;
    for (int index = 0; index < pending.Count; index++)
    {
      Apply(pending[index], context.Tick, movement, facts);
    }
  }

  private void Apply(
      in PlayerInputRequest request,
      long tick,
      MovementAccess? movement,
      PlayerInputCommitFactQueueComponent facts)
  {
    if (!_resolver.TryResolve(request.Player, out ArchEntity player) ||
        player == ArchEntity.Null || !World.IsAlive(player))
    {
      facts.Record(Rejected(request, tick, InventoryTransferFailure.InvalidEntity));
      return;
    }

    switch (request.Kind)
    {
      case PlayerInputRequestKind.SetPosition:
        {
          if (!World.Has<LocationComponent>(player))
          {
            facts.Record(Rejected(request, tick, InventoryTransferFailure.InvalidEntity));
            break;
          }

          System.Numerics.Vector2 previous =
              World.Get<LocationComponent>(player).Coordinates;
          World.Get<LocationComponent>(player).Coordinates = request.Position;
          if (request.Movement is MovementIntent intent && World.Has<MovementIntent>(player))
          {
            _ = movement?.Write(player, in intent);
          }

          facts.Record(new PlayerInputCommitFact(
              request.Kind,
              request.Player,
              request.IngressSequence,
              tick,
              Succeeded: true,
              InventoryTransferFailure.None,
              Slot: -1,
              ItemType: 0,
              Stack: 0,
              Prefix: 0,
              Position: request.Position,
              PreviousPosition: previous));
          break;
        }

      case PlayerInputRequestKind.SelectHeldSlot:
        {
          if (!World.Has<InventoryComponent>(player))
          {
            facts.Record(Rejected(request, tick, InventoryTransferFailure.MissingInventory));
            break;
          }

          // Version4 把包 13 的选中槽直接写进 selectedItemState（MessageBuffer.cs:996），服务端
          // 用同一语义把它记到库存上：只换索引，不搬物品。
          InventoryTransferResult held = _inventories.TrySetHeldSlot(
              player,
              request.Slot >= 0 ? new HeldSlot(request.Slot) : null);
          facts.Record(FromResult(request, tick, held, player, itemType: 0, stack: 0, prefix: 0));
          break;
        }

      case PlayerInputRequestKind.SetInventorySlot:
        {
          if (!World.Has<InventoryComponent>(player))
          {
            facts.Record(Rejected(request, tick, InventoryTransferFailure.MissingInventory));
            break;
          }

          ItemStack stack = default;
          // 与迁移前的 PlayerInventorySlot.IsEmpty 对齐：ItemType<=0 或 Stack<=0 都表示空槽。
          if (request.ItemType > 0 &&
              request.Stack > 0 &&
              ItemIdRules.TryFromNetworkType(request.ItemType, out ItemId itemId))
          {
            stack = new ItemStack(itemId, request.Stack, request.Prefix);
          }

          InventoryTransferResult result = _inventories.TrySetSlotValue(player, request.Slot, stack);
          facts.Record(FromResult(
              request,
              tick,
              result,
              player,
              stack.IsEmpty ? 0 : ItemIdRules.ToNetworkType(stack.ItemId),
              stack.IsEmpty ? 0 : stack.Quantity,
              stack.IsEmpty ? (byte)0 : stack.Prefix));
          break;
        }

      default:
        throw new ArgumentOutOfRangeException(nameof(request));
    }
  }

  private PlayerInputCommitFact FromResult(
      in PlayerInputRequest request,
      long tick,
      in InventoryTransferResult result,
      ArchEntity player,
      int itemType,
      int stack,
      byte prefix)
  {
    System.Numerics.Vector2 position =
        World.Has<LocationComponent>(player)
            ? World.Get<LocationComponent>(player).Coordinates
            : default;
    return new PlayerInputCommitFact(
        request.Kind,
        request.Player,
        request.IngressSequence,
        tick,
        result.Succeeded,
        result.Failure,
        request.Slot,
        // 失败时权威槽值仍要能被读到：投影只在成功时回显，所以这里留 0 不影响正确性，
        // 但读事实的人能一眼看出"这条没提交"。
        result.Succeeded ? itemType : 0,
        result.Succeeded ? stack : 0,
        result.Succeeded ? prefix : (byte)0,
        position,
        position);
  }

  private static PlayerInputCommitFact Rejected(
      in PlayerInputRequest request,
      long tick,
      InventoryTransferFailure failure)
  {
    _ = tick;
    return new PlayerInputCommitFact(
        request.Kind,
        request.Player,
        request.IngressSequence,
        tick,
        Succeeded: false,
        failure,
        request.Slot,
        ItemType: 0,
        Stack: 0,
        Prefix: 0,
        Position: default,
        PreviousPosition: default);
  }
}