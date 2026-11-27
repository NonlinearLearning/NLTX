using System;
using System.Collections.Generic;
using Terraria.Network;
using Terraria.Unshared.Chat;
using Terraria.Unshared.EntitySpawn;
using Terraria.Unshared.World;
using Terraria.Share.Attributes;
using Terraria.Share.Combat;
using Terraria.Share.Emission;
using Terraria.Share.Entities;
using Terraria.Share.Inventory;
using Terraria.Share.Items;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;
using Terraria.Share.Player;
using Terraria.Unshared.Npc;
using Terraria.Unshared.Player;
using Terraria.Unshared.Projectiles;

namespace Terraria.Server;

/// <summary>
/// The declared execution order of the production server registrations: 50 keys in four segments.
/// </summary>
/// <remarks>
/// This table is a tripwire, not a second scheduler. <see cref="Validate"/> proves on every startup
/// that <c>Program.BuildRegistrations</c> still produces exactly this sequence, so a reordered
/// registration fails loudly here instead of silently changing the tick.
/// <para>
/// Why a table exists at all: the execution order is produced by the composition root, and no test
/// project can build the real 50 systems (they need a loaded world, a listening socket and content
/// catalogs). The table lets a verification project assert the sequence offline, while the server
/// keeps the table and the code from drifting apart.
/// </para>
/// <para>
/// The four segments are the old four phases with the phase names removed: the composition root now
/// hands the server a segment plan instead of tagging every registration with an enum member. This
/// table is the intentional temporary debt of the "segments come from outside" batch — the compiled
/// plan replaces it, and until then no new system may be added without updating it.
/// </para>
/// <para>
/// Order inside one segment is the order the registration was written (D-4).
/// </para>
/// </remarks>
public static class EcsServerRegistrationOrder
{
  /// <summary>The 7 systems that run first, before anything else in the tick.</summary>
  public static readonly IReadOnlyList<ComponentSystemType> Preparation =
      Array.AsReadOnly(
      [
          ComponentSystemType.CommunicationIngressPreparation,
          ComponentSystemType.CommunicationSessionTick,
          ComponentSystemType.CombatProjectileSpawn,
          ComponentSystemType.CombatProjectileTargetAcquisition,
          ComponentSystemType.CombatProjectileAiMovement,
          ComponentSystemType.ProjectileItemUseSpawn,
          ComponentSystemType.CombatProjectileEmissionDrain,
      ]);

  /// <summary>The 24 simulation systems.</summary>
  public static readonly IReadOnlyList<ComponentSystemType> Simulation =
      Array.AsReadOnly(
      [
          ComponentSystemType.PlayerInputApply,
          ComponentSystemType.LifeAttributeSynchronization,
          ComponentSystemType.CombatPhysicsContactCapture,
          ComponentSystemType.CombatProjectileTileResolution,
          ComponentSystemType.CombatProjectileLifetime,
          ComponentSystemType.CombatProjectileDamageRequest,
          ComponentSystemType.WorldTick,
          ComponentSystemType.ItemTick,
          ComponentSystemType.InventoryPickupRequest,
          ComponentSystemType.EntitySpawn,
          ComponentSystemType.WorldTileEntityRequest,
          ComponentSystemType.PlayerItemUse,
          ComponentSystemType.ChatDomain,
          ComponentSystemType.NpcAiIntent,
          ComponentSystemType.NpcMovementIntent,
          ComponentSystemType.GravityTick,
          ComponentSystemType.AttributeTick,
          ComponentSystemType.BuffApply,
          ComponentSystemType.BuffTick,
          ComponentSystemType.StatusEffectBehavior,
          ComponentSystemType.StatusEffectPeriodic,
          ComponentSystemType.CooldownTick,
          ComponentSystemType.MovementIntentOwner,
          ComponentSystemType.SpatialSimulation,
      ]);

  /// <summary>The 14 systems that commit this tick's facts, still before the barrier.</summary>
  public static readonly IReadOnlyList<ComponentSystemType> Commit =
      Array.AsReadOnly(
      [
          ComponentSystemType.ItemRequestCommit,
          ComponentSystemType.CommunicationSessionCommit,
          ComponentSystemType.CombatImmunityWindow,
          ComponentSystemType.CombatAttackerImmunity,
          ComponentSystemType.CombatAttackRequest,
          ComponentSystemType.CombatDamageRequest,
          ComponentSystemType.CombatProjectileDamageResult,
          ComponentSystemType.CombatNpcResult,
          ComponentSystemType.CombatPlayerResult,
          ComponentSystemType.CombatPlayerDeathRespawn,
          ComponentSystemType.CombatLifeRestore,
          ComponentSystemType.CombatProjectileTermination,
          ComponentSystemType.NpcNetworkIdentity,
          ComponentSystemType.WorldInteractionCommit,
      ]);

  /// <summary>The 4 systems that run after the barrier and may read what it created.</summary>
  public static readonly IReadOnlyList<ComponentSystemType> Projection =
      Array.AsReadOnly(
      [
          ComponentSystemType.NetworkNpcProjection,
          ComponentSystemType.ChatNetworkProjection,
          ComponentSystemType.NetworkWorldProjection,
          ComponentSystemType.CommunicationOutboundProjection,
      ]);

/// <summary>
  /// 每个生产注册的读写声明：节点分层与数据边推导的唯一输入（计划 P5-2，D-6 选 B）。
  /// </summary>
  /// <remarks>
  /// 语义与 <see cref="EcsServerSystemRegistration.Reads"/> 完全一致，不是"这个系统碰过的所有组件"：
  /// <para>
  /// <c>Reads</c> = 本 tick 内由更早系统刚写、且本系统必须读到新值的组件。跨 tick 读旧值不算，
  /// 写进来会凭空造出一条数据边，改变层序。
  /// </para>
  /// <para>
  /// <c>Writes</c> = 本 tick 内产出、供更晚系统消费的组件。只写给自己看的内部状态不算。
  /// </para>
  /// <para>
  /// 队列是这一层最主要的数据流：`*QueueComponent` 由生产者写入、由消费者排空，两条记录必须成对。
  /// 逐系统的证据在 `docs/cr/CR-2026-11-26-segmented-barrier-p5-read-write-declarations.md`。
  /// </para>
  /// </remarks>
  public static readonly IReadOnlyDictionary<ComponentSystemType, (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)> DataFlow =
      new Dictionary<ComponentSystemType, (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)>
      {
          // ---- Preparation ----
          [ComponentSystemType.CommunicationIngressPreparation] = (
              [],
              [typeof(PlayerInputRequestQueueComponent)]),
          [ComponentSystemType.CommunicationSessionTick] = (
              [typeof(PlayerInputRequestQueueComponent)],
              [typeof(ChatMessageRequestQueueComponent)]),
          [ComponentSystemType.CombatProjectileSpawn] = (
              [typeof(ProjectileSpawnQueueComponent)],
              []),
          [ComponentSystemType.CombatProjectileTargetAcquisition] = (
              [],
              [typeof(ProjectileTargetComponent)]),
          [ComponentSystemType.CombatProjectileAiMovement] = (
              [typeof(ProjectileTargetComponent)],
              []),
          [ComponentSystemType.ProjectileItemUseSpawn] = (
              [typeof(PlayerItemUseFactQueueComponent)],
              [typeof(EmissionQueueComponent)]),
          [ComponentSystemType.CombatProjectileEmissionDrain] = (
              [typeof(EmissionQueueComponent)],
              [typeof(ProjectileSpawnQueueComponent)]),

          // ---- Simulation ----
          [ComponentSystemType.PlayerInputApply] = (
              [typeof(PlayerInputRequestQueueComponent)],
              []),
          [ComponentSystemType.LifeAttributeSynchronization] = (
              [typeof(AttributeSetComponent)],
              [typeof(LifeComponent)]),
          [ComponentSystemType.CombatPhysicsContactCapture] = (
              [typeof(LocationComponent), typeof(VelocityComponent)],
              [typeof(PhysicsContactQueueComponent)]),
          [ComponentSystemType.CombatProjectileTileResolution] = (
              [typeof(TileContactQueueComponent)],
              []),
          [ComponentSystemType.CombatProjectileLifetime] = (
              [],
              [typeof(ProjectileTerminationQueueComponent)]),
          [ComponentSystemType.CombatProjectileDamageRequest] = (
              [typeof(PhysicsContactQueueComponent)],
              [typeof(CombatAttackIntentQueueComponent)]),
          // 世界时钟与液体推进不读写任何组件：本 tick 没有可声明的数据流。
          [ComponentSystemType.WorldTick] = (
              [],
              []),
          [ComponentSystemType.ItemTick] = (
              [],
              [typeof(InventoryPickupRequestQueueComponent)]),
          [ComponentSystemType.InventoryPickupRequest] = (
              [typeof(InventoryPickupRequestQueueComponent)],
              []),
          [ComponentSystemType.EntitySpawn] = (
              [],
              [typeof(EntitySpawnFactQueueComponent)]),
          [ComponentSystemType.WorldTileEntityRequest] = (
              [typeof(WorldTileEntityRequestQueueComponent)],
              [typeof(WorldTileEntityResultQueueComponent)]),
          [ComponentSystemType.PlayerItemUse] = (
              [typeof(PlayerItemUseRequestQueueComponent)],
              [typeof(PlayerItemUseFactQueueComponent)]),
          [ComponentSystemType.ChatDomain] = (
              [typeof(ChatMessageRequestQueueComponent)],
              [typeof(ChatBroadcastQueueComponent)]),
          [ComponentSystemType.NpcAiIntent] = (
              [],
              [typeof(NpcBehaviorStateComponent)]),
          [ComponentSystemType.NpcMovementIntent] = (
              [typeof(NpcBehaviorStateComponent)],
              []),
          [ComponentSystemType.GravityTick] = (
              [],
              [typeof(GravityStateComponent)]),
          [ComponentSystemType.AttributeTick] = (
              [],
              [typeof(AttributeSetComponent)]),
          [ComponentSystemType.BuffApply] = (
              [typeof(AttributeSetComponent)],
              []),
          [ComponentSystemType.BuffTick] = (
              [],
              [typeof(AttributeSetComponent)]),
          [ComponentSystemType.StatusEffectBehavior] = (
              [typeof(AttributeSetComponent)],
              [typeof(BuffListComponent)]),
          [ComponentSystemType.StatusEffectPeriodic] = (
              [typeof(BuffListComponent)],
              [typeof(LifeRestoreRequestQueueComponent)]),
          [ComponentSystemType.CooldownTick] = (
              [typeof(CooldownComponent)],
              [typeof(CooldownComponent)]),
          [ComponentSystemType.MovementIntentOwner] = (
              [],
              [typeof(MovementIntent)]),
          [ComponentSystemType.SpatialSimulation] = (
              [typeof(MovementIntent), typeof(GravityStateComponent)],
              [typeof(LocationComponent), typeof(VelocityComponent), typeof(TileContactQueueComponent)]),

          // ---- Commit ----
          [ComponentSystemType.ItemRequestCommit] = (
              [typeof(ItemRequestQueueComponent)],
              []),
          [ComponentSystemType.CommunicationSessionCommit] = (
              [typeof(ChatBroadcastQueueComponent)],
              []),
          [ComponentSystemType.CombatImmunityWindow] = (
              [typeof(ImmunityWindowComponent)],
              [typeof(ImmunityWindowComponent)]),
          [ComponentSystemType.CombatAttackerImmunity] = (
              [typeof(AttackerImmunityComponent)],
              [typeof(AttackerImmunityComponent)]),
          [ComponentSystemType.CombatAttackRequest] = (
              [typeof(CombatAttackIntentQueueComponent)],
              [typeof(CombatDamageRequestQueueComponent)]),
          [ComponentSystemType.CombatDamageRequest] = (
              [typeof(CombatDamageRequestQueueComponent)],
              [typeof(CombatDamageResultQueueComponent)]),
          [ComponentSystemType.CombatProjectileDamageResult] = (
              [typeof(CombatDamageResultQueueComponent)],
              []),
          [ComponentSystemType.CombatNpcResult] = (
              [typeof(CombatDamageResultQueueComponent)],
              []),
          [ComponentSystemType.CombatPlayerResult] = (
              [typeof(CombatDamageResultQueueComponent)],
              [typeof(LifeComponent)]),
          [ComponentSystemType.CombatPlayerDeathRespawn] = (
              [typeof(LifeComponent)],
              []),
          [ComponentSystemType.CombatLifeRestore] = (
              [typeof(LifeRestoreRequestQueueComponent)],
              [typeof(LifeComponent)]),
          [ComponentSystemType.CombatProjectileTermination] = (
              [typeof(ProjectileTerminationQueueComponent)],
              []),
          [ComponentSystemType.NpcNetworkIdentity] = (
              [],
              [typeof(NpcNetworkIdentityComponent)]),
          [ComponentSystemType.WorldInteractionCommit] = (
              [typeof(WorldInteractionRequestComponent)],
              [typeof(WorldInteractionResultComponent)]),

          // ---- Projection（屏障之后）----
          [ComponentSystemType.NetworkNpcProjection] = (
              [],
              []),
          [ComponentSystemType.ChatNetworkProjection] = (
              [typeof(ChatBroadcastQueueComponent)],
              []),
          [ComponentSystemType.NetworkWorldProjection] = (
              [],
              []),
          [ComponentSystemType.CommunicationOutboundProjection] = (
              [],
              []),
      };

  /// <summary>The four segments in run order.</summary>
  public static readonly IReadOnlyList<IReadOnlyList<ComponentSystemType>> Segments =
      Array.AsReadOnly<IReadOnlyList<ComponentSystemType>>([Preparation, Simulation, Commit, Projection]);

  /// <summary>Gets how many segments the production tick runs.</summary>
  public const int SegmentCount = 4;

  /// <summary>Gets the number of segments that run before the barrier.</summary>
  public const int BarrierAfterSegmentIndex = 3;

  /// <summary>Gets the flat execution order: every segment, in order.</summary>
  public static IReadOnlyList<ComponentSystemType> Declared { get; } = Flatten();

  /// <summary>Gets the expected number of production registrations.</summary>
  public const int Count = 49;

  /// <summary>
  /// Proves that the server's effective schedule is exactly <see cref="Declared"/>.
  /// </summary>
  /// <remarks>
  /// The input is the server's own ordered registrations, not the composition root's list: the
  /// composition root writes registrations in mixed order, so only the planned schedule is a
  /// comparable sequence.
  /// </remarks>
  /// <exception cref="InvalidOperationException">
  /// The count or the position of one key differs from the declared table.
  /// </exception>
  public static void Validate(IReadOnlyList<EcsServerSystemRegistration> orderedRegistrations)
  {
    ArgumentNullException.ThrowIfNull(orderedRegistrations);
    List<string> mismatches = [];
    int shared = Math.Min(orderedRegistrations.Count, Declared.Count);
    for (int index = 0; index < shared; index++)
    {
      ComponentSystemType key = orderedRegistrations[index].Key;
      if (key != Declared[index])
      {
        mismatches.Add($"position {index}: declared {Declared[index]}, built {key}.");
      }
    }

    if (orderedRegistrations.Count != Declared.Count)
    {
      mismatches.Add(
          $"the declared table has {Declared.Count} entries but {orderedRegistrations.Count} " +
          "systems were registered.");
    }

    if (mismatches.Count != 0)
    {
      throw new InvalidOperationException(
          "The production registration order no longer matches EcsServerRegistrationOrder.Declared; " +
          "update the table only together with an execution-order change: " +
          string.Join(" | ", mismatches));
    }
  }

  /// <summary>
  /// Proves that <see cref="DataFlow"/> covers every production registration and that no call site
  /// repeats a read or write declaration.
  /// </summary>
  /// <remarks>
  /// The table is the single source for the scheduling input. Two places that can disagree are two
  /// places that will disagree, so a call site that still passes `reads:` / `writes:` fails on
  /// startup instead of silently letting one of the two win.
  /// </remarks>
  /// <exception cref="InvalidOperationException">A registration and the table disagree.</exception>
  public static void ValidateDataFlow(IReadOnlyList<EcsServerSystemRegistration> registrations)
  {
    ArgumentNullException.ThrowIfNull(registrations);
    List<string> mismatches = [];
    foreach (EcsServerSystemRegistration registration in registrations)
    {
      if (!DataFlow.TryGetValue(registration.Key, out (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes) declared))
      {
        mismatches.Add($"'{registration.Key}' has no DataFlow entry.");
        continue;
      }

      if (registration.Reads.Count != 0 || registration.Writes.Count != 0)
      {
        mismatches.Add(
            $"'{registration.Key}' still carries inline reads/writes; the table is the " +
            "single source, so the call site must not repeat it.");
      }
    }

    if (mismatches.Count != 0)
    {
      throw new InvalidOperationException(
          "The read and write declarations on the registrations disagree with " +
          "EcsServerRegistrationOrder.DataFlow; keep one of them: " +
          string.Join(" | ", mismatches));
    }
  }

  private static IReadOnlyList<ComponentSystemType> Flatten()
  {
    List<ComponentSystemType> keys = new(Count);
    foreach (IReadOnlyList<ComponentSystemType> segment in Segments)
    {
      keys.AddRange(segment);
    }

    return keys.AsReadOnly();
  }
}
