using System;
using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Share.Items;

/// <summary>Applies the world-item changes other domains requested at the Commit barrier.</summary>
/// <remarks>
/// Projection systems may enqueue intents, but this system is the sole owner that mutates the
/// authoritative <see cref="ItemStore"/>. Requests emitted during Projection are therefore
/// drained on the next tick's Commit pass.
/// </remarks>
public sealed class ItemSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly ItemStore _items;

  public ItemSystem(ArchWorld ecsWorld, ItemStore items)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _items = items ?? throw new ArgumentNullException(nameof(items));
  }

  public override void Update(in EcsServerTickContext context)
  {
    // 在查询之外解析队列实体：Require 内部本身要跑一次查询。
    ItemRequestQueueComponent queue = ItemRequestQueue.Require(World);
    IReadOnlyList<ItemRequest> requests = queue.Drain();
    for (int index = 0; index < requests.Count; index++)
    {
      TryApply(requests[index], out _);
    }
  }

  /// <summary>
  /// Applies one request and reports what the store did.
  /// </summary>
  /// <remarks>
  /// <para>
  /// 这是物品域**唯一**的执行入口：前置输入节点与后置 Commit 节点都调它，于是 Create、
  /// Update、Release、Retire、Consume 各自只有一处分派、一处 <see cref="ItemStore"/> 调用。
  /// 之前两处各写一份同样的 switch，改一处就会让两条路径悄悄分叉。
  /// </para>
  /// <para>
  /// 回执不在这里拼装：调用方掌握真实来源与执行 tick，由它用原请求一次构造完整结果；
  /// 内部提交路径不需要外部回执，只丢掉落选原因。
  /// </para>
  /// </remarks>
  public bool TryApply(in ItemRequest request, out string? rejection)
  {
    bool applied;
    switch (request.Kind)
    {
      case ItemRequestKind.Create:
        applied = _items.TryCreate(
            request.ItemType,
            request.Stack,
            request.Prefix,
            request.Position,
            request.Velocity,
            request.ReservedFor,
            request.NoGrabDelay,
            request.Shimmered,
            out _);
        rejection = applied ? null : "The world rejected the item creation.";
        break;
      case ItemRequestKind.Update:
        applied = _items.TryUpdate(
            request.Slot,
            request.Actor,
            request.ItemType,
            request.Stack,
            request.Prefix,
            request.Position,
            request.Velocity,
            out _);
        rejection = applied ? null : "The world rejected the item update.";
        break;
      case ItemRequestKind.Release:
        applied = _items.TryRelease(request.Slot, request.Actor);
        rejection = applied ? null : "The world rejected the ownership release.";
        break;
      case ItemRequestKind.Retire:
        applied = _items.TryRetire(request.Slot, request.Actor, out _);
        rejection = applied ? null : "The world rejected the item retirement.";
        break;
      case ItemRequestKind.Consume:
        applied = _items.TryConsume(request.Slot, request.Actor, request.Stack, out _);
        rejection = applied ? null : "The world rejected the item consumption.";
        break;
      default:
        // 内部执行遇到未知种类仍是异常：队列里出现未知种类说明有生产者在构造非法请求，
        // 静默丢弃会让它一直错下去。外部路径在调用本方法前就用拒绝挡住了未知种类。
        throw new ArgumentOutOfRangeException(nameof(request), request.Kind,
            "The item request kind is not supported.");
    }

    return applied;
  }
}
