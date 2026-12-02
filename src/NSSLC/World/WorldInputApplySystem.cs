using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Unshared.World;

/// <summary>Commits external world input before any simulation system reads the tile state.</summary>
/// <remarks>
/// <para>
/// 只消费外部队列，逐条复用 <see cref="WorldInteractionSystem"/> 的权限校验与拆放实现：
/// 同一格的两条命令各自得到结果，第二条以第一条成功后的地块为输入。
/// </para>
/// <para>
/// 外部路径不经过实体请求槽：请求已经在 <see cref="WorldInputRequest"/> 里，执行直接返回本次
/// 调用的 <see cref="WorldInteractionResult"/>，再由调用方用原请求的序号、epoch、目标 tick 和
/// 本次执行 tick 记一条 <see cref="WorldInputResult"/>。中间不再构造临时组件，也不存在
/// "还没尝试"的占位结果。
/// </para>
/// </remarks>
public sealed class WorldInputApplySystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly WorldInteractionSystem _interactions;
  private readonly IEntityRuntimeResolver _resolver;
  private readonly WorldDropFactQueueComponent _drops;

  public WorldInputApplySystem(
      ArchWorld ecsWorld,
      WorldInteractionSystem interactions,
      IEntityRuntimeResolver resolver)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _interactions = interactions ?? throw new ArgumentNullException(nameof(interactions));
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _drops = WorldDropFactQueue.Ensure(ecsWorld);
  }

  public override void Update(in EcsServerTickContext context)
  {
    WorldInputRequestQueueComponent queue = WorldInputRequestQueue.Require(World);
    IReadOnlyList<WorldInputRequest> pending = queue.Drain();
    long tick = context.Tick;
    for (int index = 0; index < pending.Count; index++)
    {
      WorldInputRequest request = pending[index];
      WorldInteractionResult outcome = Apply(request, tick);
      queue.Record(new WorldInputResult(
          request.IngressSequence,
          request.Epoch,
          request.Tick,
          tick,
          request.Operation,
          request.Coordinate,
          outcome.Succeeded
              ? WorldInteractionResultStatus.Succeeded
              : WorldInteractionResultStatus.Rejected,
          outcome.Failure,
          outcome.DropItemType,
          outcome.DropStack));
      if (outcome.Succeeded && outcome.DropItemType > 0)
      {
        // 掉落只从这里进入后置物品提交：投影不再从按坐标合并的表里推掉落。
        _drops.Record(new WorldDropFact(request.Coordinate, outcome.DropItemType, outcome.DropStack));
      }
    }
  }

  private WorldInteractionResult Apply(in WorldInputRequest request, long tick)
  {
    // 序号与 tick 的非负检查原本由实体请求组件的构造器承担；外部路径不构造那个组件，
    // 所以校验必须在任何地块写入之前发生。
    if (request.IngressSequence < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(request), request.IngressSequence,
          "The world input sequence must not be negative.");
    }

    if (request.Tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(request), request.Tick,
          "The world input tick must not be negative.");
    }

    if (request.Tick != tick)
    {
      // 延期的包在交接时用新的目标 tick 构造请求；走到这里说明请求与执行不在同一轮，
      // 仍然执行会把"哪一轮生效"变得不可判定。
      return WorldInteractionResult.Rejected(
          "The world input does not belong to the current server tick.");
    }

    if (!_resolver.TryResolve(request.Player, out Arch.Core.Entity player) ||
        player == Arch.Core.Entity.Null ||
        !World.IsAlive(player))
    {
      return WorldInteractionResult.Rejected(
          "The requesting player is no longer alive in this world.");
    }

    WorldInteractionPermission permission =
        WorldInteractionPermissionRules.RequiredFor(request.Operation);
    if (permission == WorldInteractionPermission.None ||
        !_interactions.TryAcquire(player, permission, out WorldInteractionAccess access))
    {
      return WorldInteractionResult.Rejected(
          "The entity does not have permission for the requested world operation.");
    }

    return request.Operation switch
    {
      WorldInteractionOperation.BreakTile =>
          _interactions.TryBreakTile(access, request.Coordinate),
      WorldInteractionOperation.PlaceTile =>
          _interactions.TryPlaceTile(access, request.Coordinate, request.TileType, request.Style),
      _ => WorldInteractionResult.Rejected(
          "The requested world operation is not supported."),
    };
  }
}
