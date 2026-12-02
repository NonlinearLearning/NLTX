using ArchWorld = Arch.Core.World;
using Arch.System;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;
using Terraria.Unshared.Player;

namespace Terraria.Share.Items;

/// <summary>Commits external world-item input before <c>ItemTick</c> takes its snapshot.</summary>
/// <remarks>
/// 只消费外部队列，写入复用 <see cref="ItemSystem"/> 的权威入口与同一份 <see cref="ItemStore"/>：
/// 前置适配器没有独立的写入口，否则同一份状态就有两个写者。
/// 距离校验读取"截至本请求来源序号玩家提交的位置"：先找序号不大于本请求的最后一次位置提交，
/// 若本批所有位置提交都晚于本请求，则用最早那条的提交前坐标当本批开始值。
/// </remarks>
public sealed class ItemInputApplySystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private const float ItemReach = 256f;

  private readonly ItemSystem _items;
  private readonly IItemQuery _query;
  private readonly IEntityRuntimeResolver _resolver;
  private readonly PlayerInputCommitFactQueueComponent _facts;
  private ItemInputRequestQueueComponent? _queue;

  public ItemInputApplySystem(
      ArchWorld ecsWorld,
      ItemSystem items,
      IItemQuery query,
      IEntityRuntimeResolver resolver,
      PlayerInputCommitFactQueueComponent facts)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _items = items ?? throw new ArgumentNullException(nameof(items));
    _query = query ?? throw new ArgumentNullException(nameof(query));
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _facts = facts ?? throw new ArgumentNullException(nameof(facts));
  }

  private ItemInputRequestQueueComponent Queue =>
      _queue ??= ItemInputRequestQueue.Require(World);

  public override void Update(in EcsServerTickContext context)
  {
    ItemInputRequestQueueComponent queue = Queue;
    IReadOnlyList<ItemInputRequest> pending = queue.Drain();
    if (pending.Count == 0)
    {
      return;
    }

    IReadOnlyList<PlayerInputCommitFact> positionFacts = _facts.Snapshot();
    for (int index = 0; index < pending.Count; index++)
    {
      ItemInputRequest request = pending[index];
      if (!TryValidate(request, positionFacts, context.Tick, out string? rejection))
      {
        queue.Record(new ItemInputResult(
            request.IngressSequence,
            request.Request.Actor,
            request.Request.Kind,
            request.Request.Slot,
            request.TargetTick,
            context.Tick,
            Applied: false,
            rejection));
        continue;
      }

      // 回执一次构造完：原来先填 0 再由调用方 with 覆盖，序号与 tick 有两个来源。
      bool applied = _items.TryApply(request.Request, out string? storeRejection);
      queue.Record(new ItemInputResult(
          request.IngressSequence,
          request.Request.Actor,
          request.Request.Kind,
          request.Request.Slot,
          request.TargetTick,
          context.Tick,
          applied,
          storeRejection));
    }
  }

  private bool TryValidate(
      in ItemInputRequest request,
      IReadOnlyList<PlayerInputCommitFact> positionFacts,
      long tick,
      out string? rejection)
  {
    rejection = null;
    if (request.TargetTick != tick)
    {
      rejection = "The item input does not belong to the current server tick.";
      return false;
    }

    if (!_resolver.TryResolve(request.Player, out Arch.Core.Entity player) ||
        player == Arch.Core.Entity.Null)
    {
      rejection = "The requesting player is no longer alive in this world.";
      return false;
    }

    // 距离一律按"截至本请求序号时玩家提交的位置"判定：本批里更晚的位置提交不能反向
    // 让一条先到的请求变得合法，否则到达顺序会悄悄改写结果。
    System.Numerics.Vector2 playerPosition =
        PositionAt(positionFacts, request.Player, request.IngressSequence, World, player);
    System.Numerics.Vector2 claimedPosition;
    switch (request.Request.Kind)
    {
      case ItemRequestKind.Create:
      case ItemRequestKind.Update:
        claimedPosition = request.Request.Position;
        break;
      case ItemRequestKind.Release:
      case ItemRequestKind.Retire:
      case ItemRequestKind.Consume:
        if (!_query.TryGet(request.Request.Slot, out ItemState? item) || item is null)
        {
          rejection = "The world item no longer exists.";
          return false;
        }

        claimedPosition = item.Position;
        break;
      default:
        rejection = "The item request kind is not supported.";
        return false;
    }

    if (!IsWithinReach(playerPosition, claimedPosition))
    {
      rejection = "The world item is out of reach for this request.";
      return false;
    }

    return true;
  }

  /// <summary>The player position in effect at the request's source sequence.</summary>
  private static System.Numerics.Vector2 PositionAt(
      IReadOnlyList<PlayerInputCommitFact> facts,
      EntityRuntimeHandle player,
      long ingressSequence,
      ArchWorld world,
      Arch.Core.Entity entity)
  {
    System.Numerics.Vector2 earliestPrevious = default;
    bool hasEarliest = false;
    System.Numerics.Vector2 lastCommitted = default;
    bool hasCommitted = false;
    for (int index = 0; index < facts.Count; index++)
    {
      PlayerInputCommitFact fact = facts[index];
      if (fact.Player != player ||
          fact.Kind != PlayerInputRequestKind.SetPosition ||
          !fact.Succeeded)
      {
        continue;
      }

      if (fact.IngressSequence <= ingressSequence)
      {
        lastCommitted = fact.Position;
        hasCommitted = true;
        continue;
      }

      if (!hasEarliest)
      {
        earliestPrevious = fact.PreviousPosition;
        hasEarliest = true;
      }
    }

    if (hasCommitted)
    {
      return lastCommitted;
    }

    if (hasEarliest)
    {
      // 本批所有位置提交都晚于这条请求：距离按"本批开始值"判定。
      return earliestPrevious;
    }

    return world.Has<Terraria.Share.Entities.LocationComponent>(entity)
        ? world.Get<Terraria.Share.Entities.LocationComponent>(entity).Coordinates
        : default;
  }

  private static bool IsWithinReach(
      System.Numerics.Vector2 playerPosition,
      System.Numerics.Vector2 itemPosition)
  {
    return System.Numerics.Vector2.Distance(playerPosition, itemPosition) <= ItemReach;
  }
}