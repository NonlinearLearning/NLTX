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
/// </remarks>
public sealed class PlayerInputRequestSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeResolver _resolver;
  private readonly InventorySystem _inventories;

  public PlayerInputRequestSystem(
      ArchWorld ecsWorld,
      IEntityRuntimeResolver resolver,
      InventorySystem inventories)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _inventories = inventories ?? throw new ArgumentNullException(nameof(inventories));
  }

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
    for (int index = 0; index < pending.Count; index++)
    {
      Apply(pending[index], movement);
    }
  }

  private void Apply(in PlayerInputRequest request, MovementAccess? movement)
  {
    if (!_resolver.TryResolve(request.Player, out ArchEntity player) ||
        player == ArchEntity.Null || !World.IsAlive(player))
    {
      return;
    }

    switch (request.Kind)
    {
      case PlayerInputRequestKind.SetPosition:
        if (World.Has<LocationComponent>(player))
        {
          World.Get<LocationComponent>(player).Coordinates = request.Position;
        }

        if (request.Movement is MovementIntent intent && World.Has<MovementIntent>(player))
        {
          _ = movement?.Write(player, in intent);
        }

        break;
      case PlayerInputRequestKind.SelectHeldSlot:
        // Version4 把包 13 的选中槽直接写进 selectedItemState（MessageBuffer.cs:996），服务端
        // 用同一语义把它记到库存上：只换索引，不搬物品。
        _inventories.TrySetHeldSlot(
            player,
            request.Slot >= 0 ? new HeldSlot(request.Slot) : null);
        break;
      case PlayerInputRequestKind.SetInventorySlot:
        if (World.Has<InventoryComponent>(player))
        {
          ItemStack stack = default;
          // 与迁移前的 PlayerInventorySlot.IsEmpty 对齐：ItemType<=0 或 Stack<=0 都表示空槽。
          if (request.ItemType > 0 &&
              request.Stack > 0 &&
              ItemIdRules.TryFromNetworkType(request.ItemType, out ItemId itemId))
          {
            stack = new ItemStack(itemId, request.Stack, request.Prefix);
          }

          _inventories.TrySetSlotValue(player, request.Slot, stack);
        }

        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(request));
    }
  }
}
