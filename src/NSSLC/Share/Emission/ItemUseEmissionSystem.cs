using System;
using System.Collections.Generic;
using System.Numerics;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;
using Terraria.Share.Items;
using Terraria.Share.Player;
using Terraria.Share.Relationships;

namespace Terraria.Share.Emission;

/// <summary>
/// Turns applied item-use facts into emission intents.
/// </summary>
/// <remarks>
/// 这是发射域对 Player 域的<b>输入接缝</b>：Player 只发布"某玩家在某 tick 成功使用了某物品"，
/// 由谁发射、发射什么由本系统按内容决定。它读共享目录 <see cref="ItemUseCatalog" />，
/// 不读玩家状态、不碰库存，也不写对方域的组件。
/// <para>
/// 本系统只<b>入队发射意图</b>，不产出生成请求：解析内容定义、推导阵营、构造生成请求
/// 都归 <see cref="EmissionDrainSystem{TResult}" />。物品使用只需要知道"用这个内容、从这个位置发"，
/// 这正是 <see cref="EmissionRequest" /> 的三字段。
/// </para>
/// <para>
/// 队列按 tick 号排空，因此本系统必须与 <see cref="EmissionDrainSystem{TResult}" /> 处于<b>同一相位</b>
/// 并排在它之前。
/// </para>
/// </remarks>
public sealed class ItemUseEmissionSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeResolver _resolver;
  private readonly ItemUseCatalog _itemUses;
  private readonly List<ItemUseEmissionResult> _results = [];
  private PlayerItemUseFactQueueComponent? _facts;

  public ItemUseEmissionSystem(
      ArchWorld world,
      IEntityRuntimeResolver resolver,
      ItemUseCatalog itemUses)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _itemUses = itemUses ?? throw new ArgumentNullException(nameof(itemUses));
  }

  /// <summary>Gets the routing outcome of every fact drained by the last update.</summary>
  public IReadOnlyList<ItemUseEmissionResult> Results => _results;

  private PlayerItemUseFactQueueComponent Facts => _facts ??= PlayerItemUseFactQueue.Require(World);

  public override void Update(in EcsServerTickContext context)
  {
    _results.Clear();
    IReadOnlyList<PlayerItemUseFact> facts = Facts.Drain();
    for (int index = 0; index < facts.Count; index++)
    {
      Apply(facts[index], context.Tick);
    }
  }

  private void Apply(in PlayerItemUseFact fact, long tick)
  {
    // 只有真正落地的使用才射击：被拒的请求只是"玩家按了一下"，没有内容语义。
    if (fact.Outcome != PlayerItemUseOutcomeKind.Applied)
    {
      return;
    }

    if (!_itemUses.TryGet(fact.ItemId, out ItemUse use))
    {
      Record(fact, ItemUseEmissionStatus.UseUnknown);
      return;
    }

    if (use.Shoot is not ItemShootProfile shoot)
    {
      Record(fact, ItemUseEmissionStatus.NoShootProfile);
      return;
    }

    if (!_resolver.TryResolve(fact.Player, out ArchEntity owner) ||
        owner == ArchEntity.Null ||
        !World.IsAlive(owner) ||
        !World.Has<LocationComponent>(owner))
    {
      Record(fact, ItemUseEmissionStatus.OwnerUnavailable);
      return;
    }

    // 局部偏移在这里加上：发射意图只接受绝对世界坐标，不读发射者位置。
    Vector2 origin = World.Get<LocationComponent>(owner).Coordinates + shoot.Offset;
    EmissionQueue.Enqueue(
        World,
        new EmissionRequest(fact.Player, shoot.ProjectileId, origin),
        tick);
    Record(fact, ItemUseEmissionStatus.Enqueued);
  }

  private void Record(in PlayerItemUseFact fact, ItemUseEmissionStatus status)
  {
    _results.Add(new ItemUseEmissionResult(fact.Player, fact.ItemId, status));
  }
}
