using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Terraria.Scheduling;
using Terraria.Share.Entities;

namespace Terraria.Share.Movement;

/// <summary>Stable scheduling identities used by the Movement runtime access ports.</summary>
public static class MovementRuntimeAccess
{
  // Kept aligned with the append-only production catalog entry for MovementIntent.
  public static readonly ComponentId MovementIntentId = new(18);

  private static readonly ComponentCatalog StandaloneCatalog = CreateCatalog();
  private static readonly ConditionalWeakTable<ArchWorld, MovementArbitrationState> StandaloneStates = [];

  /// <summary>
  /// Creates the Movement port for one registered node. Production ticks use the frame bound by
  /// Scheduling; direct verification systems get an equivalent short-lived frame so they exercise
  /// the same authorization and arbitration code without a world-level request queue.
  /// </summary>
  public static MovementAccess For(in EcsServerTickContext context, NodeId nodeId, int stableNodeOrder)
  {
    EcsRuntimeAccessFrame frame = context.HasRuntimeAccess
        ? context.AccessFrame
        : new EcsRuntimeAccessFrame(
            context.World,
            StandaloneCatalog,
            context.Tick,
            new PlanVersion(1),
            new GraphHash("standalone-movement"),
            nodeId,
            new CollaborationGroupId("movement.standalone"),
            [MovementIntentId],
            [MovementIntentId],
            new Dictionary<ComponentId, object>
            {
              [MovementIntentId] = StandaloneStates.GetValue(
                  context.World,
                  static _ => new MovementArbitrationState())
            });
    return new MovementAccess(frame, MovementIntentId, stableNodeOrder);
  }

  public static ComponentCatalog CreateCatalog()
  {
    ComponentCatalog catalog = new();
    catalog.Register<MovementIntent>(
        MovementIntentId,
        nameof(MovementIntent),
        schemaVersion: 1,
        ComponentStorageKind.EntityValue,
        new ComponentOwner("movement"),
        RuntimeAccessCapability.ReadWrite);
    catalog.Seal();
    return catalog;
  }
}

