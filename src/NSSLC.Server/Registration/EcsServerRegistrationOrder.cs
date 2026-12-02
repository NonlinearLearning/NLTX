using System;
using System.Collections.Generic;
using Terraria.Network;
using Terraria.Unshared.Chat;
using Terraria.Unshared.EntitySpawn;
using Terraria.Unshared.World;
using Terraria.Share.Ai;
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
/// project can build the real 47 systems (they need a loaded world, a listening socket and content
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
  /// <summary>The 5 systems that run first, before anything else in the tick.</summary>
  /// <remarks>
  /// 段内顺序即执行序，所以这两条队列必须按生产→消费排列：<c>EmissionDrain</c> 写
  /// <c>EntitySpawnQueueComponent</c>，<c>EntitySpawnRequest</c> 读它，生成排空排在发射排空之前
  /// 会让请求停在队列里、在下一次入队时被 <c>BeginTick</c> 清掉。这条与
  /// <see cref="DataFlow" /> 的 Edge 方向一致，不再各自表述一套顺序。
  /// </remarks>
  public static readonly IReadOnlyList<ComponentSystemType> Preparation =
      Array.AsReadOnly(
      [
          ComponentSystemType.CommunicationIngressPreparation,
          ComponentSystemType.CommunicationSessionTick,
          ComponentSystemType.ItemUseEmission,
          ComponentSystemType.EmissionDrain,
          ComponentSystemType.EntitySpawnRequest,
      ]);

  /// <summary>The 26 simulation systems.</summary>
  public static readonly IReadOnlyList<ComponentSystemType> Simulation =
      Array.AsReadOnly(
      [
          ComponentSystemType.PlayerInputApply,
          ComponentSystemType.WorldInputApply,
          ComponentSystemType.ItemInputApply,
          ComponentSystemType.LifeAttributeSynchronization,
          ComponentSystemType.PhysicsContactCapture,
          ComponentSystemType.PhysicsTileResponse,
          ComponentSystemType.EntityLifetime,
          ComponentSystemType.PhysicsEntityResponse,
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
          ComponentSystemType.PhysicsContactReceipt,
          ComponentSystemType.CombatNpcResult,
          ComponentSystemType.CombatPlayerResult,
          ComponentSystemType.CombatPlayerDeathRespawn,
          ComponentSystemType.CombatLifeRestore,
          ComponentSystemType.EntityTermination,
          ComponentSystemType.NpcNetworkIdentity,
          ComponentSystemType.WorldInteractionCommit,
      ]);

  /// <summary>The 5 systems that run after the barrier and may read what it created.</summary>
  public static readonly IReadOnlyList<ComponentSystemType> Projection =
      Array.AsReadOnly(
      [
          ComponentSystemType.NetworkNpcProjection,
          ComponentSystemType.ChatNetworkProjection,
          ComponentSystemType.PlayerInputProjection,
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
          // 准备节点只冻结本轮候选上界并排好候选项，不再直接写任何域队列；
          // 域队列的写入发生在会话节点 Evaluate → Accept 之后。
          [ComponentSystemType.CommunicationIngressPreparation] = (
              [],
              [typeof(CommunicationIngressCandidateBufferComponent)]),
          [ComponentSystemType.CommunicationSessionTick] = (
              [typeof(CommunicationIngressCandidateBufferComponent)],
              [
                  typeof(PlayerInputRequestQueueComponent),
                  typeof(WorldInputRequestQueueComponent),
                  typeof(ChatMessageRequestQueueComponent)
              ]),
          [ComponentSystemType.EntitySpawnRequest] = (
              [typeof(EntitySpawnQueueComponent)],
              []),
          // 排空的是上一 tick 入队的事实：PlayerItemUse 在 Simulation 段，本系统在 Preparation 段。
          // 队列无 tick 过滤，所以这是刻意的跨 tick 读，不能声明成同 tick Read。
          [ComponentSystemType.ItemUseEmission] = (
              [],
              [typeof(EmissionQueueComponent)]),
          [ComponentSystemType.EmissionDrain] = (
              [typeof(EmissionQueueComponent)],
              [typeof(EntitySpawnQueueComponent)]),

          // ---- Simulation ----
          // 应用玩家输入的同时记下提交事实：投影与回执只读事实，不读原始请求。
          [ComponentSystemType.PlayerInputApply] = (
              [typeof(PlayerInputRequestQueueComponent)],
              [typeof(PlayerInputCommitFactQueueComponent)]),
          // 外部队列由通信协调层写入、本节点排空：同 tick 的读写必须成对声明，
          // 否则依赖地块的碰撞/世界/空间步会读到旧地块。
          [ComponentSystemType.WorldInputApply] = (
              [typeof(WorldInputRequestQueueComponent)],
              []),
          // 物品外部输入在 ItemTick 取快照之前提交；距离判断读本批已提交的玩家位置。
          [ComponentSystemType.ItemInputApply] = (
              [typeof(ItemInputRequestQueueComponent), typeof(PlayerInputCommitFactQueueComponent)],
              []),
          // 容量同步在段首，AttributeTick/BuffTick 在其后推进；同步读的是上一 tick 推进后的容量。
          [ComponentSystemType.LifeAttributeSynchronization] = (
              [],
              [typeof(LifeComponent)]),
          // 接触捕获在段前段，位置求解在段末；捕获只读上一 tick 求解后的位置与碰撞体，
          // 不读速度——速度只喂给运动求解。
          [ComponentSystemType.PhysicsContactCapture] = (
              [],
              [typeof(PhysicsContactQueueComponent)]),
          // SpatialSimulation 的 BeginCapture 会清空队列；本轮排空的是上一 tick 捕获的瓦片接触。
          [ComponentSystemType.PhysicsTileResponse] = (
              [],
              []),
          [ComponentSystemType.EntityLifetime] = (
              [typeof(LifetimeStateComponent)],
              [typeof(EntityTerminationQueueComponent)]),
          [ComponentSystemType.PhysicsEntityResponse] = (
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
          // 移动分派读行为身份键，不读 Phase 反推身份。身份组件只在实体创建时写入，
          // 本 tick 没有生产者，因此这条读声明不产生数据边，只保持与系统查询一致。
          [ComponentSystemType.NpcMovementIntent] = (
              [typeof(NpcBehaviorStateComponent), typeof(AiBehaviorSelectionComponent)],
              []),
          [ComponentSystemType.GravityTick] = (
              [],
              [typeof(GravityStateComponent)]),
          [ComponentSystemType.AttributeTick] = (
              [],
              [typeof(AttributeSetComponent)]),
          // 准入读属性集；BuffTick 在其后推进/移除 Buff 贡献，所以这是上一 tick 的结果。
          [ComponentSystemType.BuffApply] = (
              [],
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
          [ComponentSystemType.PhysicsContactReceipt] = (
              [typeof(CombatDamageResultQueueComponent)],
              []),
          [ComponentSystemType.CombatNpcResult] = (
              [typeof(CombatDamageResultQueueComponent)],
              []),
          [ComponentSystemType.CombatPlayerResult] = (
              [typeof(CombatDamageResultQueueComponent)],
              [typeof(LifeComponent)]),
          // 死亡结算读 Life；CombatLifeRestore 紧随其后回血，复活回血必须在死亡结算之后。
          [ComponentSystemType.CombatPlayerDeathRespawn] = (
              [],
              []),
          [ComponentSystemType.CombatLifeRestore] = (
              [typeof(LifeRestoreRequestQueueComponent)],
              [typeof(LifeComponent)]),
          [ComponentSystemType.EntityTermination] = (
              [typeof(EntityTerminationQueueComponent)],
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
          [ComponentSystemType.PlayerInputProjection] = (
              [typeof(PlayerInputCommitFactQueueComponent)],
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
  public const int Count = 50;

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