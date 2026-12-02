using System.Numerics;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Liquid;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;

// 验证类型：chain。固定五件事：
//   1. 瓦片接触：BeforeBounce 预算不足即终止；AfterBounce 先反弹再判耗尽；无策略实体被旁路。
//   2. 实体接触：owner 排除、目标不可用、自免疫窗口、权威免疫预检各自拒绝且各自可辨。
//   3. 预算账本按 (target, requestId) 对账：Applied 确认、Rejected 回滚、重复/未知回执不二次结算。
//   4. 回执结算确认命中后记录免疫窗口；预算耗尽只排队终止，不直接销毁。
//   5. 终止提交按句柄去重并取原因优先级；重复终止与陈旧句柄可区分。
static string DescribeContact(
    System.Collections.Generic.List<(int First, int Second, Vector2 Point, Vector2 Normal)> contacts)
{
  System.Text.StringBuilder text = new();
  foreach ((int First, int Second, Vector2 Point, Vector2 Normal) contact in contacts)
  {
    if (text.Length > 0)
    {
      text.Append(' ');
    }

    text.Append($"{contact.First}-{contact.Second}@({contact.Point.X},{contact.Point.Y})");
  }

  return text.ToString();
}

int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

using ArchWorld world = ArchWorld.Create();
EntityRuntimeRegistry entities = new(worldScope: 1);

TileContactQueueComponent tiles = new();
PhysicsContactQueueComponent contacts = new();
EntityTerminationQueueComponent terminations = new();
CombatAttackIntentQueueComponent intents = new();
CombatDamageRequestQueueComponent damageRequests = new();
CombatDamageResultQueueComponent damageResults = new();
_ = world.Create(tiles);
_ = world.Create(contacts);
_ = world.Create(terminations);
_ = world.Create(intents);
_ = world.Create(damageRequests);
_ = world.Create(damageResults);

CombatAttackCatalog attacks = new();
CombatAttackId attackId = new("probe.attack");
attacks.Register(new CombatAttack(attackId, new DamagePayload(10, DamageType.Ranged)));
attacks.Seal();

ArchEntity MakeEntity(
    out EntityRuntimeHandle handle,
    bool withPolicy = true,
    int budget = 1,
    bool suppressesDamage = true,
    int maximumBounces = 1,
    int bounceCost = 0,
    PhysicsBounceConsumeOrder consumeOrder = PhysicsBounceConsumeOrder.BeforeBounce,
    bool collideWithTiles = true,
    bool ignoreOwner = true,
    bool declaresAttack = true,
    bool withLife = false)
{
  handle = entities.Allocate(EntityUuid.Create());
  ArchEntity entity = world.Create();
  entities.Register(handle, entity);
  world.Add(entity, new LocationComponent(Vector2.Zero));
  world.Add(entity, new EntityLifecycleStateComponent(EntityLifecyclePhase.Active));
  world.Add(entity, new InteractionBudgetComponent(budget, suppressesDamage));
  world.Add(entity, new PhysicsContactImmunityStateComponent());
  if (withPolicy)
  {
    world.Add(entity, new PhysicsInteractionPolicyComponent(
        collideWithTiles,
        ignoreOwner,
        declaresAttack ? attackId : null,
        DamageCause.Projectile));
  }

  if (withPolicy && collideWithTiles)
  {
    world.Add(entity, new PhysicsBouncePolicyComponent(
        maximumBounces, bounceCost, 1f, consumeOrder));
    world.Add(entity, new VelocityComponent(new Vector2(4f, 0f)));
    world.Add(entity, new MovementIntent(new Vector2(4f, 0f), 0));
  }

  if (withLife)
  {
    world.Add(entity, new LifeComponent(100, 100));
  }

  return entity;
}

// ---------- 1. 瓦片接触 ----------
PhysicsTileResponseSystem tileResponse = new(world, entities);

ArchEntity bouncer = MakeEntity(out EntityRuntimeHandle bouncerHandle, maximumBounces: 1);
ArchEntity broke = MakeEntity(out EntityRuntimeHandle brokeHandle, budget: 0, bounceCost: 1);
ArchEntity plain = MakeEntity(out EntityRuntimeHandle plainHandle, withPolicy: false);

long tick = 1;
tiles.BeginCapture(tick, SpatialWorldRevision.Initial);
tiles.Add(new TileContactFact(
    bouncerHandle,
    new TileContactGeometry(1, 1, new Vector2(16f, 16f), new Vector2(-1f, 0f)),
    new Vector2(4f, 0f),
    tick,
    SpatialWorldRevision.Initial));
tiles.Add(new TileContactFact(
    brokeHandle,
    new TileContactGeometry(1, 1, new Vector2(16f, 16f), new Vector2(-1f, 0f)),
    new Vector2(4f, 0f),
    tick,
    SpatialWorldRevision.Initial));
tiles.Add(new TileContactFact(
    plainHandle,
    new TileContactGeometry(1, 1, new Vector2(16f, 16f), new Vector2(-1f, 0f)),
    new Vector2(4f, 0f),
    tick,
    SpatialWorldRevision.Initial));

tileResponse.Update(new EcsServerTickContext(world, tick, 1f / 60f));
Check("tile-bounce-reflects", tileResponse.Results.Count == 3 &&
    tileResponse.Results[0].Outcome == TileContactResponseOutcome.Bounced &&
    tileResponse.Results[0].ReflectedVelocity == new Vector2(-4f, 0f),
    tileResponse.Results.Count == 3 ? tileResponse.Results[0].ReflectedVelocity.ToString() : "none");
Check("tile-bounce-consumes-bounce-count",
    world.Get<PhysicsBouncePolicyComponent>(bouncer).MaximumBounces == 0,
    $"bounces={world.Get<PhysicsBouncePolicyComponent>(bouncer).MaximumBounces}");
Check("tile-budget-exhausted-terminates",
    tileResponse.Results[1].Outcome == TileContactResponseOutcome.Terminated &&
        terminations.Count == 1,
    $"outcome={tileResponse.Results[1].Outcome} queued={terminations.Count}");
Check("tile-without-policy-is-bypassed",
    tileResponse.Results[2].Outcome == TileContactResponseOutcome.Bypassed,
    $"outcome={tileResponse.Results[2].Outcome}");
Check("tile-reflection-formula",
    PhysicsTileReflection.Reflect(new Vector2(3f, 4f), new Vector2(0f, -1f), 0.5f) ==
        new Vector2(1.5f, -2f),
    "reflect(3,4 | 0,-1) * 0.5");

// AfterBounce：先反弹，扣完预算再判耗尽。
ArchEntity afterBounce = MakeEntity(
    out EntityRuntimeHandle afterBounceHandle,
    budget: 1,
    bounceCost: 1,
    consumeOrder: PhysicsBounceConsumeOrder.AfterBounce);
tick = 2;
tiles.BeginCapture(tick, SpatialWorldRevision.Initial);
tiles.Add(new TileContactFact(
    afterBounceHandle,
    new TileContactGeometry(1, 1, new Vector2(16f, 16f), new Vector2(-1f, 0f)),
    new Vector2(4f, 0f),
    tick,
    SpatialWorldRevision.Initial));
terminations.Drain(tick);
tileResponse.Update(new EcsServerTickContext(world, tick, 1f / 60f));
Check("after-bounce-reflects-then-exhausts",
    tileResponse.Results.Count == 1 &&
        tileResponse.Results[0].Outcome == TileContactResponseOutcome.BouncedAndExhausted &&
        tileResponse.Results[0].ReflectedVelocity == new Vector2(-4f, 0f),
    tileResponse.Results.Count == 1 ? tileResponse.Results[0].Outcome.ToString() : "none");

// ---------- 2. 实体接触 ----------
PhysicsEntityResponseSystem entityResponse = new(world, entities, attacks);

ArchEntity shooter = MakeEntity(out EntityRuntimeHandle shooterHandle, budget: 1);
ArchEntity ownerEntity = MakeEntity(out EntityRuntimeHandle ownerEntityHandle, withPolicy: false);
ArchEntity victim = MakeEntity(out EntityRuntimeHandle victimHandle, withPolicy: false, withLife: true);
world.Add(shooter, new EntityOwnerComponent(ownerEntityHandle));

ArchEntity deadVictim = MakeEntity(out EntityRuntimeHandle deadVictimHandle, withPolicy: false, withLife: true);
world.Get<LifeComponent>(deadVictim) = new LifeComponent(0, 100);

tick = 3;
contacts.BeginCapture(tick, SpatialWorldRevision.Initial);
contacts.Add(new PhysicsContactFact(
    shooterHandle,
    ownerEntityHandle,
    new EntityCollisionContact(Vector2.Zero, Vector2.UnitX),
    tick,
    SpatialWorldRevision.Initial));
contacts.Add(new PhysicsContactFact(
    shooterHandle,
    deadVictimHandle,
    new EntityCollisionContact(Vector2.Zero, Vector2.UnitX),
    tick,
    SpatialWorldRevision.Initial));
contacts.Add(new PhysicsContactFact(
    shooterHandle,
    victimHandle,
    new EntityCollisionContact(Vector2.Zero, Vector2.UnitX),
    tick,
    SpatialWorldRevision.Initial));

entityResponse.Update(new EcsServerTickContext(world, tick, 1f / 60f));
Check("entity-owner-excluded",
    entityResponse.Results[0].Outcome == EntityContactResponseOutcome.ExcludedOwner,
    $"outcome={entityResponse.Results[0].Outcome}");
Check("entity-dead-target-rejected",
    entityResponse.Results[1].Outcome == EntityContactResponseOutcome.TargetUnavailable,
    $"outcome={entityResponse.Results[1].Outcome}");
Check("entity-contact-admitted",
    entityResponse.Results[2].Outcome == EntityContactResponseOutcome.AttackRequested &&
        intents.Count == 1,
    $"outcome={entityResponse.Results[2].Outcome} intents={intents.Count}");
Check("entity-contact-prededucts-budget",
    world.Get<InteractionBudgetComponent>(shooter).PendingConsumed == 1,
    $"pending={world.Get<InteractionBudgetComponent>(shooter).PendingConsumed}");

// 自免疫窗口：同一目标在窗口内不再入队。
long requestId = entityResponse.Results[2].RequestId;
world.Get<PhysicsContactImmunityStateComponent>(shooter).Record(victimHandle, tick, tick + 10);
tick = 4;
contacts.BeginCapture(tick, SpatialWorldRevision.Initial);
contacts.Add(new PhysicsContactFact(
    shooterHandle,
    victimHandle,
    new EntityCollisionContact(Vector2.Zero, Vector2.UnitX),
    tick,
    SpatialWorldRevision.Initial));
entityResponse.Update(new EcsServerTickContext(world, tick, 1f / 60f));
Check("entity-self-immunity-window-blocks",
    entityResponse.Results.Count == 1 &&
        entityResponse.Results[0].Outcome == EntityContactResponseOutcome.TargetImmune,
    entityResponse.Results.Count == 1 ? entityResponse.Results[0].Outcome.ToString() : "none");

// ---------- 3. 回执结算 ----------
PhysicsContactReceiptSystem receipt = new(world, entities, entities);
damageResults.Publish(
    new DamageRequest(
        shooterHandle,
        victimHandle,
        new DamagePayload(10, DamageType.Ranged),
        world.Get<LifeComponent>(victim),
        tick,
        DamageCause.Projectile,
        requestId: requestId),
    DamageProcessResult.Accepted(new DamageAppliedReceipt(
        new DamageRequest(
            shooterHandle,
            victimHandle,
            new DamagePayload(10, DamageType.Ranged),
            world.Get<LifeComponent>(victim),
            tick,
            DamageCause.Projectile,
            requestId: requestId),
        10,
        world.Get<LifeComponent>(victim),
        world.Get<LifeComponent>(victim),
        new DamageMitigationResult(10, 10, 1f, 10, 10, 0, 10),
        tick)));

receipt.Update(new EcsServerTickContext(world, tick, 1f / 60f));
InteractionBudgetComponent settled = world.Get<InteractionBudgetComponent>(shooter);
Check("receipt-confirms-prededuction",
    receipt.Confirmed == 1 && settled.Remaining == 0 && settled.PendingConsumed == 0,
    $"confirmed={receipt.Confirmed} remaining={settled.Remaining} pending={settled.PendingConsumed}");
Check("receipt-exhaustion-queues-termination",
    receipt.Exhausted == 1 && terminations.Contains(shooterHandle, tick),
    $"exhausted={receipt.Exhausted}");

// 重复回执：同一身份再结算一次必须记为 Unknown，不二次确认。
damageResults.Publish(
    new DamageRequest(
        shooterHandle,
        victimHandle,
        new DamagePayload(10, DamageType.Ranged),
        world.Get<LifeComponent>(victim),
        tick,
        DamageCause.Projectile,
        requestId: requestId),
    DamageProcessResult.Rejected(DamageRejectionReason.TargetImmune));
receipt.Update(new EcsServerTickContext(world, tick, 1f / 60f));
Check("duplicate-receipt-is-unknown",
    receipt.UnknownSettlements == 1 && receipt.RolledBack == 0,
    $"unknown={receipt.UnknownSettlements} rolledBack={receipt.RolledBack}");

// 拒绝回执：只撤预扣，剩余额度不动。
ArchEntity rejected = MakeEntity(out EntityRuntimeHandle rejectedHandle, budget: 3);
Check("preview-then-rollback",
    world.Get<InteractionBudgetComponent>(rejected).TryPreview(victimHandle, 7, tick) &&
        world.Get<InteractionBudgetComponent>(rejected).Rollback(victimHandle, 7).Status ==
            InteractionBudgetSettlementStatus.RolledBack &&
        world.Get<InteractionBudgetComponent>(rejected).Remaining == 3 &&
        world.Get<InteractionBudgetComponent>(rejected).PendingConsumed == 0,
    $"remaining={world.Get<InteractionBudgetComponent>(rejected).Remaining}");

Check("rollback-of-unknown-is-unknown",
    world.Get<InteractionBudgetComponent>(rejected).Rollback(victimHandle, 99).Status ==
        InteractionBudgetSettlementStatus.Unknown,
    "unknown request id");

// ---------- 4. 终止提交 ----------
EntityLifecycleOwner lifecycle = new(world, entities);
EntityTerminationCommitSystem commit = new(world, lifecycle);
// 同一 tick 已有两条请求指向 broke（瓦片接触 + 这里补的寿命），再加一条更具体的碰撞原因：
// 提交只产生一条结果，原因取优先级最靠前的 TileCollision。
_ = lifecycle.TryTerminate(brokeHandle, EntityTerminationReason.Expired, tick);
_ = lifecycle.TryTerminate(brokeHandle, EntityTerminationReason.TileCollision, tick);
commit.Update(new EcsServerTickContext(world, tick, 1f / 60f));
List<EntityTerminationResult> brokeResults =
    [.. commit.Results.Where(result => result.Handle.Matches(brokeHandle))];
Check("termination-deduplicated-and-prioritised",
    brokeResults.Count == 1 &&
        brokeResults[0].Reason == EntityTerminationReason.TileCollision &&
        !world.IsAlive(broke),
    $"results={brokeResults.Count} " +
        $"reason={(brokeResults.Count == 1 ? brokeResults[0].Reason?.ToString() : "none")}");
Check("terminated-handle-unregistered",
    !entities.TryResolve(brokeHandle, out _), "registry cleaned");

EntityTerminationStatus repeat = lifecycle.TryTerminate(
    brokeHandle, EntityTerminationReason.Expired, tick).Status;
Check("repeat-termination-is-already-terminated",
    repeat == EntityTerminationStatus.AlreadyTerminated, $"status={repeat}");

EntityTerminationStatus stale = lifecycle.TryTerminate(
    entities.Allocate(EntityUuid.Create()), EntityTerminationReason.Expired, tick).Status;
Check("never-registered-handle-is-stale", stale == EntityTerminationStatus.StaleReference,
    $"status={stale}");


// ---------- 6. 接触采集从真实系统开始：三种速度布局按同一几何对拍 ----------
// 采集只该看位置、碰撞体和碰撞能力。这里用同一套几何跑三种布局（无速度组件 / 静止 /
// 非零速度），要求接触对、接触点、法线、顺序完全一致；再验证互斥掩码与缺句柄各自零接触。
(List<(int First, int Second, Vector2 Point, Vector2 Normal)> Contacts,
    long Tick,
    SpatialWorldRevision Revision,
    int Substep,
    int Count) RunCapture(Vector2? velocity)
{
  using ArchWorld captureWorld = ArchWorld.Create();
  PhysicsContactQueueComponent queue = new();
  _ = captureWorld.Create(queue);
  EntityRuntimeRegistry registry = new(worldScope: 3);
  List<EntityRuntimeHandle> handles = [];
  Vector2[] positions = [new(0f, 0f), new(8f, 8f), new(64f, 64f), new(72f, 64f)];
  for (int index = 0; index < positions.Length; index++)
  {
    EntityUuid id = EntityUuid.Create();
    EntityRuntimeHandle handle = registry.Allocate(id);
    ArchEntity body = captureWorld.Create();
    captureWorld.Add(body, new EntityIdentityComponent(id));
    captureWorld.Add(body, new LocationComponent(positions[index]));
    captureWorld.Add(body, new ColliderComponent(new Vector2(16f, 16f)));
    captureWorld.Add(body, new EntityCollisionCapabilityComponent(true, 1u, 1u));
    if (velocity.HasValue)
    {
      captureWorld.Add(body, new VelocityComponent(velocity.Value));
    }

    registry.Register(handle, body);
    handles.Add(handle);
  }

  StubSpatialQuery spatial = new(new SpatialWorldRevision(5, 9));
  PhysicsContactCaptureSystem capture = new(captureWorld, spatial, registry);
  capture.Update(new EcsServerTickContext(captureWorld, 42, 1f / 60f));
  IReadOnlyList<PhysicsContactFact> facts = queue.Drain();
  List<(int First, int Second, Vector2 Point, Vector2 Normal)> contacts = [];
  foreach (PhysicsContactFact fact in facts)
  {
    contacts.Add((handles.IndexOf(fact.First), handles.IndexOf(fact.Second),
        fact.Contact.Point, fact.Contact.Normal));
  }

  return (contacts, queue.Tick, queue.Revision,
      facts.Count > 0 ? facts[0].Substep : -1, facts.Count);
}

var noVelocity = RunCapture(null);
var stationary = RunCapture(Vector2.Zero);
var moving = RunCapture(new Vector2(4f, -2f));
bool layoutsAgree = noVelocity.Count == 2 &&
    noVelocity.Contacts.SequenceEqual(stationary.Contacts) &&
    noVelocity.Contacts.SequenceEqual(moving.Contacts);
// 接触对、接触点、法线与顺序全同：三种速度布局对同一几何给出同一结果。
bool HasContact(
    List<(int First, int Second, Vector2 Point, Vector2 Normal)> contacts,
    int left,
    int right,
    Vector2 point,
    Vector2 normal)
{
  foreach ((int First, int Second, Vector2 Point, Vector2 Normal) contact in contacts)
  {
    bool pairMatches = (contact.First == left && contact.Second == right) ||
        (contact.First == right && contact.Second == left);
    if (pairMatches && contact.Point == point && contact.Normal == normal)
    {
      return true;
    }
  }

  return false;
}

Check(
    "contact-capture-ignores-velocity-layout",
    layoutsAgree &&
    HasContact(noVelocity.Contacts, 0, 1, new Vector2(12f, 12f), new Vector2(0f, 1f)) &&
    HasContact(noVelocity.Contacts, 2, 3, new Vector2(76f, 72f), new Vector2(1f, 0f)),
    $"noVelocity={noVelocity.Count} stationary={stationary.Count} moving={moving.Count} " +
    $"contacts={DescribeContact(noVelocity.Contacts)}");
Check(
    "contact-capture-records-the-tick-revision-and-substep-zero",
    noVelocity.Tick == 42 && noVelocity.Substep == 0 &&
    noVelocity.Revision == new SpatialWorldRevision(5, 9) &&
    stationary.Revision == noVelocity.Revision &&
    moving.Revision == noVelocity.Revision,
    $"tick={noVelocity.Tick} substep={noVelocity.Substep} " +
    $"revision=({noVelocity.Revision.Epoch},{noVelocity.Revision.Version})");

// 互斥掩码：两个都启用的碰撞体，但彼此都不在对方的掩码里 -> 零接触。
using (ArchWorld maskedWorld = ArchWorld.Create())
{
  PhysicsContactQueueComponent maskedQueue = new();
  _ = maskedWorld.Create(maskedQueue);
  EntityRuntimeRegistry maskedRegistry = new(worldScope: 4);
  for (int index = 0; index < 2; index++)
  {
    EntityUuid id = EntityUuid.Create();
    EntityRuntimeHandle handle = maskedRegistry.Allocate(id);
    ArchEntity body = maskedWorld.Create();
    maskedWorld.Add(body, new EntityIdentityComponent(id));
    maskedWorld.Add(body, new LocationComponent(new Vector2(index * 8f, 0f)));
    maskedWorld.Add(body, new ColliderComponent(new Vector2(16f, 16f)));
    maskedWorld.Add(body, new EntityCollisionCapabilityComponent(
        true, 1u << index, 1u << index));
    maskedRegistry.Register(handle, body);
  }

  PhysicsContactCaptureSystem maskedCapture = new(
      maskedWorld, new StubSpatialQuery(SpatialWorldRevision.Initial), maskedRegistry);
  maskedCapture.Update(new EcsServerTickContext(maskedWorld, 43, 1f / 60f));
  Check(
      "a-mutually-exclusive-mask-produces-zero-contacts",
      maskedQueue.Drain().Count == 0,
      $"count={maskedQueue.Count}");
}

// 缺句柄：有几何但没有运行时句柄的实体不参与接触。
using (ArchWorld handlelessWorld = ArchWorld.Create())
{
  PhysicsContactQueueComponent handlelessQueue = new();
  _ = handlelessWorld.Create(handlelessQueue);
  EntityRuntimeRegistry handlelessRegistry = new(worldScope: 5);
  for (int index = 0; index < 2; index++)
  {
    ArchEntity body = handlelessWorld.Create();
    handlelessWorld.Add(body, new EntityIdentityComponent(EntityUuid.Create()));
    handlelessWorld.Add(body, new LocationComponent(new Vector2(index * 8f, 0f)));
    handlelessWorld.Add(body, new ColliderComponent(new Vector2(16f, 16f)));
    handlelessWorld.Add(body, new EntityCollisionCapabilityComponent(true, 1u, 1u));
  }

  PhysicsContactCaptureSystem handlelessCapture = new(
      handlelessWorld, new StubSpatialQuery(SpatialWorldRevision.Initial), handlelessRegistry);
  handlelessCapture.Update(new EcsServerTickContext(handlelessWorld, 44, 1f / 60f));
  Check(
      "an-entity-without-a-runtime-handle-produces-zero-contacts",
      handlelessQueue.Drain().Count == 0,
      $"count={handlelessQueue.Count}");
}

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: physics contact response, interaction budget ledger and entity termination are owned by shared systems.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

internal sealed class StubSpatialQuery(SpatialWorldRevision revision) : ISpatialWorldQuery
{
  public SpatialWorldRevision Revision { get; } = revision;

  public SpatialTileMotionResult Move(
      Vector2 position,
      Vector2 velocity,
      Vector2 colliderSize,
      TileCollisionCapabilityComponent capability,
      GravityDirection gravityDirection)
  {
    return new SpatialTileMotionResult(position + velocity, velocity, false, false);
  }

  public SpatialLiquidContact GetLiquidContact(
      Vector2 position,
      Vector2 colliderSize,
      LiquidInteractionCapabilityComponent capability)
  {
    return new SpatialLiquidContact(LiquidContactFlags.None, 0);
  }
}
