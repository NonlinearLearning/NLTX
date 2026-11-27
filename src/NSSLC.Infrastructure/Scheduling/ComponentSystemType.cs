using System;

namespace Terraria.Share.Entities;

/// <summary>
/// Stable identity of one server ECS system registration.
/// </summary>
/// <remarks>
/// The name is <c>ComponentSystemType</c>, not <c>ComponentType</c>: <c>Arch.Core.ComponentType</c>
/// already means "the handle Arch assigns to one component when an entity is created", and this type
/// means the opposite thing - which system runs when. Two names one word apart would collide in the
/// very namespace this enum lives in, so the longer name is the one that survives.
/// </remarks>
/// <remarks>
/// The enum is the only valid registration key. There is no string entry point: a key cannot be
/// spelled, parsed or synthesised as text anywhere in the scheduling path, so a key that is not a
/// member of this enum does not exist.
/// <para>
/// Members are grouped by domain and numbered in declaration order. The number is a diagnostic
/// device only: it is never used to order anything. Ordering lives in the composition root, which
/// registers systems in the order they run; the numeric value carries no sequence meaning.
/// </para>
/// <para>
/// The <c>&lt;summary&gt;</c> text on each member carries the dotted runtime name the server printed
/// before this type existed. Diagnostics now print the member name; the dotted text stays as a
/// reading aid only and is never parsed.
/// </para>
/// </remarks>
public enum ComponentSystemType : byte
{
  // ---- Communication ----
  /// <summary><c>communication.ingress.preparation</c></summary>
  CommunicationIngressPreparation = 0,
  /// <summary><c>communication.session.tick</c></summary>
  CommunicationSessionTick = 1,
  /// <summary><c>communication.session.commit</c></summary>
  CommunicationSessionCommit = 2,
  /// <summary><c>communication.outbound.projection</c></summary>
  CommunicationOutboundProjection = 3,

  // ---- Combat ----
  /// <summary><c>combat.projectile.spawn</c></summary>
  CombatProjectileSpawn = 4,
  /// <summary><c>combat.projectile.emission-drain</c></summary>
  CombatProjectileEmissionDrain = 5,
  /// <summary><c>combat.projectile.target-acquisition</c></summary>
  CombatProjectileTargetAcquisition = 6,
  /// <summary><c>combat.projectile.ai-movement</c></summary>
  CombatProjectileAiMovement = 7,
  /// <summary><c>combat.physics.contact-capture</c></summary>
  CombatPhysicsContactCapture = 8,
  /// <summary><c>combat.projectile.lifetime</c></summary>
  CombatProjectileLifetime = 9,
  /// <summary><c>combat.projectile.damage-request</c></summary>
  CombatProjectileDamageRequest = 10,
  /// <summary><c>combat.projectile.tile-resolution</c></summary>
  CombatProjectileTileResolution = 11,
  /// <summary><c>combat.immunity-window</c></summary>
  CombatImmunityWindow = 12,
  /// <summary><c>combat.attacker-immunity</c></summary>
  CombatAttackerImmunity = 13,
  /// <summary><c>combat.attack-request</c></summary>
  CombatAttackRequest = 14,
  /// <summary><c>combat.damage-request</c></summary>
  CombatDamageRequest = 15,
  /// <summary><c>combat.projectile.damage-result</c></summary>
  CombatProjectileDamageResult = 16,
  /// <summary><c>combat.npc.result</c></summary>
  CombatNpcResult = 17,
  /// <summary><c>combat.player.result</c></summary>
  CombatPlayerResult = 18,
  /// <summary><c>combat.player.death-respawn</c></summary>
  CombatPlayerDeathRespawn = 19,
  /// <summary><c>combat.life-restore</c></summary>
  CombatLifeRestore = 20,
  /// <summary><c>combat.projectile.termination</c></summary>
  CombatProjectileTermination = 21,
  /// <summary><c>combat.life-attribute-synchronization</c></summary>
  LifeAttributeSynchronization = 22,
  /// <summary><c>combat.projectile.item-use-spawn</c></summary>
  ProjectileItemUseSpawn = 23,

  // ---- Player ----
  /// <summary><c>player.input.apply</c></summary>
  PlayerInputApply = 24,
  /// <summary><c>player.item-use</c></summary>
  PlayerItemUse = 25,

  // ---- Network And Chat ----
  /// <summary><c>network.npc.projection</c></summary>
  NetworkNpcProjection = 26,
  /// <summary><c>chat.network.projection</c></summary>
  ChatNetworkProjection = 27,
  /// <summary><c>network.world.projection</c></summary>
  NetworkWorldProjection = 28,
  /// <summary><c>npc.network.identity</c></summary>
  NpcNetworkIdentity = 29,
  /// <summary><c>chat.domain</c></summary>
  ChatDomain = 30,

  // ---- World ----
  /// <summary><c>world.item-request.commit</c></summary>
  ItemRequestCommit = 31,
  /// <summary><c>world.tick</c></summary>
  WorldTick = 32,
  /// <summary><c>world.item.tick</c></summary>
  ItemTick = 33,
  /// <summary><c>inventory.pickup.request</c></summary>
  InventoryPickupRequest = 34,
  /// <summary><c>entity.spawn</c></summary>
  EntitySpawn = 35,
  /// <summary><c>world.tile-entity.request</c></summary>
  WorldTileEntityRequest = 36,
  /// <summary><c>world.interaction.commit</c></summary>
  WorldInteractionCommit = 37,

  // ---- Attributes And Status Effects ----
  /// <summary><c>attributes.tick</c></summary>
  AttributeTick = 38,
  /// <summary><c>buffs.tick</c></summary>
  BuffTick = 39,
  /// <summary><c>buffs.apply</c></summary>
  BuffApply = 40,
  /// <summary><c>buffs.behavior</c></summary>
  StatusEffectBehavior = 41,
  /// <summary><c>buffs.periodic</c></summary>
  StatusEffectPeriodic = 42,
  /// <summary><c>cooldowns.tick</c></summary>
  CooldownTick = 43,

  // ---- Movement ----
  /// <summary><c>movement.gravity.tick</c></summary>
  GravityTick = 44,
  /// <summary><c>movement.intent.apply</c></summary>
  MovementIntentOwner = 45,
  /// <summary><c>movement.spatial.simulation</c></summary>
  SpatialSimulation = 46,

  // ---- Npc ----
  /// <summary><c>npc.ai.intent</c></summary>
  NpcAiIntent = 47,

  /// <summary><c>npc.movement.intent</c></summary>
  NpcMovementIntent = 49,
}
