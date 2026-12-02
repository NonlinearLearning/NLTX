using System;
using System.Collections.Generic;
using System.Linq;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Share.Entities;
using Terraria.Network;
using Terraria.Unshared.Chat;
using Terraria.Unshared.EntitySpawn;
using Terraria.Unshared.World;
using Terraria.Share.Ai;
using Terraria.Share.Attributes;
using Terraria.Share.Combat;
using Terraria.Share.Emission;
using Terraria.Share.Inventory;
using Terraria.Share.Items;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Player;
using Terraria.Share.Relationships;
using Terraria.Unshared.Npc;
using Terraria.Unshared.Player;
using Terraria.Unshared.Projectiles;

namespace Terraria.Server;

/// <summary>
/// Composition-root registration for the scheduling component catalog and collaboration graph.
/// The ids are explicit and append-only; this table is independent from Arch runtime type handles
/// and from the ComponentSystemType enum values.
/// </summary>
internal static class SchedulingRuntimeCatalog
{
  private static readonly (Type Type, string Name, ComponentStorageKind Storage, ComponentOwner Owner)[] Components =
  [
      (typeof(AttackerImmunityComponent), nameof(AttackerImmunityComponent), ComponentStorageKind.EntityValue, new("combat")),
      (typeof(AttributeSetComponent), nameof(AttributeSetComponent), ComponentStorageKind.EntityValue, new("attributes")),
      (typeof(BuffListComponent), nameof(BuffListComponent), ComponentStorageKind.EntityValue, new("buff")),
      (typeof(ChatBroadcastQueueComponent), nameof(ChatBroadcastQueueComponent), ComponentStorageKind.RequestValue, new("chat")),
      (typeof(ChatMessageRequestQueueComponent), nameof(ChatMessageRequestQueueComponent), ComponentStorageKind.RequestValue, new("chat")),
      (typeof(CombatAttackIntentQueueComponent), nameof(CombatAttackIntentQueueComponent), ComponentStorageKind.RequestValue, new("combat")),
      (typeof(CombatDamageRequestQueueComponent), nameof(CombatDamageRequestQueueComponent), ComponentStorageKind.RequestValue, new("combat")),
      (typeof(CombatDamageResultQueueComponent), nameof(CombatDamageResultQueueComponent), ComponentStorageKind.ResultValue, new("combat")),
      (typeof(CooldownComponent), nameof(CooldownComponent), ComponentStorageKind.EntityValue, new("cooldown")),
      (typeof(EmissionQueueComponent), nameof(EmissionQueueComponent), ComponentStorageKind.RequestValue, new("emission")),
      (typeof(EntitySpawnFactQueueComponent), nameof(EntitySpawnFactQueueComponent), ComponentStorageKind.ResultValue, new("entity-spawn")),
      (typeof(GravityStateComponent), nameof(GravityStateComponent), ComponentStorageKind.EntityValue, new("movement")),
      (typeof(ImmunityWindowComponent), nameof(ImmunityWindowComponent), ComponentStorageKind.EntityValue, new("combat")),
      (typeof(InventoryPickupRequestQueueComponent), nameof(InventoryPickupRequestQueueComponent), ComponentStorageKind.RequestValue, new("inventory")),
      (typeof(ItemRequestQueueComponent), nameof(ItemRequestQueueComponent), ComponentStorageKind.RequestValue, new("item")),
      (typeof(LifeComponent), nameof(LifeComponent), ComponentStorageKind.EntityValue, new("combat")),
      (typeof(LifeRestoreRequestQueueComponent), nameof(LifeRestoreRequestQueueComponent), ComponentStorageKind.RequestValue, new("combat")),
      (typeof(LocationComponent), nameof(LocationComponent), ComponentStorageKind.EntityValue, new("movement")),
      (typeof(MovementIntent), nameof(MovementIntent), ComponentStorageKind.EntityValue, new("movement")),
      (typeof(NpcBehaviorStateComponent), nameof(NpcBehaviorStateComponent), ComponentStorageKind.EntityValue, new("npc-ai")),
      (typeof(NpcNetworkIdentityComponent), nameof(NpcNetworkIdentityComponent), ComponentStorageKind.EntityValue, new("npc-network")),
      (typeof(PhysicsContactQueueComponent), nameof(PhysicsContactQueueComponent), ComponentStorageKind.ResultValue, new("physics")),
      (typeof(PlayerInputRequestQueueComponent), nameof(PlayerInputRequestQueueComponent), ComponentStorageKind.RequestValue, new("player")),
      (typeof(PlayerItemUseFactQueueComponent), nameof(PlayerItemUseFactQueueComponent), ComponentStorageKind.ResultValue, new("player")),
      (typeof(PlayerItemUseRequestQueueComponent), nameof(PlayerItemUseRequestQueueComponent), ComponentStorageKind.RequestValue, new("player")),
      (typeof(EntitySpawnQueueComponent), nameof(EntitySpawnQueueComponent), ComponentStorageKind.RequestValue, new("entity-spawn")),
      (typeof(EntityTerminationQueueComponent), nameof(EntityTerminationQueueComponent), ComponentStorageKind.RequestValue, new("entity")),
      (typeof(LifetimeStateComponent), nameof(LifetimeStateComponent), ComponentStorageKind.EntityValue, new("entity")),
      (typeof(EntityLifecycleStateComponent), nameof(EntityLifecycleStateComponent), ComponentStorageKind.EntityValue, new("entity")),
      (typeof(InteractionBudgetComponent), nameof(InteractionBudgetComponent), ComponentStorageKind.EntityValue, new("physics")),
      (typeof(TileContactQueueComponent), nameof(TileContactQueueComponent), ComponentStorageKind.ResultValue, new("physics")),
      (typeof(VelocityComponent), nameof(VelocityComponent), ComponentStorageKind.EntityValue, new("movement")),
      (typeof(WorldInteractionRequestComponent), nameof(WorldInteractionRequestComponent), ComponentStorageKind.RequestValue, new("world")),
      (typeof(WorldInteractionResultComponent), nameof(WorldInteractionResultComponent), ComponentStorageKind.ResultValue, new("world")),
      (typeof(WorldTileEntityRequestQueueComponent), nameof(WorldTileEntityRequestQueueComponent), ComponentStorageKind.RequestValue, new("world")),
      (typeof(WorldTileEntityResultQueueComponent), nameof(WorldTileEntityResultQueueComponent), ComponentStorageKind.ResultValue, new("world")),
      // 2026-12-01 入站网关批次：新增键只能追加。目录编号是调度运行时的组件身份，
      // 插到中间会把 MovementRuntimeAccess 之类按编号钉住的端口整体挤偏。
      (typeof(CommunicationIngressCandidateBufferComponent), nameof(CommunicationIngressCandidateBufferComponent), ComponentStorageKind.RequestValue, new("communication")),
      (typeof(ItemInputRequestQueueComponent), nameof(ItemInputRequestQueueComponent), ComponentStorageKind.RequestValue, new("item")),
      (typeof(PlayerInputCommitFactQueueComponent), nameof(PlayerInputCommitFactQueueComponent), ComponentStorageKind.ResultValue, new("player")),
      (typeof(WorldInputRequestQueueComponent), nameof(WorldInputRequestQueueComponent), ComponentStorageKind.RequestValue, new("world")),
      (typeof(WorldDropFactQueueComponent), nameof(WorldDropFactQueueComponent), ComponentStorageKind.ResultValue, new("world")),
      (typeof(AiBehaviorSelectionComponent), nameof(AiBehaviorSelectionComponent),
          ComponentStorageKind.EntityValue, new("npc-ai")),
  ];

  internal static ComponentCatalog CreateComponentCatalog()
  {
    ComponentCatalog catalog = new();
    for (int index = 0; index < Components.Length; index++)
    {
      (Type type, string name, ComponentStorageKind storage, ComponentOwner owner) = Components[index];
      catalog.Register(
          new ComponentId(index),
          type,
          name,
          schemaVersion: 1,
          storage,
          owner,
          RuntimeAccessCapability.ReadWrite);
    }

    // MovementRuntimeAccess 是按编号钉住的端口（MovementIntentId = 18）。目录只能追加，
    // 一旦有人在中间插入条目，编号整体前移，运行期会报"节点没有 RuntimeWrite 声明"。
    // 这条断言把契约放在启动时，而不是留到第一个 tick。
    if (IdOf(catalog, typeof(MovementIntent)) != Terraria.Share.Movement.MovementRuntimeAccess.MovementIntentId)
    {
      throw new InvalidOperationException(
          $"The production component catalog gives MovementIntent id " +
          $"{IdOf(catalog, typeof(MovementIntent)).Value}, but MovementRuntimeAccess pins " +
          $"{Terraria.Share.Movement.MovementRuntimeAccess.MovementIntentId.Value}. " +
          "Component ids are append-only: add new entries at the end of the catalog.");
    }

    catalog.Seal();
    return catalog;
  }

  internal static ComponentId IdOf(ComponentCatalog catalog, Type type)
  {
    return catalog.TryGetByRuntimeType(type, out ComponentDescriptor? descriptor)
        ? descriptor.Id
        : throw new InvalidOperationException($"Scheduling component '{type}' is not catalogued.");
  }

  internal static StaticDAG CompileStaticGraph(
      ComponentCatalog catalog,
      IReadOnlyList<EcsServerSystemRegistration> registrations)
  {
    CollaborationGroupManifest manifest = CreateProductionManifest(catalog, registrations);
    return StaticDAG.Compile(catalog, [manifest]);
  }

  internal static DynamicPlan CreateProductionPlan(
      ComponentCatalog catalog,
      IReadOnlyList<EcsServerSystemRegistration> registrations)
  {
    StaticDAG graph = CompileStaticGraph(catalog, registrations);
    return DynamicPlan.Select(graph, [new CollaborationGroupId("server.tick")]);
  }

  private static CollaborationGroupManifest CreateProductionManifest(
      ComponentCatalog catalog,
      IReadOnlyList<EcsServerSystemRegistration> registrations)
  {
    CollaborationGroupId groupId = new("server.tick");
    List<NodeId> nodes = [];
    List<DagEdge<NodeId>> edges = [];
    Dictionary<NodeId, IReadOnlyList<ComponentId>> freshReads = [];
    Dictionary<NodeId, IReadOnlyList<ComponentId>> producedWrites = [];
    Dictionary<NodeId, IReadOnlyList<ComponentId>> runtimeReads = [];
    Dictionary<NodeId, IReadOnlyList<ComponentId>> runtimeWrites = [];
    List<ComponentId> components = [];
    Dictionary<ComponentSystemType, EcsServerSystemRegistration> registrationsByKey =
        registrations.ToDictionary(static registration => registration.Key);

    foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
    {
      NodeId node = new(key.ToString());
      nodes.Add(node);
      if (!registrationsByKey.TryGetValue(key, out EcsServerSystemRegistration? registration))
      {
        throw new InvalidOperationException(
            $"Scheduling manifest cannot bind unregistered node '{key}'.");
      }
      if (EcsServerRegistrationOrder.DataFlow.TryGetValue(key, out var flow))
      {
        IReadOnlyList<ComponentId> reads = flow.Reads.Select(type => IdOf(catalog, type)).ToArray();
        IReadOnlyList<ComponentId> writes = flow.Writes.Select(type => IdOf(catalog, type)).ToArray();
        freshReads[node] = reads;
        producedWrites[node] = writes;
        components.AddRange(reads);
        components.AddRange(writes);
      }

      IReadOnlyList<ComponentId> declaredRuntimeReads = registration.RuntimeReads.ToArray();
      IReadOnlyList<ComponentId> declaredRuntimeWrites = registration.RuntimeWrites.ToArray();
      if (declaredRuntimeReads.Count > 0)
      {
        runtimeReads[node] = declaredRuntimeReads;
        components.AddRange(declaredRuntimeReads);
      }

      if (declaredRuntimeWrites.Count > 0)
      {
        runtimeWrites[node] = declaredRuntimeWrites;
        components.AddRange(declaredRuntimeWrites);
      }
    }

    for (int index = 1; index < nodes.Count; index++)
    {
      edges.Add(new DagEdge<NodeId>(nodes[index - 1], nodes[index]));
    }

    return new CollaborationGroupManifest(
        groupId,
        version: 1,
        components.Distinct().OrderBy(static id => id.Value).ToArray(),
        nodes,
        edges,
        [],
        freshReads,
        producedWrites,
        runtimeReads,
        runtimeWrites);
  }
}
