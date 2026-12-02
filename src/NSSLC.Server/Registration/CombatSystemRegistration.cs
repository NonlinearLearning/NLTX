using System;
using System.Collections.Generic;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Unshared.Npc;
using Terraria.Share.Physics;
using Terraria.Unshared.Player;
using Terraria.Share.Relationships;
using Terraria.Share.Movement;
using Terraria.Scheduling;

namespace Terraria.Server;

/// <summary>Creates the explicit local Tick registration for shared hostile damage Combat.</summary>
/// <remarks>
/// Assembly wiring belongs to the server host, not to the component library: the library publishes
/// systems, the host decides which of them run and in what order.
/// <para>
/// 接触响应、预算结算与终止提交都走共享 owner；本表里带 <c>Projectile</c> 字样的注册键是
/// 历史键名（计划 B6 才改名），它们背后的实现已经与内容族无关。
/// </para>
/// </remarks>
public static class CombatSystemRegistration
{
  public static IReadOnlyList<EcsServerSystemRegistration> Create(
      ArchWorld world,
      IEntityRuntimeResolver resolver,
      IEntityRuntimeHandleResolver handleResolver,
      PhysicsContactCaptureSystem physicsContacts,
      EntityLifecycleOwner lifecycle,
      EntitySpawnOwner entitySpawnOwner,
      PhysicsTileResponseSystem tileResponse,
      PhysicsEntityResponseSystem entityResponse,
      PhysicsContactReceiptSystem receipt,
      CombatAttackCatalog attackDefinitions,
      IEnumerable<ComponentSystemType>? attributeDependencyKeys = null)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(resolver);
    ArgumentNullException.ThrowIfNull(handleResolver);
    ArgumentNullException.ThrowIfNull(physicsContacts);
    ArgumentNullException.ThrowIfNull(lifecycle);
    ArgumentNullException.ThrowIfNull(entitySpawnOwner);
    ArgumentNullException.ThrowIfNull(tileResponse);
    ArgumentNullException.ThrowIfNull(entityResponse);
    ArgumentNullException.ThrowIfNull(receipt);
    ArgumentNullException.ThrowIfNull(attackDefinitions);

    if (!lifecycle.SharesRuntimeRegistryWith(resolver, handleResolver))
    {
      throw new ArgumentException(
          "Combat sources and the entity lifecycle owner must share one world-scoped registry.");
    }

    return Array.AsReadOnly(new EcsServerSystemRegistration[]
    {
      // 生成接缝放在 Preparation：结构创建提交到当前 tick 的 Commit barrier，
      // 新实体从下一个 Simulation tick 起由空间协调系统驱动。生成 owner 是共享的：
      // 它只认实体定义 id 与实例级输入，不认识任何内容族。
      new EcsServerSystemRegistration(
          ComponentSystemType.EntitySpawnRequest,
          new EntitySpawnRequestSystem(world, entitySpawnOwner),
          structurallyWrites: true),
      new EcsServerSystemRegistration(
          ComponentSystemType.PhysicsContactCapture,
          physicsContacts),
      new EcsServerSystemRegistration(
          ComponentSystemType.PhysicsTileResponse,
          tileResponse,
          reason: "Tile contacts are drained after the spatial step that produces them.",
          runtimeWrites: [MovementRuntimeAccess.MovementIntentId]),
      // 寿命推进归实体生命周期：内容只提供初始 tick 数，到期原因由共享枚举表达。
      new EcsServerSystemRegistration(
          ComponentSystemType.EntityLifetime,
          new EntityLifetimeTickSystem(world, handleResolver),
          reason: "Entity lifetime advances before contacts are resolved, so expiry and hits share one tick."),
      new EcsServerSystemRegistration(
          ComponentSystemType.PhysicsEntityResponse,
          entityResponse,
          reason: attributeDependencyKeys is null
              ? "Entity contacts publish attack intents for the Combat owner."
              : "Entity contacts must observe same-tick inventory attributes."),
      // 无敌窗口的到期归零必须排在本阶段最前：归零只清理过期戳，不参与「是否被挡」的判断，
      // 所以早跑晚跑都不会让窗口多生效一个 tick；排最前是为了让同帧的读取看到规范状态。
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatImmunityWindow,
          new ImmunityWindowExpirySystem(world)),
      // 攻击者分槽的稀疏表没有上限保护，Prune 必须每 tick 无条件跑，不能等消费者触发。
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatAttackerImmunity,
          new AttackerImmunityExpirySystem(world)),
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatAttackRequest,
          new CombatAttackRequestSystem(world, attackDefinitions, resolver),
          reason: "Attack requests run after the immunity-window state has been normalised."),
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatDamageRequest,
          new CombatDamageRequestSystem(world, resolver),
          reason: "Damage requests consume attack requests produced earlier in Commit."),
      // 回执结算归物理预算：按 (target, requestId) 对账，重复/过期/未知回执各自可辨。
      new EcsServerSystemRegistration(
          ComponentSystemType.PhysicsContactReceipt,
          receipt,
          reason: "Damage results settle the physics interaction ledger by request identity."),
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatNpcResult,
          new NpcCombatResultSystem(world, handleResolver)),
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatPlayerResult,
          new PlayerCombatResultSystem(world, handleResolver)),
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatPlayerDeathRespawn,
          new PlayerDeathRespawnSystem(world, handleResolver),
          reason: "Death and respawn observe the player combat result for this tick.",
          structurallyWrites: true),
      // 必须紧跟死亡/复活系统：本帧到期的复活要在同一帧恢复满血。
      new EcsServerSystemRegistration(
          ComponentSystemType.CombatLifeRestore,
          new LifeRestoreRequestSystem(world, resolver),
          reason: "Expired respawn requests restore health after death and respawn resolution."),
      // 终止提交归实体生命周期：去重、原因优先级、句柄历史与结构销毁都在这条路径上。
      new EcsServerSystemRegistration(
          ComponentSystemType.EntityTermination,
          new EntityTerminationCommitSystem(world, lifecycle),
          reason: "Entity termination consumes damage, lifetime and tile terminal facts.",
          structurallyWrites: true)
    });
  }
}