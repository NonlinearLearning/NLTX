using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Unshared.World;

/// <summary>
/// Authorizes entities with WorldInteractionCapabilityComponent before calling the world port.
/// </summary>
/// <remarks>
/// The system is intended for the NSSLC Commit phase. It consumes one pending request per entity
/// through the Arch World query API and writes the result component in place. The tile map remains
/// owned by the world owner; reads use IWorldTileReader and writes use IWorldInteractionWorld.
/// </remarks>
public sealed class WorldInteractionSystem : BaseSystem<ArchWorld, EcsServerTickContext> {
  private readonly IWorldTileReader _tileReader;
  private readonly IWorldInteractionWorld _world;
  private readonly WorldDropFactQueueComponent _drops;

  public WorldInteractionSystem(
      ArchWorld ecsWorld,
      IWorldTileReader tileReader,
      IWorldInteractionWorld world)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld))) {
    ArgumentNullException.ThrowIfNull(tileReader);
    ArgumentNullException.ThrowIfNull(world);
    _tileReader = tileReader;
    _world = world;
    _drops = WorldDropFactQueue.Ensure(ecsWorld);
  }

  /// <summary>
  /// Consumes pending requests from entities that already carry a result component.
  /// </summary>
  /// <remarks>
  /// Register this system in the last segment before the barrier when the request should be
  /// applied after simulation. No entity or component structure is changed by this method.
  /// 结果是本次调用的局部值：先按它派发掉落，再转成实体结果槽。系统上不保留"上一次结果"，
  /// 否则连续处理拆除、读格或拒绝时，后一次会继承前一次的掉落。
  /// </remarks>
  public override void Update(in EcsServerTickContext context) {
    long tick = context.Tick;
    QueryDescription query = new QueryDescription()
        .WithAll<WorldInteractionRequestComponent>()
        .WithAll<WorldInteractionResultComponent>();

    World.Query(
        in query,
        (ArchEntity entity,
            ref WorldInteractionRequestComponent request,
            ref WorldInteractionResultComponent result) => {
          if (!request.IsPending) {
            return;
          }

          if (request.Tick != tick) {
            result = WorldInteractionResultComponent.Rejected(
                in request,
                "The world request does not belong to the current server tick.");
            request.MarkConsumed();
            return;
          }

          (WorldInteractionResult outcome, WorldTileState tile) =
              ProcessRequest(entity, in request);
          if (outcome.Succeeded && outcome.DropItemType > 0) {
            _drops.Record(new WorldDropFact(
                request.Coordinate,
                outcome.DropItemType,
                outcome.DropStack));
          }

          result = outcome.Succeeded
              ? WorldInteractionResultComponent.Success(in request, tile)
              : WorldInteractionResultComponent.Rejected(
                  in request,
                  outcome.Failure ?? "The world rejected the operation.");
          request.MarkConsumed();
        });
  }

  /// <summary>Issues a token limited to permissions currently held by the entity.</summary>
  public bool TryAcquire(
      ArchEntity entity,
      WorldInteractionPermission requested,
      out WorldInteractionAccess access) {
    access = default;
    if (!WorldInteractionPermissionRules.IsKnown(requested) || !TryGetCapability(entity, out
            WorldInteractionCapabilityComponent capability) || !capability.Allows(requested)) {
      return false;
    }

    access = new WorldInteractionAccess(entity, requested);
    return true;
  }

  public bool TryReadTile(
      WorldInteractionAccess access,
      WorldTileCoordinate coordinate,
      out WorldTileState tile) {
    if (!TryValidateAccess(access, WorldInteractionPermission.ReadTile)) {
      tile = default;
      return false;
    }

    return _tileReader.TryReadTile(coordinate, out tile);
  }

  public WorldInteractionResult TryBreakTile(
      WorldInteractionAccess access,
      WorldTileCoordinate coordinate) {
    if (!TryValidateAccess(access, WorldInteractionPermission.BreakTile)) {
      return WorldInteractionResult.Rejected(
          "The entity does not have permission to break tiles.");
    }

    return _world.TryBreakTile(coordinate);
  }

  public WorldInteractionResult TryPlaceTile(
      WorldInteractionAccess access,
      WorldTileCoordinate coordinate,
      ushort tileType,
      byte style = 0) {
    if (!TryValidateAccess(access, WorldInteractionPermission.PlaceTile)) {
      return WorldInteractionResult.Rejected(
          "The entity does not have permission to place tiles.");
    }

    return _world.TryPlaceTile(coordinate, tileType, style);
  }

  private bool TryValidateAccess(
      WorldInteractionAccess access,
      WorldInteractionPermission required) {
    return access.Allows(required) &&
        TryGetCapability(access.Entity, out WorldInteractionCapabilityComponent capability) &&
        capability.Allows(required);
  }

  private bool TryGetCapability(
      ArchEntity entity,
      out WorldInteractionCapabilityComponent capability) {
    capability = default;
    if (entity.WorldId != World.Id || !World.IsAlive(entity) ||
        !World.TryGet(entity, out capability)) {
      return false;
    }

    return WorldInteractionPermissionRules.IsKnown(capability.Permissions);
  }

  private (WorldInteractionResult Outcome, WorldTileState Tile) ProcessRequest(
      ArchEntity entity,
      in WorldInteractionRequestComponent request) {
    WorldInteractionPermission permission =
        WorldInteractionPermissionRules.RequiredFor(request.Operation);

    if (permission == WorldInteractionPermission.None ||
        !TryAcquire(entity, permission, out WorldInteractionAccess access)) {
      return (
          WorldInteractionResult.Rejected(
              "The entity does not have permission for the requested world operation."),
          default);
    }

    switch (request.Operation) {
      case WorldInteractionOperation.ReadTile:
        if (TryReadTile(access, request.Coordinate, out WorldTileState tile)) {
          return (WorldInteractionResult.Success(), tile);
        }

        return (
            WorldInteractionResult.Rejected("The world rejected the tile read request."),
            default);
      case WorldInteractionOperation.BreakTile:
        return (TryBreakTile(access, request.Coordinate), default);
      case WorldInteractionOperation.PlaceTile:
        return (
            TryPlaceTile(access, request.Coordinate, request.TileType, request.Style),
            default);
      default:
        return (
            WorldInteractionResult.Rejected("The requested world operation is not supported."),
            default);
    }
  }
}
