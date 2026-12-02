using System.Numerics;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Emission;
using Terraria.Share.Entities;
using Terraria.Share.Items;
using Terraria.Share.Liquid;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Player;
using Terraria.Share.Relationships;
using Terraria.Unshared.Projectiles;

// Projectile verification after Projectile AI removal.
// The fixed behavior is content initial velocity -> shared Spatial simulation. Projectile AI,
// target acquisition, homing state and per-tick movement intent are intentionally absent.
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

ProjectileRecipe Recipe(
    string id,
    int extraUpdates = 0,
    int lifetimeTicks = 120,
    Vector2 initialVelocity = default,
    bool gravityEnabled = false,
    int maximumHits = 1,
    ProjectileBounceSection? bounce = null)
{
  List<IProjectileSection> sections =
  [
      new ProjectileBasicsSection(
          extraUpdates,
          lifetimeTicks,
          collideWithTiles: true,
          ignoreOwner: true,
          colliderWidth: 8f,
          colliderHeight: 8f,
          attackDefinitionId: new CombatAttackId("probe.attack"),
          damageType: DamageType.Ranged,
          baseDamage: 5,
          initialVelocity: initialVelocity),
      new ProjectileGravitySection(
          gravityEnabled,
          strength: gravityEnabled ? 0.25f : 0f,
          maximumFallSpeed: gravityEnabled ? 8f : 0f),
      new ProjectileLiquidSection(
          enabled: true,
          LiquidContactFlags.Water | LiquidContactFlags.Lava),
      new ProjectilePenetrationSection(maximumHits)
  ];
  if (bounce is not null)
  {
    sections.Add(bounce);
  }

  return new ProjectileRecipe(new ProjectileId(id), sections);
}

using ArchWorld world = ArchWorld.Create();
EntityRuntimeRegistry entities = new(worldScope: 1);
ProjectileCatalog catalog = new();
ProjectileId definitionId = new("probe.arrow");
catalog.Register(Recipe("probe.arrow", initialVelocity: new Vector2(6f, -3f)));
catalog.Seal();

// --- 配方只读性、液体前置能力、共享解析端口与原始碰撞尺寸 ---
ProjectileRecipe arrowRecipe = catalog.Get(definitionId);
IProjectileSection firstSection = arrowRecipe.Sections[0];

// Sections 必须是只读视图：既不能强转成数组替换元素，也不能经 IList 写回。
bool sectionsAreArray = arrowRecipe.Sections is IProjectileSection[];
bool elementReplacementRejected = true;
try
{
  IList<IProjectileSection> writable = (IList<IProjectileSection>)arrowRecipe.Sections;
  if (!writable.IsReadOnly)
  {
    writable[0] = writable[0];
    elementReplacementRejected = false;
  }
}
catch (NotSupportedException)
{
  elementReplacementRejected = true;
}

Check(
    "recipe-sections-not-a-writable-array",
    !sectionsAreArray && elementReplacementRejected &&
        ReferenceEquals(arrowRecipe.Sections[0], firstSection),
    $"type={arrowRecipe.Sections.GetType().Name} rejected={elementReplacementRejected}");

// 编目仍是实体定义的唯一解析入口：内容 id → 定义 id，定义 id → 组合。
bool compositionResolved =
    catalog.TryResolve(arrowRecipe.EntityId, out EntityDefinition resolvedComposition);
Check(
    "catalog-resolves-paired-composition-by-entity-id",
    compositionResolved && ReferenceEquals(resolvedComposition, arrowRecipe.Composition),
    compositionResolved ? "same-instance" : "missing");
bool contentResolved = catalog.TryResolve("probe.arrow", out EntityId resolvedEntityId);
Check(
    "catalog-resolves-content-id-to-entity-id",
    contentResolved && resolvedEntityId == arrowRecipe.EntityId,
    resolvedEntityId.Value ?? "missing");

// 直接构造而缺少液体交互能力时，必须在组合阶段失败，而不是让空间协调器静默跳过实体。
string missingLiquidMessage = "none";
bool missingLiquidRejected = false;
try
{
  _ = new ProjectileRecipe(
      new ProjectileId("probe.no-liquid"),
      [
          new ProjectileBasicsSection(
              0, 60, collideWithTiles: true, ignoreOwner: true,
              colliderWidth: 8f, colliderHeight: 8f,
              attackDefinitionId: new CombatAttackId("probe.attack"),
              damageType: DamageType.Ranged, baseDamage: 1),
          new ProjectileGravitySection(enabled: false, strength: 0f, maximumFallSpeed: 0f),
      ]);
}
catch (InvalidOperationException exception)
{
  missingLiquidRejected = exception.Message.Contains(
      nameof(LiquidInteractionCapabilityComponent), StringComparison.Ordinal);
  missingLiquidMessage = exception.Message;
}

Check("composition-requires-liquid-capability", missingLiquidRejected, missingLiquidMessage);

// 关闭液体的内容保留能力组件但不挂接触状态；能力的液体类别取自 section 自身。
ProjectileRecipe dryRecipe = new(
    new ProjectileId("probe.dry"),
    [
        new ProjectileBasicsSection(
            0, 60, collideWithTiles: true, ignoreOwner: true,
            colliderWidth: 8f, colliderHeight: 8f,
            attackDefinitionId: new CombatAttackId("probe.attack"),
            damageType: DamageType.Ranged, baseDamage: 1),
        new ProjectileGravitySection(enabled: false, strength: 0f, maximumFallSpeed: 0f),
        new ProjectileLiquidSection(enabled: false, LiquidContactFlags.None),
    ]);
Check(
    "disabled-liquid-keeps-capability-without-contact",
    dryRecipe.Composition.Provides(typeof(LiquidInteractionCapabilityComponent)) &&
        !dryRecipe.Composition.Provides(typeof(LiquidContactComponent)),
    "capability only");

EntityComponentSet arrowComponents = arrowRecipe.Composition.CreateComponents();
LiquidInteractionCapabilityComponent arrowLiquid =
    arrowComponents.Get<LiquidInteractionCapabilityComponent>();
Check(
    "enabled-liquid-flags-come-from-section",
    arrowLiquid.Enabled &&
        arrowLiquid.AffectedLiquids == (LiquidContactFlags.Water | LiquidContactFlags.Lava) &&
        arrowComponents.Contains<LiquidContactComponent>(),
    $"enabled={arrowLiquid.Enabled} flags={arrowLiquid.AffectedLiquids}");

// 碰撞体保留内容声明的原始小数尺寸，不做取整派生。
ProjectileRecipe fractionalRecipe = new(
    new ProjectileId("probe.fractional"),
    [
        new ProjectileBasicsSection(
            0, 30, collideWithTiles: true, ignoreOwner: true,
            colliderWidth: 7.5f, colliderHeight: 9.25f,
            attackDefinitionId: new CombatAttackId("probe.attack"),
            damageType: DamageType.Magic, baseDamage: 2),
        new ProjectileGravitySection(enabled: false, strength: 0f, maximumFallSpeed: 0f),
        new ProjectileLiquidSection(enabled: true, LiquidContactFlags.Water),
    ]);
ColliderComponent fractionalCollider =
    fractionalRecipe.Composition.CreateComponents().Get<ColliderComponent>();
Check(
    "collider-keeps-fractional-content-size",
    fractionalCollider.Size == new Vector2(7.5f, 9.25f),
    fractionalCollider.Size.ToString());

// 生成归共享 owner：投射物域只提供"内容 id → 实体定义 id"的只读解析。
EntitySpawnOwner spawnOwner = new(world, catalog, entities);
// 终止归共享生命周期 owner：去重、原因优先级、句柄历史与结构销毁都在那里。
EntityLifecycleOwner lifecycle = new(world, entities);
EntityRuntimeHandle ownerHandle = entities.Allocate(EntityUuid.Create());
ArchEntity owner = world.Create();
entities.Register(ownerHandle, owner);

EntitySpawnResult spawned = spawnOwner.TrySpawn(new EntitySpawnRequest(
    catalog.Get(definitionId).EntityId,
    ownerHandle,
    new EntitySourceMetadataComponent("probe", "source-1"),
    origin: new Vector2(100f, 200f),
    faction: Faction.Hostile,
    tick: 0));

Check("spawn-applied", spawned.Succeeded && world.IsAlive(spawned.Entity), $"status={spawned.Status}");
if (!spawned.Succeeded)
{
  return 1;
}

ArchEntity projectile = spawned.Entity;
Check("has-location", world.Has<LocationComponent>(projectile), "LocationComponent");
Check("has-velocity", world.Has<VelocityComponent>(projectile), "VelocityComponent");
Check("has-grounding", world.Has<GroundingComponent>(projectile), "GroundingComponent");
Check(
    "has-spatial-capabilities",
    world.Has<MovementCapabilityComponent>(projectile) &&
        world.Has<GravityCapabilityComponent>(projectile) &&
        world.Has<GravityStateComponent>(projectile) &&
        world.Has<TileCollisionCapabilityComponent>(projectile) &&
        world.Has<LiquidInteractionCapabilityComponent>(projectile) &&
        world.Has<SubstepCapabilityComponent>(projectile),
    "shared spatial composition");
Check("projectile-has-no-ai-movement-intent", !world.Has<MovementIntent>(projectile), "passive velocity path");
Check(
    "initial-velocity-preserved",
    world.Get<VelocityComponent>(projectile).LinearVelocity == new Vector2(6f, -3f),
    world.Get<VelocityComponent>(projectile).LinearVelocity.ToString());

ProbeSpatialWorld spatialWorld = new();
SpatialSimulationCoordinatorSystem spatial = new(world, spatialWorld);
Vector2 before = world.Get<LocationComponent>(projectile).Coordinates;
spatial.Update(new EcsServerTickContext(world, 1, 0.5f));
Vector2 after = world.Get<LocationComponent>(projectile).Coordinates;
Check("passive-spatial-motion", after == before + new Vector2(3f, -1.5f), $"before={before} after={after}");
Check("spatial-world-was-used", spatialWorld.MoveCount == 1, $"moves={spatialWorld.MoveCount}");

ProjectileCatalog fastCatalog = new();
ProjectileId fastId = new("probe.fast");
fastCatalog.Register(Recipe("probe.fast", extraUpdates: 1, initialVelocity: new Vector2(4f, 0f)));
fastCatalog.Seal();
EntitySpawnOwner fastSpawnOwner = new(world, fastCatalog, entities);
EntitySpawnResult fast = fastSpawnOwner.TrySpawn(new EntitySpawnRequest(
    fastCatalog.Get(fastId).EntityId,
    ownerHandle,
    new EntitySourceMetadataComponent("probe", "fast-1"),
    origin: Vector2.Zero,
    faction: Faction.Hostile,
    tick: 1));
Check(
    "extra-updates-assembly",
    fast.Succeeded && world.Get<SubstepCapabilityComponent>(fast.Entity).Count == 2,
    fast.Succeeded ? $"substeps={world.Get<SubstepCapabilityComponent>(fast.Entity).Count}" : fast.Status.ToString());

EntitySpawnQueueComponent queue = new();
world.Create(queue);
world.Create(new EntityTerminationQueueComponent());
queue.Enqueue(new EntitySpawnRequest(
    catalog.Get(definitionId).EntityId,
    ownerHandle,
    new EntitySourceMetadataComponent("probe", "queued-1"),
    origin: new Vector2(10f, 20f),
    faction: Faction.Hostile,
    tick: 7));
EntitySpawnRequestSystem spawnSystem = new(world, spawnOwner);
spawnSystem.Update(new EcsServerTickContext(world, 7, 1f / 60f));
Check("spawn-queue-drained", queue.Count == 0 && spawnSystem.Results.Count == 1, $"queue={queue.Count} results={spawnSystem.Results.Count}");
Check("spawn-queue-result-applied", spawnSystem.Results.Count == 1 && spawnSystem.Results[0].Succeeded,
    spawnSystem.Results.Count == 1 ? spawnSystem.Results[0].Status.ToString() : "none");

// 未知定义与失效归属各自有结果，且不会留下实体。
EntitySpawnResult unknownDefinition = spawnOwner.TrySpawn(new EntitySpawnRequest(
    new EntityId("probe.missing"),
    ownerHandle,
    new EntitySourceMetadataComponent("probe", "missing-1"),
    origin: Vector2.Zero,
    faction: Faction.Hostile,
    tick: 7));
Check("spawn-definition-unknown", unknownDefinition.Status == EntitySpawnStatus.DefinitionUnknown,
    $"status={unknownDefinition.Status}");

EntitySpawnResult unknownOwner = spawnOwner.TrySpawn(new EntitySpawnRequest(
    catalog.Get(definitionId).EntityId,
    entities.Allocate(EntityUuid.Create()),
    new EntitySourceMetadataComponent("probe", "orphan-1"),
    origin: Vector2.Zero,
    faction: Faction.Hostile,
    tick: 7));
Check("spawn-owner-unavailable", unknownOwner.Status == EntitySpawnStatus.OwnerUnavailable,
    $"status={unknownOwner.Status}");

// deferred 创建：快照在 barrier 之后才成为实体，discard 时句柄必须回滚干净。
int handlesBeforeDeferred = entities.Count;
EntityRuntimeHandle deferredHandle;
EntityRuntimeHandle deferredOwner = entities.Allocate(EntityUuid.Create());
entities.Register(deferredOwner, world.Create());
using (EcsServerCommandBuffer discardBuffer = new())
{
  EntitySpawnResult deferred = spawnOwner.TrySpawn(
      new EntitySpawnRequest(
          catalog.Get(definitionId).EntityId,
          deferredOwner,
          new EntitySourceMetadataComponent("probe", "deferred-1"),
          origin: new Vector2(5f, 6f),
          faction: Faction.Hostile,
          tick: 7),
      discardBuffer);
  Check("spawn-deferred-ticket", deferred.IsDeferred && deferred.Creation is not null,
      $"status={deferred.Status}");
  // deferred 的句柄在 playback 之前不登记：实体还不存在，注册表不能先认账。
  Check(
      "spawn-deferred-handle-not-registered-before-playback",
      deferred.Handle.IsValid && !entities.TryResolve(deferred.Handle, out _) &&
          entities.Count == handlesBeforeDeferred + 1,
      $"handles={entities.Count}");
  deferredHandle = deferred.Handle;
}
Check(
    "spawn-deferred-discard-rolls-back-handle",
    !entities.TryResolve(deferredHandle, out _) && entities.Count == handlesBeforeDeferred + 1,
    $"handles={entities.Count}");

// deferred 创建在 playback 之后必须真的成为世界里的实体，并且实例级输入全部落地。
using (EcsServerCommandBuffer playbackBuffer = new())
{
  EntitySpawnResult deferred = spawnOwner.TrySpawn(
      new EntitySpawnRequest(
          catalog.Get(definitionId).EntityId,
          deferredOwner,
          new EntitySourceMetadataComponent("probe", "deferred-2"),
          origin: new Vector2(11f, 12f),
          faction: Faction.Friendly,
          tick: 7),
      playbackBuffer);
  playbackBuffer.Playback(world);
  ArchEntity playedBack = deferred.Creation!.Resolve();
  Check(
      "spawn-deferred-playback-creates-entity",
      deferred.Creation.IsCompleted && world.IsAlive(playedBack) &&
          entities.TryResolve(deferred.Handle, out ArchEntity resolved) && resolved == playedBack,
      $"completed={deferred.Creation.IsCompleted}");
  Check(
      "spawn-deferred-playback-applies-instancing",
      world.Get<EntityOwnerComponent>(playedBack).Owner == deferredOwner &&
          world.Get<EntityFactionComponent>(playedBack).Value == Faction.Friendly &&
          world.Get<LocationComponent>(playedBack).Coordinates == new Vector2(11f, 12f) &&
          world.Get<EntitySourceMetadataComponent>(playedBack).SourceId == "deferred-2",
      "owner/faction/location/source");
}

EntityTerminationStatus terminated = lifecycle.TryTerminate(
    spawned.Handle, EntityTerminationReason.Expired, tick: 8).Status;
Check("termination-request-accepted", terminated == EntityTerminationStatus.Applied, $"status={terminated}");

// 同一 tick 多来源请求终止时只销毁一次，且原因取优先级最靠前的那条。
_ = lifecycle.TryTerminate(spawned.Handle, EntityTerminationReason.HitLimitReached, tick: 8);
_ = lifecycle.TryTerminate(spawned.Handle, EntityTerminationReason.TileCollision, tick: 8);
EntityTerminationCommitSystem termination = new(world, lifecycle);
termination.Update(new EcsServerTickContext(world, 8, 1f / 60f));
Check("termination-committed", !world.IsAlive(projectile), "projectile destroyed");
Check(
    "termination-deduplicated-per-handle",
    termination.Results.Count == 1 && termination.Results[0].Succeeded,
    $"results={termination.Results.Count}");
Check(
    "termination-reason-priority-wins",
    termination.Results.Count == 1 &&
        termination.Results[0].Reason == EntityTerminationReason.TileCollision,
    termination.Results.Count == 1 ? termination.Results[0].Reason?.ToString() ?? "none" : "none");

// 已销毁句柄的重复终止记成 AlreadyTerminated，而不是陈旧引用。
EntityTerminationStatus repeat = lifecycle.TryTerminate(
    spawned.Handle, EntityTerminationReason.Expired, tick: 9).Status;
Check("termination-repeat-is-already-terminated", repeat == EntityTerminationStatus.AlreadyTerminated,
    $"status={repeat}");

// 寿命推进归共享生命周期：到期只排队，不直接销毁。
ArchEntity lifetimeProbe = spawnOwner.TrySpawn(new EntitySpawnRequest(
    catalog.Get(definitionId).EntityId,
    ownerHandle,
    new EntitySourceMetadataComponent("probe", "lifetime-1"),
    origin: Vector2.Zero,
    faction: Faction.Hostile,
    tick: 10)).Entity;
Check(
    "lifetime-assembled-from-content",
    world.Has<LifetimeStateComponent>(lifetimeProbe) &&
        world.Get<LifetimeStateComponent>(lifetimeProbe).RemainingTicks == 120,
    $"remaining={world.Get<LifetimeStateComponent>(lifetimeProbe).RemainingTicks}");
EntityLifetimeTickSystem lifetimeTick = new(world, entities);
lifetimeTick.Update(new EcsServerTickContext(world, 11, 1f / 60f));
Check("lifetime-not-expired-yet", lifetimeTick.ExpiredThisTick == 0, $"expired={lifetimeTick.ExpiredThisTick}");
world.Get<LifetimeStateComponent>(lifetimeProbe) = new LifetimeStateComponent(0);
lifetimeTick.Update(new EcsServerTickContext(world, 12, 1f / 60f));
Check("lifetime-expiry-queued", lifetimeTick.ExpiredThisTick == 1, $"expired={lifetimeTick.ExpiredThisTick}");
termination.Update(new EcsServerTickContext(world, 12, 1f / 60f));
Check("lifetime-expiry-committed", !world.IsAlive(lifetimeProbe), "expired entity destroyed");

// --- 端到端链路：物品使用事实 → 发射意图 → 通用生成请求 → 实体 ---
// 顺序是契约的一部分：EmissionDrain 写 EntitySpawnQueueComponent，EntitySpawnRequest 读它。
// 这里把两半都锁住——对序生成、反序落空——因为队列计数在两种顺序下都看起来正常。
world.Add(owner, new LocationComponent(new Vector2(100f, 200f)));
_ = world.Create(new PlayerItemUseFactQueueComponent());
_ = world.Create(new EmissionQueueComponent());
ItemUseCatalog itemUses = new();
itemUses.Register(new ItemUse(
    ItemId.CopperBow, UseTime: 25, UseAnimation: 25, AutoReuse: false, Channel: false,
    UseAmmo: ItemId.None, ConsumeAmmo: false, ManaCost: 0)
{
  Shoot = new ItemShootProfile("probe.arrow", new Vector2(2f, 0f), Vector2.Zero),
});
itemUses.Seal();
ItemUseEmissionSystem emission = new(world, entities, itemUses);
EmissionDrainSystem<EmissionDrainResult> emissionDrain = new(
    world,
    new EmissionSpawnProcessor(world, catalog, entities, entities));
EntitySpawnRequestSystem chainSpawn = new(world, spawnOwner);
PlayerItemUseFactQueueComponent factQueue = PlayerItemUseFactQueue.Require(world);
EntitySpawnQueueComponent spawnQueue = EntitySpawnQueue.Require(world);

void UseBow(long tick)
{
  factQueue.Enqueue(new PlayerItemUseFact(
      ownerHandle, Slot: 0, ItemId.CopperBow, AmmoItemId: ItemId.None, tick,
      Continuous: false, PlayerItemUseOutcomeKind.Applied));
}

long chainTick = 40;
UseBow(chainTick);
emission.Update(new EcsServerTickContext(world, chainTick, 1f / 60f));
emissionDrain.Update(new EcsServerTickContext(world, chainTick, 1f / 60f));
chainSpawn.Update(new EcsServerTickContext(world, chainTick, 1f / 60f));
Check(
    "item-use-spawns-projectile-in-one-tick",
    chainSpawn.Results.Count == 1 && chainSpawn.Results[0].Succeeded,
    chainSpawn.Results.Count == 1 ? chainSpawn.Results[0].Status.ToString() : "none");
ArchEntity fired = chainSpawn.Results.Count == 1 ? chainSpawn.Results[0].Entity : ArchEntity.Null;
Check(
    "item-use-spawn-installs-instancing",
    fired != ArchEntity.Null && world.IsAlive(fired) &&
        world.Get<EntityOwnerComponent>(fired).Owner == ownerHandle &&
        world.Get<EntitySourceMetadataComponent>(fired).SourceId == "probe.arrow" &&
        world.Get<LocationComponent>(fired).Coordinates == new Vector2(100f, 200f) &&
        world.Get<EntityFactionComponent>(fired).Value == Faction.Neutral,
    fired != ArchEntity.Null
        ? $"owner={world.Get<EntityOwnerComponent>(fired).Owner.Id} " +
          $"source={world.Get<EntitySourceMetadataComponent>(fired).SourceId} " +
          $"at={world.Get<LocationComponent>(fired).Coordinates}"
        : "none");

// 反序：先跑生成排空，再跑发射排空。请求进得去、出不来，下一 tick 也不会被补捞。
long reversedTick = chainTick + 1;
UseBow(reversedTick);
chainSpawn.Update(new EcsServerTickContext(world, reversedTick, 1f / 60f));
Check(
    "spawn-drain-before-emission-sees-nothing",
    chainSpawn.Results.Count == 0 && spawnQueue.Count == 0,
    $"results={chainSpawn.Results.Count} queue={spawnQueue.Count}");
emission.Update(new EcsServerTickContext(world, reversedTick, 1f / 60f));
emissionDrain.Update(new EcsServerTickContext(world, reversedTick, 1f / 60f));
Check(
    "reversed-order-strands-the-spawn-request",
    spawnQueue.Count == 1,
    $"queue={spawnQueue.Count}");
chainSpawn.Update(new EcsServerTickContext(world, reversedTick + 1, 1f / 60f));
Check(
    "reversed-order-never-spawns-next-tick",
    chainSpawn.Results.Count == 0 && spawnQueue.Count == 1,
    $"results={chainSpawn.Results.Count} queue={spawnQueue.Count}");


// --- 共享运行时注册表：正向/反向一致、代次推进、跨世界句柄失效 ---
EntityUuid reusedId = EntityUuid.Create();
EntityRuntimeHandle firstHandle = entities.Allocate(reusedId);
ArchEntity firstEntity = world.Create();
entities.Register(firstHandle, firstEntity);
bool forwardResolves = entities.TryResolve(firstHandle, out ArchEntity forwardEntity);
bool reverseResolves =
    entities.TryGetHandle(firstEntity, out EntityRuntimeHandle reverseHandle) &&
    reverseHandle == firstHandle;
Check(
    "shared-registry-resolves-forward-and-back-to-the-same-handle",
    forwardResolves && forwardEntity == firstEntity && reverseResolves,
    $"forward={forwardResolves} reverse={reverseResolves}");

entities.Remove(firstHandle, out _);
EntityRuntimeHandle secondHandle = entities.Allocate(reusedId);
Check(
    "reallocating-the-same-uuid-advances-the-generation",
    secondHandle != firstHandle &&
    secondHandle.Generation > firstHandle.Generation &&
    !entities.TryResolve(firstHandle, out _),
    $"first={firstHandle.Generation} second={secondHandle.Generation}");

EntityRuntimeRegistry otherWorld = new(worldScope: 2);
EntityRuntimeHandle foreignHandle = otherWorld.Allocate(EntityUuid.Create());
Check(
    "a-handle-from-another-world-never-resolves",
    !entities.TryResolve(foreignHandle, out _) && !otherWorld.TryResolve(firstHandle, out _),
    $"scope={foreignHandle.WorldScope} registryScope={entities.WorldScope}");

Console.WriteLine();
Console.WriteLine(failures == 0
    ? "PASS: Projectile uses content initial velocity and shared Spatial simulation without a Projectile AI chain."
    : $"FAIL: {failures} check(s) failed.");
return failures == 0 ? 0 : 1;

internal sealed class ProbeSpatialWorld : ISpatialWorldQuery
{
  public SpatialWorldRevision Revision => SpatialWorldRevision.Initial;

  public int MoveCount { get; private set; }

  public SpatialTileMotionResult Move(
      Vector2 position,
      Vector2 velocity,
      Vector2 colliderSize,
      TileCollisionCapabilityComponent capability,
      GravityDirection gravityDirection)
  {
    MoveCount++;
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
