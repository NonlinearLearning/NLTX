using System;
using System.Buffers.Binary;
using System.Linq;
using System.Numerics;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Ai;
using Terraria.Share.Combat;
using Terraria.Network;
using Terraria.Unshared.Session;
using Terraria.Share.Entities;
using Terraria.Share.Inventory;
using Terraria.Share.Items;
using Terraria.Share.Liquid;
using Terraria.Share.Movement;
using Terraria.Unshared.Npc;
using Terraria.Share.Physics;
using Terraria.Unshared.Player;
using Terraria.Share.Relationships;
using Terraria.Unshared.World;
using MovementVelocityComponent = Terraria.Share.Movement.VelocityComponent;

using ArchWorld world = ArchWorld.Create();
EntityRuntimeRegistry entities = new(worldScope: 1);
ArchEntity player = world.Create(
    new EntityFactionComponent(Faction.Friendly),
    new LifeComponent(100, 100),
    new LocationComponent(new Vector2(300f, 100f)),
    new InventoryComponent([
        new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 9999)]));
ArchEntity guide = CreateNpc(world, entities, new Vector2(20f, 100f), isSlime: false);
ArchEntity slime = CreateNpc(world, entities, new Vector2(100f, 100f), isSlime: true);

using NpcAiRuntime ai = new(world);
ai.Attach(guide, world.Get<AiComponent>(guide));
ai.Attach(slime, world.Get<AiComponent>(slime));
CombatAttackCatalog attackDefinitions = new();
attackDefinitions.Seal();
// 攻击意图队列现在挂在世界级实体上，验证程序也必须建出这一实体。
_ = world.Create(new CombatAttackIntentQueueComponent());
NpcBehaviorStateSystem behaviorState = new(
    world,
    ai.Entities,
    ai.Snapshots);
NpcMovementIntentSystem movementOwner = new(world, entities);

WorldRuntime spatialWorld = new(64, 64);
WorldInteractionResult load = spatialWorld.Load(
    Enumerable.Repeat(WorldTileState.Empty, 64 * 64).ToArray());
if (!load.Succeeded)
{
  throw new InvalidOperationException(load.Failure);
}

SpatialSimulationCoordinatorSystem spatial = new(world, spatialWorld);
behaviorState.Update(new EcsServerTickContext(world, 0, 1f / 60f));
movementOwner.Update(new EcsServerTickContext(world, 0, 1f / 60f));
ref MovementIntent initialSlimeIntent = ref world.Get<MovementIntent>(slime);
Require(initialSlimeIntent.Source == MovementIntentSource.Ai, "Slime AI intent was not adapted.");
Require(initialSlimeIntent.DesiredVelocity.X > 0f, "Slime did not target the player to its right.");
Require(world.Get<NpcBehaviorStateComponent>(slime).Phase == NpcBehaviorPhase.Chase,
    "Slime did not enter Chase state.");
Require(world.Get<NpcBehaviorStateComponent>(guide).Phase == NpcBehaviorPhase.Idle,
    "Guide did not start in Idle state.");

float originalX = world.Get<LocationComponent>(slime).Coordinates.X;
spatial.Update(new EcsServerTickContext(world, 0, 1f / 60f));
Require(world.Get<LocationComponent>(slime).Coordinates.X > originalX,
    "Spatial simulation did not commit the Slime's movement.");

bool observedJump = false;
bool observedJumpMovement = false;
for (long tick = 1; tick <= 245; tick++)
{
  ref GroundingComponent grounding = ref world.Get<GroundingComponent>(slime);
  grounding = new GroundingComponent(true, false, Vector2.UnitY);
  ref GroundingComponent guideGrounding = ref world.Get<GroundingComponent>(guide);
  guideGrounding = new GroundingComponent(true, false, Vector2.UnitY);
  behaviorState.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  movementOwner.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  if (world.Get<MovementIntent>(slime).JumpRequested)
  {
    observedJump = true;
    float beforeJumpY = world.Get<LocationComponent>(slime).Coordinates.Y;
    spatial.Update(new EcsServerTickContext(world, tick, 1f / 60f));
    observedJumpMovement |= world.Get<LocationComponent>(slime).Coordinates.Y < beforeJumpY;
  }
}

Require(observedJump, "Slime did not request a grounded jump.");
Require(observedJumpMovement, "Spatial simulation did not apply the Slime jump request.");
Require(world.Get<NpcBehaviorStateComponent>(guide).Phase == NpcBehaviorPhase.Wander,
    "Guide did not transition from Idle to Wander.");
Require(world.Get<MovementIntent>(guide).DesiredVelocity.X != 0f,
    "Guide did not produce a walking movement intent.");
for (long tick = 246; tick <= 500; tick++)
{
  ref GroundingComponent guideGrounding = ref world.Get<GroundingComponent>(guide);
  guideGrounding = new GroundingComponent(true, false, Vector2.UnitY);
  behaviorState.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  movementOwner.Update(new EcsServerTickContext(world, tick, 1f / 60f));
}

Require(world.Get<NpcBehaviorStateComponent>(guide).Phase == NpcBehaviorPhase.Idle,
    "Guide did not return to Idle state.");
Require(world.Get<MovementIntent>(guide).DesiredVelocity == Vector2.Zero,
    "Guide retained walking velocity after entering Idle.");
Require(ai.Entities.BindingCount == 2, "Guide and Slime AI bindings were not retained.");
ai.Dispose();
VerifyDeclarationDrivesInputs(world);
VerifyNpcNetworkProjection();
VerifyNearestEntityQuery();
VerifyIdentityRoutesMovement();
VerifyBehaviorMovementRequests();
VerifyDisableStopsAndClearsState();

VerifySlimeIntentTrace();
VerifySlimeRestartResetsTimers();
VerifySlimeLifeControlsJumpTimer();
VerifyGuideMovementAdmission();

static void VerifyGuideMovementAdmission() {
  using ArchWorld world = ArchWorld.Create();
  int worldReads = 0;
  NpcAiSnapshotProvider snapshots = new(world, () => {
    worldReads++;
    return default;
  });
  using NpcAiRuntime ai = new(world, snapshots);
  ArchEntity guide = CreateNpc(world, new EntityRuntimeRegistry(1), Vector2.Zero, isSlime: false);
  ai.Attach(guide, world.Get<AiComponent>(guide));

  float firstTimer = Step(AiStatus.Calculated).Intents.Single().StateSlot1;
  world.Remove<LocationComponent>(guide);
  Require(Step(AiStatus.MissingComponents).Intents.Single() == default,
      "Losing position must stop the active Guide once.");
  Require(Step(AiStatus.MissingComponents).Intents.Count == 0,
      "A still-missing position emitted a second cancellation.");
  world.Add(guide, LocationComponent.At(0, 0));
  Require(Step(AiStatus.Calculated).Intents.Single().StateSlot1 == firstTimer,
      "The Guide did not restart after its position returned.");
  world.Remove<MovementVelocityComponent>(guide);
  Require(Step(AiStatus.MissingComponents).Intents.Single() == default,
      "Losing velocity must also stop the Guide.");
  world.Add(guide, MovementVelocityComponent.Stationary);
  Step(AiStatus.Calculated);
  world.Remove<GroundingComponent>(guide);
  Require(Step(AiStatus.MissingComponents).Intents.Single() == default,
      "Losing grounding must also stop the Guide.");
  Require(worldReads == 0, "Guide movement captured Slime world conditions.");
  Console.WriteLine("PASS guide-movement-admission");

  AiResult<NpcAiIntent> Step(AiStatus expected) {
    AiResult<NpcAiIntent> result = ai.Entities.Calculate(
        guide, world.Get<AiComponent>(guide), snapshots, 1f / 60f).Result;
    Require(result.Status == expected, $"Expected {expected}, got {result.Status}.");
    return result;
  }
}

static void VerifySlimeIntentTrace() {
  NpcAiTargetFact visibleTarget = new(new Vector2(100f, 0f), IsVisible: true, IsAlive: true);
  NpcAiTargetFact invisibleTarget = new(new Vector2(100f, 0f), IsVisible: false, IsAlive: true);
  NpcAiTargetFact leftTarget = new(new Vector2(-100f, 0f), IsVisible: true, IsAlive: true);
  NpcAiIntent[] visible = Trace(visibleTarget, ticks: 170);
  NpcAiIntent[] absent = Trace(default, ticks: 120);
  NpcAiIntent[] invisible = Trace(invisibleTarget, ticks: 120);
  NpcAiIntent[] switched = Trace(visibleTarget, ticks: 120, switchTo: leftTarget, switchAtTick: 60);
  Require(visible.All(step => step.Phase == NpcBehaviorPhase.Chase && step.StateSlot0 == 1f),
      "A visible target on the right did not consistently produce chase intent.");
  Require(absent.All(step => step.Phase == NpcBehaviorPhase.Idle) &&
      absent.Any(step => step.ActionPhase > 1) && invisible.SequenceEqual(absent),
      "An invisible or absent target changed the idle jump sequence.");
  Require(switched[59].StateSlot0 == 1f && switched[60].StateSlot0 == -1f,
      "The Slime did not turn on the tick its target moved to the left.");
  Require(visible[0].StateSlot1 == -98f &&
      visible[49].ActionPhase == 2 && visible[49].StateSlot1 == -1120f &&
      visible[109].ActionPhase == 3 && visible[109].StateSlot1 == -2120f &&
      visible[169].ActionPhase == 4 && visible[169].StateSlot1 == -200f,
      "The three grounded jump windows or their reset timers changed.");
  Console.WriteLine("PASS slime-rule-returns-one-intent | grounded jump ticks=50,110,170");
}

static NpcAiIntent[] Trace(
    NpcAiTargetFact initial,
    int ticks,
    NpcAiTargetFact? switchTo = null,
    int switchAtTick = -1) {
  using ArchWorld world = ArchWorld.Create();
  ArchEntity slime = CreateNpc(world, new EntityRuntimeRegistry(1), Vector2.Zero, isSlime: true);
  world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
  NpcAiSnapshotProvider snapshots = new(world, static () => new NpcAiWorldFact(false, 0f, false));
  using NpcAiRuntime ai = new(world, snapshots);
  AiComponent component = world.Get<AiComponent>(slime);
  ai.Attach(slime, component);
  AiSnapshot inputs = snapshots.Capture(slime, ai.Entities.GetRequiredComponents(slime)).With(initial);
  NpcAiIntent[] trace = new NpcAiIntent[ticks];
  for (int index = 0; index < ticks; index++) {
    if (index == switchAtTick && switchTo is NpcAiTargetFact replacement) {
      inputs = inputs.With(replacement);
    }
    AiResult<NpcAiIntent> result = ai.Entities.Calculate(slime, component, inputs, 1f / 60f).Result;
    Require(result.Status == AiStatus.Calculated && result.Intents.Count == 1,
        $"Expected one Slime intent at tick {index}, got {result.Status}/{result.Intents.Count}.");
    trace[index] = result.Intents[0];
  }

  return trace;
}

static void VerifySlimeRestartResetsTimers()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  _ = world.Create(new CombatAttackIntentQueueComponent());
  ArchEntity player = world.Create(
      new EntityFactionComponent(Faction.Friendly),
      new LifeComponent(100, 100),
      new LocationComponent(new Vector2(300f, 100f)),
      new InventoryComponent([
          new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 9999)]));
  _ = player;
  ArchEntity slime = CreateNpc(world, entities, new Vector2(100f, 100f), isSlime: true);
  using NpcAiRuntime ai = new(world);
  ai.Attach(slime, world.Get<AiComponent>(slime));
  NpcBehaviorStateSystem behaviorState = new(world, ai.Entities, ai.Snapshots);
  world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
  for (long tick = 0; tick < 90; tick++)
  {
    world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
    behaviorState.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  }

  NpcBehaviorStateComponent running = world.Get<NpcBehaviorStateComponent>(slime);
  // 停止并重新启动：绑定被替换成一份新的行为运行时，计时与方向回到初值。
  _ = ai.TryDetach(slime, out _);
  ai.Attach(slime, world.Get<AiComponent>(slime));
  world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
  behaviorState.Update(new EcsServerTickContext(world, 90, 1f / 60f));
  NpcBehaviorStateComponent restarted = world.Get<NpcBehaviorStateComponent>(slime);
  Require(
      restarted.StateSlot1 == -99f &&
      restarted.StateSlot0 == 1f &&
      restarted.Phase == running.Phase,
      "Restarting the Slime did not return its timer and direction to the initial values. " +
      $"before={running.StateSlot1}/{running.StateSlot0} after={restarted.StateSlot1}/{restarted.StateSlot0}");
  Console.WriteLine(
      "PASS slime-restart-resets-timers | before=" + running.StateSlot1 +
      " after=" + restarted.StateSlot1);
}

static void VerifySlimeLifeControlsJumpTimer() {
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  ArchEntity slime = CreateNpc(world, entities, Vector2.Zero, isSlime: true);
  world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
  NpcAiWorldFact conditions = new(dayTime: true, worldSurfaceY: 0f, slimeRain: false);
  NpcAiSnapshotProvider snapshots = new(world, () => conditions);
  using NpcAiRuntime ai = new(world, snapshots);
  ai.Attach(slime, world.Get<AiComponent>(slime));
  NpcBehaviorStateSystem behavior = new(world, ai.Entities, snapshots);
  long tick = 0;
  float previousTimer = -100f;

  ExpectAdvance(1f, "full life in daylight");
  LifeComponent wounded = new(current: 49, maximum: 50, minimum: 1);
  world.Get<LifeComponent>(slime) = wounded;
  AiSnapshot woundedSnapshot = snapshots.Capture(slime, ai.Entities.GetRequiredComponents(slime));
  ExpectAdvance(2f, "wounded in daylight");
  world.Get<LifeComponent>(slime) = new LifeComponent(0, 50);
  Require(woundedSnapshot.Get<LifeComponent>() == wounded,
      "The captured combat life value must survive a subsequent change to the entity.");
  ExpectAdvance(2f, "zero life with a known maximum");
  world.Get<LifeComponent>(slime) = new LifeComponent(50, 50);
  ExpectAdvance(1f, "healed to full in daylight");
  world.Get<LocationComponent>(slime) = LocationComponent.At(0, 1);
  ExpectAdvance(2f, "below the surface in daylight");
  world.Get<LocationComponent>(slime) = LocationComponent.At(0, 0);
  conditions = new NpcAiWorldFact(dayTime: true, worldSurfaceY: 0f, slimeRain: true);
  ExpectAdvance(2f, "full life on the surface during slime rain");
  conditions = new NpcAiWorldFact(dayTime: false, worldSurfaceY: 0f, slimeRain: false);
  ExpectAdvance(2f, "full life at night");
  world.Remove<LifeComponent>(slime);
  ExpectAdvance(1f, "missing life at night");
  world.Add(slime, new LifeComponent(49, 50));
  conditions = default;
  ExpectAdvance(1f, "wounded with unknown world conditions");

  world.Get<LifeComponent>(slime) = default;
  try {
    snapshots.Capture(slime, ai.Entities.GetRequiredComponents(slime));
    throw new InvalidOperationException("The snapshot accepted an uninitialized life component.");
  } catch (ArgumentOutOfRangeException) {
    // An attached component must have a positive maximum.
  }
  Console.WriteLine("PASS slime-life-controls-jump-timer");

  void ExpectAdvance(float frames, string scenario) {
    behavior.Update(new EcsServerTickContext(world, tick++, 1f / 60f));
    float timer = world.Get<NpcBehaviorStateComponent>(slime).StateSlot1;
    Require(timer - previousTimer == frames,
        $"Slime jump timer advanced by {timer - previousTimer} for {scenario}, expected {frames}.");
    previousTimer = timer;
  }
}

string sharedApiSummary = Terraria.Verification.SharedApiUsage.Verify();
Console.WriteLine(sharedApiSummary);
Console.WriteLine(
    "PASS: Guide idle/wander/stop, Slime targeting/jump, identity-routed movement, " +
    "disable-stop-with-state-clear, AI intent, spatial movement and NPC wire projection.");

// 声明是唯一通道：目录的读取契约必须与运行时一致，无法投影的声明必须在建服期被拒绝。
static void VerifyDeclarationDrivesInputs(ArchWorld world)
{
  int worldReads = 0;
  NpcAiSnapshotProvider provider = new(world, () => {
    worldReads++;
    return default;
  });
  using NpcAiRuntime ai = new(world, provider);
  AiBehaviorCatalog<NpcAiIntent> catalog = ai.Catalog;
  Require(catalog.IsSealed && catalog.Declarations.Count == 2,
      "The NPC catalog is not a sealed two-behavior set.");
  foreach (AiBehaviorDeclaration<NpcAiIntent> declaration in catalog.Declarations)
  {
    foreach (Type factType in declaration.Reads.Components)
    {
      Require(provider.FactTypes.Contains(factType),
          $"{declaration.BehaviorType.Name} declares an unprojectable fact: {factType.Name}");
    }

    AiBehavior<NpcAiIntent> behavior = declaration.CreateBehavior();
    Require(behavior.IntentType == typeof(NpcAiIntent),
        "A declared runtime does not carry the NPC intent type.");
    Require(behavior.RequiredComponents.SequenceEqual(declaration.Reads.Components),
        $"{declaration.BehaviorType.Name} reads a different set than its declaration.");
  }

  ArchEntity moving = world.Create(LocationComponent.At(2f, 3f), MovementVelocityComponent.Stationary);
  AiSnapshot position = provider.Capture(moving, [typeof(LocationComponent)]);
  world.Set(moving, LocationComponent.At(5f, 6f));
  Require(position.Get<LocationComponent>().Coordinates == new Vector2(2f, 3f) &&
      !position.Contains(typeof(MovementVelocityComponent)) && worldReads == 0,
      "A position-only snapshot must contain the requested value as captured.");
  provider.Capture(moving, [typeof(NpcAiWorldFact), typeof(NpcAiWorldFact)]);
  Require(worldReads == 1, "A requested world input must be sampled once per capture.");

  AiBehaviorCatalog<NpcAiIntent> unsupported = new();
  unsupported.Add(AiBehaviorDeclaration<NpcAiIntent>.For<GuideAiBehavior>(
      static reads => new GuideAiBehavior(reads), AiRequirements.Empty.Require<ColliderComponent>()));
  unsupported.Seal();
  bool rejected = false;
  try
  {
    using NpcAiRuntime invalid = new(unsupported, provider);
  }
  catch (InvalidOperationException exception)
  {
    rejected = exception.Message.Contains(nameof(ColliderComponent), StringComparison.Ordinal);
  }

  Require(rejected, "A catalog whose inputs cannot be projected was accepted.");
  Console.WriteLine(
      $"PASS declaration-drives-inputs | declared={catalog.Declarations.Count} " +
      $"facts={provider.FactTypes.Count} unprojectable-rejected=True");
}

static ArchEntity CreateNpc(
    ArchWorld world,
    EntityRuntimeRegistry entities,
    Vector2 position,
    bool isSlime)
{
  EntityUuid id = EntityUuid.Create();
  EntityRuntimeHandle handle = entities.Allocate(id);
  AiComponent ai = isSlime ? AiComponent.For<SlimeAiBehavior>() : AiComponent.For<GuideAiBehavior>();
  ArchEntity entity = world.Create(
      new EntityIdentityComponent(id),
      new EntityFactionComponent(isSlime ? Faction.Hostile : Faction.Friendly),
      new LifeComponent(isSlime ? 50 : 250, isSlime ? 50 : 250),
      new LocationComponent(position),
      MovementVelocityComponent.Stationary,
      new ColliderComponent(isSlime ? new Vector2(24f, 18f) : new Vector2(18f, 40f)),
      GroundingComponent.Airborne,
      new MovementCapabilityComponent(true, isSlime ? 2.5f : 1f, 12f,
          canJump: isSlime, jumpSpeed: isSlime ? 6f : 0f),
      new GravityCapabilityComponent(true, false),
      new GravityStateComponent(0.4f, 10f, GravityDirection.Normal, false, false),
      new TileCollisionCapabilityComponent(true),
      new LiquidInteractionCapabilityComponent(
          true,
          LiquidContactFlags.Water | LiquidContactFlags.Honey |
              LiquidContactFlags.Lava | LiquidContactFlags.Shimmer),
      MovementIntent.Stop(0),
      new NpcBehaviorStateComponent(),
      ai,
      new AiBehaviorSelectionComponent(
          isSlime ? "Slime" : "Guide",
          isSlime ? "slime.default" : "guide.default"));
  entities.Register(handle, entity);
  return entity;
}

// 回归：向上跳跃撞到头顶实心块时，不得被判为着地。
// 只凭 CollidedY 判定会让实体在空中“站住”，表现为跳跃到一半悬停并可再次起跳。
VerifyCeilingHitIsNotGrounding();

static void VerifyCeilingHitIsNotGrounding()
{
  const int width = 16;
  const int height = 16;
  WorldRuntime ceilingWorld = new(width, height);
  WorldTileState[] tiles = new WorldTileState[width * height];
  Array.Fill(tiles, WorldTileState.Empty);
  // 第 8 行整行实心：实体从下方跳起时会撞到它。
  for (int x = 0; x < width; x++)
  {
    tiles[(8 * width) + x] = new WorldTileState(true, 1, 0, 0, 0);
  }

  Require(ceilingWorld.Load(tiles).Succeeded, "Ceiling fixture world failed to load.");

  SpatialSimulationSystem simulation = new();
  SpatialFrame frame = new(0, ceilingWorld.Revision, ceilingWorld);
  // 起点贴近天花板：碰撞盒顶边距离第 8 行底面只有 4 单位，一帧必撞。
  Vector2 start = new((4 * 16f) + 8f, (9 * 16f) + 4f);
  SpatialEntitySnapshot<int> entity = new(
      0,
      new LocationComponent(start),
      new VelocityComponent(Vector2.Zero),
      new ColliderComponent(new Vector2(16f, 16f)),
      new GroundingComponent(false, false, Vector2.Zero));

  // 向上运动：撞到上方方块时应记为撞天花板，而不是着地。
  MovementIntent upward = new(
      tick: 0,
      desiredVelocity: new Vector2(0f, -2400f),
      jumpRequested: false,
      jumpSpeed: 0f);
  SpatialSimulationResult<int> risen = simulation.Simulate(
      in frame,
      in entity,
      new MovementCapabilityComponent(
          enabled: true,
          maximumSpeed: 3600f,
          acceleration: 144000f,
          canJump: true,
          jumpSpeed: 360f,
          mode: MovementMode.Grounded),
      new GravityCapabilityComponent(true, false),
      new GravityStateComponent(0f, 600f, GravityDirection.Normal, false, false),
      new TileCollisionCapabilityComponent(true),
      new LiquidInteractionCapabilityComponent(false, LiquidContactFlags.None),
      in upward,
      1f / 60f);

  Require(!risen.Commit.Grounding.IsGrounded,
      "A ceiling hit while moving up was incorrectly treated as grounded.");
}
static void VerifyNearestEntityQuery()
{
  using ArchWorld world = ArchWorld.Create();
  QueryDescription candidates = new QueryDescription().WithAll<
      EntityFactionComponent,
      LifeComponent,
      LocationComponent>();
  Vector2 origin = new(0f, 0f);
  ArchEntity near = world.Create(
      new EntityFactionComponent(Faction.Hostile),
      new LifeComponent(10, 10),
      new LocationComponent(new Vector2(30f, 40f)));
  world.Create(
      new EntityFactionComponent(Faction.Hostile),
      new LifeComponent(10, 10),
      new LocationComponent(new Vector2(300f, 400f)));
  ArchEntity dead = world.Create(
      new EntityFactionComponent(Faction.Hostile),
      new LifeComponent(0, 10),
      new LocationComponent(new Vector2(10f, 10f)));

  Require(
      NearestEntityQuery.TryFind(
          world,
          in candidates,
          origin,
          0f,
          (ArchEntity entity, in EntityFactionComponent faction, in LifeComponent life) => life.IsAlive,
          out NearestEntityCandidate nearest),
      "The shared nearest-entity query found no candidate inside an unlimited range.");
  Require(nearest.Entity == near, "The shared nearest-entity query did not pick the nearest candidate.");
  Require(
      nearest.DistanceSquared == 2_500f,
      $"The shared nearest-entity query reported {nearest.DistanceSquared} instead of 2500.");
  Require(
      nearest.Position == new Vector2(30f, 40f),
      "The shared nearest-entity query reported a position that is not the candidate's.");

  // 半径是严格上限：最近的存活候选在 50 像素外，40 像素的半径必须一个都选不出来。
  Require(
      !NearestEntityQuery.TryFind(
          world,
          in candidates,
          origin,
          40f,
          (ArchEntity entity, in EntityFactionComponent faction, in LifeComponent life) => life.IsAlive,
          out _),
      "The shared nearest-entity query accepted a candidate outside the radius.");

  // 判据由调用方负责：排除存活判据后，死亡且最近的那个会成为选中项。
  Require(
      NearestEntityQuery.TryFind(
          world,
          in candidates,
          origin,
          0f,
          (ArchEntity entity, in EntityFactionComponent faction, in LifeComponent life) => true,
          out NearestEntityCandidate unfiltered) &&
      unfiltered.Entity == dead,
      "The shared nearest-entity query ignored the candidate predicate's absence of filtering.");

  // 全体被拒时返回 false，而不是给出默认候选。
  Require(
      !NearestEntityQuery.TryFind(
          world,
          in candidates,
          origin,
          0f,
          (ArchEntity entity, in EntityFactionComponent faction, in LifeComponent life) => false,
          out _),
      "The shared nearest-entity query reported a hit although the predicate rejected every candidate.");
}

// 身份只由 AiBehaviorSelectionComponent.BehaviorId 决定：Phase 说不出来的是谁。
static void VerifyIdentityRoutesMovement()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);

  // 史莱姆的 Phase 被写成 Wander：以前会被当成向导走路并跳跃。
  ArchEntity slimeAsWander = CreateMovableNpc(
      world, entities, new Vector2(100f, 100f), "Slime", new NpcBehaviorStateComponent(
          phase: NpcBehaviorPhase.Wander, actionPhase: 2, stateSlot0: 1f));
  // 向导的 Phase 被写成 Chase：以前会拿到史莱姆的追逐加速。
  ArchEntity guideAsRun = CreateMovableNpc(
      world, entities, new Vector2(200f, 100f), "Guide", new NpcBehaviorStateComponent(
          phase: NpcBehaviorPhase.Chase, actionPhase: 4, stateSlot0: 1f));
  // 未知身份 + 任一 Phase：既不走向导，也不走史莱姆。
  ArchEntity unknownAsWander = CreateMovableNpc(
      world, entities, new Vector2(300f, 100f), "Unknown", new NpcBehaviorStateComponent(
          phase: NpcBehaviorPhase.Wander, actionPhase: 2, stateSlot0: 1f));
  ArchEntity unknownAsRun = CreateMovableNpc(
      world, entities, new Vector2(400f, 100f), "Unknown", new NpcBehaviorStateComponent(
          phase: NpcBehaviorPhase.Chase, actionPhase: 4, stateSlot0: 1f, stateSlot1: -30f));

  NpcMovementIntentSystem movementOwner = new(world, entities);
  movementOwner.Update(new EcsServerTickContext(world, 0, 1f / 60f));

  MovementIntent slimeIntent = world.Get<MovementIntent>(slimeAsWander);
  Require(slimeIntent.DesiredVelocity.X == 0f && !slimeIntent.JumpRequested,
      "A Slime whose phase reads Wander still ran the Guide walking branch. " +
      $"desired={slimeIntent.DesiredVelocity.X} jump={slimeIntent.JumpRequested}");

  MovementIntent guideIntent = world.Get<MovementIntent>(guideAsRun);
  Require(guideIntent.DesiredVelocity == Vector2.Zero && !guideIntent.JumpRequested,
      "A Guide whose phase reads Chase still ran the Slime chase branch. " +
      $"desired={guideIntent.DesiredVelocity.X} jump={guideIntent.JumpRequested}");

  foreach (ArchEntity unknown in new[] { unknownAsWander, unknownAsRun })
  {
    MovementIntent intent = world.Get<MovementIntent>(unknown);
    Require(intent.DesiredVelocity == Vector2.Zero && !intent.JumpRequested &&
        intent.Source == MovementIntentSource.Ai,
        "An unknown behavior id was routed to a known behavior instead of a stop intent. " +
        $"desired={intent.DesiredVelocity.X} jump={intent.JumpRequested}");
  }

  Console.WriteLine(
      "PASS identity-routes-movement | slimeAsWander=Stop guideAsChase=Stop unknown=Stop");
}

static void VerifyBehaviorMovementRequests()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  ArchEntity guide = CreateMovableNpc(world, entities, Vector2.Zero, "Guide", default);
  ArchEntity slime = CreateMovableNpc(world, entities, Vector2.Zero, "Slime", default);
  NpcMovementIntentSystem movement = new(world, entities);
  long tick = 0;

  void Check(ArchEntity entity, int action, float direction, bool grounded,
      float velocityX, float expectedX, float expectedJumpSpeed)
  {
    NpcBehaviorPhase phase = entity == guide ? NpcBehaviorPhase.Wander : NpcBehaviorPhase.Chase;
    world.Get<NpcBehaviorStateComponent>(entity) = new(phase, action, direction);
    world.Get<GroundingComponent>(entity) = new(grounded, false, Vector2.UnitY);
    world.Get<MovementVelocityComponent>(entity) = new(new Vector2(velocityX, 0f));
    movement.Update(new EcsServerTickContext(world, ++tick, 1f / 60f));
    MovementIntent intent = world.Get<MovementIntent>(entity);
    Require(intent.Source == MovementIntentSource.Ai && intent.Tick == tick &&
        intent.HasDesiredVelocity && MathF.Abs(intent.DesiredVelocity.X - expectedX) < 0.001f &&
        intent.DesiredVelocity.Y == 0f && intent.JumpRequested == (expectedJumpSpeed > 0f) &&
        intent.JumpSpeed == expectedJumpSpeed,
        $"Unexpected movement for {phase}, action={action}, direction={direction}, " +
        $"grounded={grounded}, velocityX={velocityX}: {intent}.");
  }

  Check(guide, 2, 0f, true, -30f, -60f, 300f);
  Check(guide, 2, 0f, false, 0f, 60f, 0f);
  Check(slime, 1, 1f, true, 60f, 48f, 0f);
  Check(slime, 1, 1f, true, 6f, 0f, 0f);
  Check(slime, 2, -1f, true, 0f, -120f, 360f);
  Check(slime, 3, 1f, true, 0f, 120f, 360f);
  Check(slime, 4, -1f, true, 0f, -180f, 480f);
  Check(slime, 4, 1f, false, 120f, 132f, 0f);
  Check(slime, 4, -1f, false, -120f, -132f, 0f);
  Check(slime, 1, 1f, false, -60f, -55.8f, 0f);
  Check(slime, 1, -1f, false, 60f, 55.8f, 0f);
  Check(slime, 1, 1f, false, 180f, 180f, 0f);
  Check(slime, 1, -1f, false, -180f, -180f, 0f);
  Console.WriteLine($"PASS behavior-movement-requests | cases={tick}");
}

static ArchEntity CreateMovableNpc(
    ArchWorld world,
    EntityRuntimeRegistry entities,
    Vector2 position,
    string behaviorId,
    NpcBehaviorStateComponent state)
{
  EntityUuid id = EntityUuid.Create();
  EntityRuntimeHandle handle = entities.Allocate(id);
  ArchEntity entity = world.Create(
      new EntityIdentityComponent(id),
      new EntityFactionComponent(Faction.Friendly),
      new LocationComponent(position),
      new MovementVelocityComponent(new Vector2(120f, 0f)),
      new ColliderComponent(new Vector2(18f, 40f)),
      new GroundingComponent(true, false, Vector2.UnitY),
      MovementIntent.Stop(0),
      state,
      new AiBehaviorSelectionComponent(behaviorId, "test.profile"));
  entities.Register(handle, entity);
  return entity;
}

// 禁用不是"这次不算"：绑定要被停止、意图要被消费，组件必须回到四字段默认值。
static void VerifyDisableStopsAndClearsState()
{
  VerifyGuideDisableReenable();
  VerifySlimeDisableReenable();
  VerifyDisableWithoutBinding();
  VerifyDisabledNpcStopsOnTheWire();
}

static void VerifyGuideDisableReenable()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  _ = world.Create(new CombatAttackIntentQueueComponent());
  _ = world.Create(
      new EntityFactionComponent(Faction.Friendly),
      new LifeComponent(100, 100),
      new LocationComponent(new Vector2(300f, 100f)),
      new InventoryComponent([
          new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 9999)]));
  ArchEntity guide = CreateNpc(world, entities, new Vector2(20f, 100f), isSlime: false);
  using NpcAiRuntime ai = new(world);
  ai.Attach(guide, world.Get<AiComponent>(guide));
  NpcBehaviorStateSystem behaviorState = new(world, ai.Entities, ai.Snapshots);
  NpcMovementIntentSystem movementOwner = new(world, entities);

  long tick = 0;
  for (; tick < 400; tick++)
  {
    world.Get<GroundingComponent>(guide) = new GroundingComponent(true, false, Vector2.UnitY);
    behaviorState.Update(new EcsServerTickContext(world, tick, 1f / 60f));
    movementOwner.Update(new EcsServerTickContext(world, tick, 1f / 60f));
    NpcBehaviorStateComponent current = world.Get<NpcBehaviorStateComponent>(guide);
    if (current.Phase == NpcBehaviorPhase.Wander && current.StateSlot1 > 0.2f)
    {
      break;
    }
  }

  NpcBehaviorStateComponent running = world.Get<NpcBehaviorStateComponent>(guide);
  Require(running.Phase == NpcBehaviorPhase.Wander && running.StateSlot1 > 0f,
      "The Guide fixture never reached a stateful Wander before being disabled.");
  Require(world.Get<MovementIntent>(guide).DesiredVelocity.X != 0f,
      "The Guide fixture did not produce a walking intent before being disabled.");

  DisableAi(world, guide);
  for (long disabled = tick + 1; disabled <= tick + 5; disabled++)
  {
    behaviorState.Update(new EcsServerTickContext(world, disabled, 1f / 60f));
    movementOwner.Update(new EcsServerTickContext(world, disabled, 1f / 60f));
    RequireIsDefaultState(
        world.Get<NpcBehaviorStateComponent>(guide),
        $"The Guide kept a non-default behavior state while disabled (tick {disabled}).");
  }

  MovementIntent stopped = world.Get<MovementIntent>(guide);
  Require(stopped.DesiredVelocity == Vector2.Zero && !stopped.JumpRequested,
      "The disabled Guide kept moving. " +
      $"desired={stopped.DesiredVelocity.X} jump={stopped.JumpRequested}");

  EnableAi(world, guide);
  world.Get<GroundingComponent>(guide) = new GroundingComponent(true, false, Vector2.UnitY);
  behaviorState.Update(new EcsServerTickContext(world, tick + 6, 1f / 60f));
  NpcBehaviorStateComponent restarted = world.Get<NpcBehaviorStateComponent>(guide);
  Require(restarted.Phase == NpcBehaviorPhase.Idle && restarted.StateSlot0 == 1f &&
      MathF.Abs(restarted.StateSlot1 - (1f / 60f)) < 1e-6f,
      "The re-enabled Guide did not restart from its initial walk cycle. " +
      $"phase={restarted.Phase} direction={restarted.StateSlot0} modeTime={restarted.StateSlot1}");

  // 第二次禁用：重新启用后再关一次，仍然落到默认值，且不重复触发停止动作。
  DisableAi(world, guide);
  for (long again = tick + 7; again <= tick + 8; again++)
  {
    behaviorState.Update(new EcsServerTickContext(world, again, 1f / 60f));
    movementOwner.Update(new EcsServerTickContext(world, again, 1f / 60f));
  }
  RequireIsDefaultState(
      world.Get<NpcBehaviorStateComponent>(guide),
      "A second disable left the Guide with a non-default behavior state.");
  Require(world.Get<MovementIntent>(guide).DesiredVelocity == Vector2.Zero,
      "A second disable left the Guide moving.");

  Console.WriteLine(
      "PASS guide-disable-clears-state | before=" + running.Phase +
      " after=" + restarted.Phase + " modeTime=" + restarted.StateSlot1 +
      " secondDisable=default");
}

static void VerifySlimeDisableReenable()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  _ = world.Create(new CombatAttackIntentQueueComponent());
  _ = world.Create(
      new EntityFactionComponent(Faction.Friendly),
      new LifeComponent(100, 100),
      new LocationComponent(new Vector2(300f, 100f)),
      new InventoryComponent([
          new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 9999)]));
  ArchEntity slime = CreateNpc(world, entities, new Vector2(100f, 100f), isSlime: true);
  using NpcAiRuntime ai = new(world);
  ai.Attach(slime, world.Get<AiComponent>(slime));
  NpcBehaviorStateSystem behaviorState = new(world, ai.Entities, ai.Snapshots);
  NpcMovementIntentSystem movementOwner = new(world, entities);

  for (long tick = 0; tick < 30; tick++)
  {
    world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
    behaviorState.Update(new EcsServerTickContext(world, tick, 1f / 60f));
    movementOwner.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  }

  NpcBehaviorStateComponent running = world.Get<NpcBehaviorStateComponent>(slime);
  Require(running.Phase == NpcBehaviorPhase.Chase && running.StateSlot1 > -100f,
      "The Slime fixture never advanced its jump timer before being disabled.");

  DisableAi(world, slime);
  for (long disabled = 31; disabled <= 35; disabled++)
  {
    behaviorState.Update(new EcsServerTickContext(world, disabled, 1f / 60f));
    movementOwner.Update(new EcsServerTickContext(world, disabled, 1f / 60f));
    RequireIsDefaultState(
        world.Get<NpcBehaviorStateComponent>(slime),
        $"The Slime kept a non-default behavior state while disabled (tick {disabled}).");
  }

  MovementIntent stopped = world.Get<MovementIntent>(slime);
  Require(stopped.DesiredVelocity == Vector2.Zero && !stopped.JumpRequested,
      "The disabled Slime kept moving. " +
      $"desired={stopped.DesiredVelocity.X} jump={stopped.JumpRequested}");

  EnableAi(world, slime);
  world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
  behaviorState.Update(new EcsServerTickContext(world, 36, 1f / 60f));
  NpcBehaviorStateComponent restarted = world.Get<NpcBehaviorStateComponent>(slime);
  Require(restarted.StateSlot1 == -99f && restarted.StateSlot0 == 1f,
      "The re-enabled Slime did not restart from its initial jump timer. " +
      $"before={running.StateSlot1} after={restarted.StateSlot1} direction={restarted.StateSlot0}");

  Console.WriteLine(
      "PASS slime-disable-clears-state | before=" + running.StateSlot1 +
      " after=" + restarted.StateSlot1);
}

static void VerifyDisableWithoutBinding()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  _ = world.Create(new CombatAttackIntentQueueComponent());
  ArchEntity npc = CreateNpc(world, entities, new Vector2(50f, 100f), isSlime: true);
  world.Get<NpcBehaviorStateComponent>(npc) = new NpcBehaviorStateComponent(
      phase: NpcBehaviorPhase.Chase,
      actionPhase: 4,
      stateSlot0: -1f,
      stateSlot1: -30f);
  DisableAi(world, npc);

  using NpcAiRuntime ai = new(world);
  NpcBehaviorStateSystem behaviorState = new(world, ai.Entities, ai.Snapshots);
  behaviorState.Update(new EcsServerTickContext(world, 0, 1f / 60f));

  RequireIsDefaultState(
      world.Get<NpcBehaviorStateComponent>(npc),
      "A disabled NPC without an AI binding kept its previous behavior state.");
  Console.WriteLine("PASS disable-without-binding | state=default no-stop-call=True");
}

// 禁用后的槽位不能再出现在网络投影里：史莱姆 ai[0] 的跳表计时跟随 StateSlot1。
static void VerifyDisabledNpcStopsOnTheWire()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  _ = world.Create(new CombatAttackIntentQueueComponent());
  _ = world.Create(
      new EntityFactionComponent(Faction.Friendly),
      new LifeComponent(100, 100),
      new LocationComponent(new Vector2(300f, 100f)),
      new InventoryComponent([
          new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 9999)]));
  SessionEpoch epoch = SessionEpoch.Create(1);
  CommunicationSessionComponent session = new(epoch);
  session.TryAdvance(CommunicationSessionStage.Active);
  ArchEntity sessionEntity = world.Create(
      session,
      new CommunicationOutboundMessageBufferComponent());
  ArchEntity slime = CreateNpc(world, entities, new Vector2(100f, 100f), isSlime: true);
  world.Add(slime, new NpcNetworkIdentityComponent(slot: 2, generation: 1, netId: 1));
  using NpcAiRuntime ai = new(world);
  ai.Attach(slime, world.Get<AiComponent>(slime));
  NpcBehaviorStateSystem behaviorState = new(world, ai.Entities, ai.Snapshots);
  NpcNetworkProjectionSystem projection = new(world);

  for (long tick = 0; tick < 30; tick++)
  {
    world.Get<GroundingComponent>(slime) = new GroundingComponent(true, false, Vector2.UnitY);
    behaviorState.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  }

  projection.Update(new EcsServerTickContext(world, 30, 1f / 60f));
  CommunicationOutboundMessageBufferComponent outbound =
      world.Get<CommunicationOutboundMessageBufferComponent>(sessionEntity);
  Require(outbound.TryDequeue(out OutboundPacketIntent? running) && running is not null,
      "The NPC projection did not enqueue a packet for the running Slime.");
  byte[] runningPayload = running!.Payload.Span.ToArray();
  Require((runningPayload[20] & 0x04) != 0,
      "The running Slime did not project its jump timer, so the disabled check proves nothing.");

  DisableAi(world, slime);
  behaviorState.Update(new EcsServerTickContext(world, 31, 1f / 60f));
  projection.Update(new EcsServerTickContext(world, 31, 1f / 60f));
  Require(outbound.TryDequeue(out OutboundPacketIntent? disabled) && disabled is not null,
      "The NPC projection did not enqueue a packet for the disabled Slime.");
  byte[] disabledPayload = disabled!.Payload.Span.ToArray();
  // 位 3 恒置：史莱姆模板的 ai[1] 固定写 -1，与行为状态无关。位 2/4/5 才来自 ECS 槽位。
  Require((disabledPayload[20] & 0x34) == 0,
      "The disabled Slime still projected behavior slots into the native AI bytes. " +
      $"flags1=0x{disabledPayload[20]:X2}");
  Require(disabledPayload.Length < runningPayload.Length,
      "The disabled Slime packet was not shorter despite every AI slot being zero. " +
      $"running={runningPayload.Length} disabled={disabledPayload.Length}");

  Console.WriteLine(
      "PASS disabled-npc-stops-on-the-wire | runningBytes=" + runningPayload.Length +
      " disabledBytes=" + disabledPayload.Length);
}

static void DisableAi(ArchWorld world, ArchEntity entity)
{
  ref AiComponent component = ref world.Get<AiComponent>(entity);
  component = component with { Enabled = false };
}

static void EnableAi(ArchWorld world, ArchEntity entity)
{
  ref AiComponent component = ref world.Get<AiComponent>(entity);
  component = component with { Enabled = true };
}

static void RequireIsDefaultState(NpcBehaviorStateComponent state, string message)
{
  Require(
      state.Phase == NpcBehaviorPhase.Idle &&
      state.ActionPhase == 0 &&
      state.StateSlot0 == 0f &&
      state.StateSlot1 == 0f,
      message + $" phase={state.Phase} action={state.ActionPhase} " +
      $"slot0={state.StateSlot0} slot1={state.StateSlot1}");
}

static void Require(bool condition, string message)
{
  if (!condition)
  {
    throw new InvalidOperationException(message);
  }
}

static void VerifyNpcNetworkProjection()
{
  using ArchWorld world = ArchWorld.Create();
  SessionEpoch epoch = SessionEpoch.Create(1);
  CommunicationSessionComponent session = new(epoch);
  session.TryAdvance(CommunicationSessionStage.Active);
  ArchEntity sessionEntity = world.Create(
      session,
      new CommunicationOutboundMessageBufferComponent());
  Vector2 position = new(640f, 320f);
  ArchEntity npc = world.Create(
      new NpcNetworkIdentityComponent(slot: 3, generation: 1, netId: 22),
      new LifeComponent(250, 250),
      new LocationComponent(position),
      MovementVelocityComponent.Stationary,
      new ColliderComponent(new Vector2(18f, 40f)),
      new NpcBehaviorStateComponent(
          phase: NpcBehaviorPhase.Wander,
          stateSlot0: -1f,
          stateSlot1: 2f),
      GroundingComponent.Airborne);

  NpcNetworkProjectionSystem projection = new(world);
  projection.Update(new EcsServerTickContext(world, 0, 1f / 60f));

  CommunicationOutboundMessageBufferComponent outbound =
      world.Get<CommunicationOutboundMessageBufferComponent>(sessionEntity);
  Require(outbound.TryDequeue(out OutboundPacketIntent? intent) && intent is not null,
      "NPC network projection did not enqueue a packet.");
  ReadOnlySpan<byte> payload = intent!.Payload.Span;
  Require(payload.Length == 27, "NPC packet has an unexpected payload length.");
  Require(BinaryPrimitives.ReadSingleLittleEndian(payload[2..6]) == position.X,
      "NPC packet changed the ECS x coordinate.");
  Require(BinaryPrimitives.ReadSingleLittleEndian(payload[6..10]) == position.Y,
      "NPC packet changed the ECS y coordinate.");
  byte flags1 = payload[20];
  Require((flags1 & 0x3c) == 0, "NPC packet leaked ECS behavior state into native AI slots.");
  Require((payload[21] & 0x08) != 0, "NPC packet did not mark the initial slot snapshot.");
  Require((payload[21] & 0x10) == 0,
      "NPC packet incorrectly marked the native shimmer flag.");
  Require((payload[21] & 0x20) != 0,
      "NPC packet did not mark the client-side ECS-authoritative simulation.");

  // 相位不上线：同一份槽位数据在 Wander 与 Attack 下必须编码出相同字节（首帧标志位除外）。
  // 这是"客户端不依赖 Attack 相位"的服务端可证部分；真实客户端表现仍需外部验收。
  byte[] wander = payload.ToArray();
  world.Get<NpcBehaviorStateComponent>(npc) = new NpcBehaviorStateComponent(
      phase: NpcBehaviorPhase.Attack,
      stateSlot0: -1f,
      stateSlot1: 2f);
  projection.Update(new EcsServerTickContext(world, 1, 1f / 60f));
  Require(outbound.TryDequeue(out OutboundPacketIntent? second) && second is not null,
      "NPC network projection did not enqueue the second packet.");
  byte[] attack = second!.Payload.Span.ToArray();
  Require(attack.Length == wander.Length, "Changing the phase changed the payload length.");
  for (int index = 0; index < wander.Length; index++)
  {
    // 21 是 flags2，携带首帧标志位，两次发送本就不同。
    if (index == 21)
    {
      continue;
    }

    Require(wander[index] == attack[index],
        $"The behavior phase leaked into payload byte {index}.");
  }

  Require((wander[21] & 0xF7) == (attack[21] & 0xF7),
      "flags2 changed beyond the initial-slot flag when only the phase changed.");
  Console.WriteLine("PASS phase-is-not-on-the-wire | bytesCompared=" + (wander.Length - 1));
}

// 回归：Combat 回执不再写 NPC 行为状态，且仍排空本 NPC 名下的结果。
// 旧实现把 Applied 结果翻译成 Attack 相位；Movement 在更早的段已经跑完、Projection 不读 Phase、
// 下一 tick 的 AI 又全量覆盖，所以那个写没有观测者，补 DataFlow 声明只会把它推到 Movement
// 之后并让两种调度模式分叉。这里同时钉住"排空仍在"和"相位不变"。
VerifyCombatResultDrainsWithoutWritingPhase();

static void VerifyCombatResultDrainsWithoutWritingPhase()
{
  using ArchWorld world = ArchWorld.Create();
  EntityRuntimeRegistry entities = new(worldScope: 1);
  // 目标贡献者要求 Friendly + Life + Location + Inventory 四项同时存在，缺一项就选不出目标。
  EntityRuntimeHandle attackerHandle = entities.Allocate(EntityUuid.Create());
  ArchEntity attacker = world.Create(
      new EntityFactionComponent(Faction.Friendly),
      new LifeComponent(100, 100),
      new LocationComponent(Vector2.Zero),
      new InventoryComponent([
          new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 9999)]));
  entities.Register(attackerHandle, attacker);
  ArchEntity slime = CreateNpc(world, entities, new Vector2(100f, 100f), isSlime: true);
  _ = world.Create(new CombatAttackIntentQueueComponent());

  using NpcAiRuntime ai = new(world);
  ai.Attach(slime, world.Get<AiComponent>(slime));
  NpcBehaviorStateSystem behaviorState = new(world, ai.Entities, ai.Snapshots);
  NpcCombatResultSystem combatResult = new(world, entities);

  ref GroundingComponent grounding = ref world.Get<GroundingComponent>(slime);
  grounding = new GroundingComponent(true, false, Vector2.UnitY);
  behaviorState.Update(new EcsServerTickContext(world, 0, 1f / 60f));
  Require(world.Get<NpcBehaviorStateComponent>(slime).Phase == NpcBehaviorPhase.Chase,
      "The fixture did not reach Chase before the combat result was published.");
  NpcBehaviorStateComponent before = world.Get<NpcBehaviorStateComponent>(slime);

  // 结果队列挂在世界级单例实体上。
  ArchEntity resultQueueEntity = world.Create(new CombatDamageResultQueueComponent());
  CombatDamageResultQueueComponent queue =
      world.Get<CombatDamageResultQueueComponent>(resultQueueEntity);
  queue.BeginResultTick(1);

  entities.TryGetHandle(slime, out EntityRuntimeHandle slimeHandle);
  Require(slimeHandle.IsValid, "The fixture could not resolve the NPC handle.");

  DamageRequest request = new(
      slimeHandle,
      attackerHandle,
      new DamagePayload(baseDamage: 5),
      new LifeComponent(100, 100),
      tick: 1,
      cause: DamageCause.NpcAttack);
  queue.Publish(
      in request,
      DamageProcessResult.Accepted(new DamageAppliedReceipt(
          request,
          AcceptedDamage: 5,
          TargetLifeBefore: new LifeComponent(100, 100),
          TargetLifeAfter: new LifeComponent(95, 100),
          Mitigation: new DamageMitigationResult(
              IncomingDamage: 5,
              AcceptedDamage: 5,
              Reduction: 0f,
              LifeDamage: 5),
          Tick: 1)));
  Require(queue.Count == 1, "The fixture did not publish exactly one combat result.");

  combatResult.Update(new EcsServerTickContext(world, 1, 1f / 60f));

  Require(queue.Count == 0,
      "The NPC combat consumer stopped draining its own results; another system may now see them.");
  NpcBehaviorStateComponent after = world.Get<NpcBehaviorStateComponent>(slime);
  Require(after.Phase == before.Phase && after.ActionPhase == before.ActionPhase &&
      after.StateSlot0 == before.StateSlot0 && after.StateSlot1 == before.StateSlot1,
      "The NPC combat consumer wrote the behavior state again; the unobservable write is back.");

  Console.WriteLine(
      "PASS combat-result-drains-without-writing | drained=1 phaseBefore=" + before.Phase +
      " phaseAfter=" + after.Phase);
}

/// <summary>无行为探针：只给调度器一个可注册的系统实例。</summary>
sealed class ProbeSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public ProbeSystem(ArchWorld world) : base(world)
  {
  }

  public override void Update(in EcsServerTickContext context)
  {
  }
}
