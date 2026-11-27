using Arch.System;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Share.Entities;
using ArchWorld = Arch.Core.World;

// 段调度的可执行探针。
//
// 固定九件事：
//   1. 段是执行契约：段优先、段内声明序；注册书写顺序不再决定执行顺序（D-4）；
//   2. 计划漏掉注册、计划点名未注册的键，都必须在建服时被拒绝；
//   3. 同一键重复注册、同一系统实例重复注册，都必须被拒绝；
//   4. 协作规则以枚举键表达，违规在建服时抛，不靠文本解析；规则不能再点名阶段；
//   5. 一个 tick 内结构缓冲只被播放一次，且播放位置就是计划给出的屏障位；
//   6. 屏障之后再写结构立即失败（缓冲已播放，异常文本固定为 already been played back）；
//   7. 屏障位来自计划而不是系统个数：同样的注册、不同的计划，观察到的播放位置不同；
//   8. 执行器把屏障放在两段之间，且只放一次；
//   9. 段覆盖必须是全集的：漏一个键、多一个键、重复一个键都不能进 tick。
//
// 注册键只有 ComponentSystemType 一种写法：本探针不再有"随便写个字符串当键"的通道，
// 因此每条用例都落在正式枚举成员上。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

string Describe(EcsServerSchedulingFailureKind? kind, string message)
{
  return kind is null ? "no-exception" : $"{kind}: {message}";
}

EcsSegmentPlan<ComponentSystemType> Plan(
    int barrierAfterSegmentIndex,
    params ComponentSystemType[][] segments)
{
  List<IReadOnlyList<ComponentSystemType>> beforeBarrier = [];
  List<IReadOnlyList<ComponentSystemType>> afterBarrier = [];
  for (int index = 0; index < segments.Length; index++)
  {
    if (segments[index].Length == 0)
    {
      continue;
    }

    if (index < barrierAfterSegmentIndex)
    {
      beforeBarrier.Add(segments[index]);
    }
    else
    {
      afterBarrier.Add(segments[index]);
    }
  }

  return EcsSegmentPlan<ComponentSystemType>.Create(beforeBarrier, afterBarrier);
}

EcsServerSchedulingFailureKind? CapturePlanFailure(
    ArchWorld world,
    EcsServerSystemRegistration[] registrations,
    EcsSegmentPlan<ComponentSystemType> plan)
{
  try
  {
    _ = EcsServer.Create(world, registrations, plan);
    return null;
  }
  catch (EcsServerSchedulingException exception)
  {
    return exception.Kind;
  }
}

EcsSegmentPlan<ComponentSystemType> FullCoveragePlan(
    EcsServerSystemRegistration[] registrations)
{
  // 全覆盖计划：每个键一段，屏障落在最后一段之后（执行序与注册书写序一致）。
  ComponentSystemType[][] segments =
      [.. registrations.Select(static registration => new[] { registration.Key })];
  return Plan(segments.Length, segments);
}

EcsServerSchedulingFailureKind? CaptureExceptionWithRules(
    ArchWorld world,
    EcsServerSystemRegistration[] registrations,
    EcsCoordinationRuleSet rules)
{
  try
  {
    EcsSegmentPlan<ComponentSystemType> plan = FullCoveragePlan(registrations);
    _ = EcsServer.Create(world, registrations, plan, rules);
    return null;
  }
  catch (EcsServerSchedulingException exception)
  {
    return exception.Kind;
  }
}

using (ArchWorld world = ArchWorld.Create())
{
  // 段驱动的顺序：后注册的系统因为段把它排在前面，注册书写顺序与执行顺序解耦。
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.MovementIntentOwner,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.CombatAttackRequest,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.CommunicationSessionTick,
              new NoopSystem(world))
      ],
      Plan(
          3,
          [ComponentSystemType.CommunicationSessionTick],
          [ComponentSystemType.MovementIntentOwner, ComponentSystemType.SpatialSimulation],
          [ComponentSystemType.CombatAttackRequest]));

  string order = string.Join(">", server.OrderedRegistrationKeys);
  Check(
      "segment-order-wins-over-declaration-order",
      order == "CommunicationSessionTick>MovementIntentOwner>SpatialSimulation>CombatAttackRequest",
      $"order={order}");
}

using (ArchWorld world = ArchWorld.Create())
{
  // 同一段内按注册声明顺序：段只规定段序，段内不再有第二个排序规则。
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.MovementIntentOwner,
              new NoopSystem(world))
      ],
      Plan(
          1,
          [ComponentSystemType.SpatialSimulation, ComponentSystemType.MovementIntentOwner]));
  Check(
      "declaration-order-inside-one-segment",
      string.Join(">", server.OrderedRegistrationKeys) == "SpatialSimulation>MovementIntentOwner",
      $"order={string.Join(">", server.OrderedRegistrationKeys)}");
}

using (ArchWorld world = ArchWorld.Create())
{
  // 计划漏掉一个注册必须失败，而不是静默按声明顺序补上。
  EcsServerSchedulingFailureKind? incomplete = CapturePlanFailure(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.MovementIntentOwner,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world))
      ],
      Plan(1, [ComponentSystemType.MovementIntentOwner]));
  Check(
      "plan-missing-registration-is-rejected",
      incomplete == EcsServerSchedulingFailureKind.MissingDependency,
      Describe(incomplete, "incomplete plan"));
}

using (ArchWorld world = ArchWorld.Create())
{
  // 计划点名的键必须真的注册过。
  EcsServerSchedulingFailureKind? unknown = CapturePlanFailure(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.MovementIntentOwner,
              new NoopSystem(world))
      ],
      Plan(
          1,
          [ComponentSystemType.MovementIntentOwner, ComponentSystemType.SpatialSimulation]));
  Check(
      "plan-unknown-key-is-rejected",
      unknown == EcsServerSchedulingFailureKind.MissingDependency,
      Describe(unknown, "unknown key"));
}

using (ArchWorld world = ArchWorld.Create())
{
  // 计划把一个键放进两段：同一个系统不可能一个 tick 跑两次，计划类型自己就拒绝这种写法。
  bool planRejectedRepeatedKey = false;
  try
  {
    _ = Plan(
        1,
        [ComponentSystemType.SpatialSimulation],
        [ComponentSystemType.SpatialSimulation]);
  }
  catch (ArgumentException)
  {
    planRejectedRepeatedKey = true;
  }

  Check(
      "plan-repeating-a-key-is-rejected",
      planRejectedRepeatedKey,
      $"rejected={planRejectedRepeatedKey}");
}

using (ArchWorld world = ArchWorld.Create())
{
  // 同一键注册两次：计划只能点名它一次，重复由注册集合自己拒绝（DuplicateKey）。
  EcsServerSchedulingFailureKind? duplicate = CapturePlanFailure(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world))
      ],
      Plan(1, [ComponentSystemType.SpatialSimulation]));
  Check(
      "duplicate-key-is-rejected",
      duplicate == EcsServerSchedulingFailureKind.DuplicateKey,
      Describe(duplicate, "duplicate key"));
}

using (ArchWorld world = ArchWorld.Create())
{
  NoopSystem shared = new(world);
  bool rejectedSharedInstance = false;
  try
  {
    _ = EcsServer.Create(
        world,
        [
            new EcsServerSystemRegistration(
                ComponentSystemType.SpatialSimulation,
                shared),
            new EcsServerSystemRegistration(
                ComponentSystemType.CombatAttackRequest,
                shared)
        ],
        Plan(
            1,
            [ComponentSystemType.SpatialSimulation, ComponentSystemType.CombatAttackRequest]));
  }
  catch (ArgumentException)
  {
    rejectedSharedInstance = true;
  }

  Check(
      "same-system-instance-is-rejected",
      rejectedSharedInstance,
      $"rejected={rejectedSharedInstance}");
}

using (ArchWorld world = ArchWorld.Create())
{
  // 每个正式键都必须在枚举里可读出来：注册不会产生枚举之外的键。
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldTick,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.ItemTick,
              new NoopSystem(world))
      ],
      Plan(1, [ComponentSystemType.WorldTick, ComponentSystemType.ItemTick]));
  IReadOnlyList<ComponentSystemType> keys = server.OrderedRegistrationKeys;
  Check(
      "registration-keys-are-defined-enum-members",
      keys.Count == 2 &&
      keys.All(Enum.IsDefined) &&
      keys.Distinct().Count() == 2,
      $"keys=[{string.Join(",", keys)}]");
}

using (ArchWorld world = ArchWorld.Create())
{
  EcsServer runnable = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.CommunicationIngressPreparation,
              new CountingSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldTick,
              new CountingSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.CombatAttackRequest,
              new CountingSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.NetworkWorldProjection,
              new CountingSystem(world))
      ],
      Plan(
          3,
          [ComponentSystemType.CommunicationIngressPreparation],
          [ComponentSystemType.WorldTick],
          [ComponentSystemType.CombatAttackRequest],
          [ComponentSystemType.NetworkWorldProjection]));
  runnable.Initialize();
  runnable.Update(0L, 1f / 60f);
  Check(
      "every-segment-runs-once-per-tick",
      runnable.LastTick == 0 &&
      CountingSystem.Ticks == 4 &&
      !runnable.IsFaulted,
      $"lastTick={runnable.LastTick} ticks={CountingSystem.Ticks} faulted={runnable.IsFaulted}");
}

// ---- 执行器契约：屏障落在两段之间，且只放一次 ----
using (ArchWorld world = ArchWorld.Create())
{
  List<string> log = [];
  EcsSegmentPlan<ComponentSystemType> plan = Plan(
      1,
      [ComponentSystemType.CommunicationIngressPreparation],
      [ComponentSystemType.WorldTick],
      [ComponentSystemType.NetworkWorldProjection]);
  EcsDagExecutor<ComponentSystemType, string>[] built = [];
  List<IReadOnlyList<ComponentSystemType>> segments = [.. plan.Segments];
  Dictionary<ComponentSystemType, string> names = new()
  {
    [ComponentSystemType.CommunicationIngressPreparation] = "prep",
    [ComponentSystemType.WorldTick] = "sim",
    [ComponentSystemType.NetworkWorldProjection] = "proj",
  };
  List<LogSystem> systems = [];
  foreach (ComponentSystemType key in plan.Segments.SelectMany(static segment => segment))
  {
    systems.Add(new LogSystem(world, names[key], log));
  }

  EcsBarrierExecutor<ComponentSystemType, EcsServerTickContext> executor =
      EcsBarrierExecutor<ComponentSystemType, EcsServerTickContext>.Create(
          plan,
          Enumerable.Range(0, systems.Count).ToDictionary(
              index => plan.Segments.SelectMany(static segment => segment).ElementAt(index),
              index => (ISystem<EcsServerTickContext>)systems[index]));
  executor.Initialize();
  using EcsServerCommandBuffer commands = new();
  EcsServerTickContext context = new(world, 0L, 1f / 60f, commands);
  executor.Update(in context, _ => log.Add("barrier"));
  string observed = string.Join(">", log);
  Check(
      "executor-runs-the-barrier-once-between-segments",
      observed == "prep>barrier>sim>proj",
      $"log={observed} segments={segments.Count} built={built.Length}");
}

// ---- 协作规则：规则以枚举键表达，在建服时拒绝不合规的调度 ----
using (ArchWorld world = ArchWorld.Create())
{
  EcsCoordinationRuleSet rules = EcsCoordinationRuleSet.FromRules(
      EcsCoordinationRule.Before(
          ComponentSystemType.CombatProjectileSpawn,
          ComponentSystemType.SpatialSimulation),
      EcsCoordinationRule.RequiresReason(ComponentSystemType.SpatialSimulation));
  EcsServer governed = EcsServer.Create(
      world,
      [
          // 书写顺序故意反过来：段给出的顺序才是权威。
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world),
              reason: "Spatial simulation reads the spawn result of the same tick."),
          new EcsServerSystemRegistration(
              ComponentSystemType.CombatProjectileSpawn,
              new NoopSystem(world),
              reason: "Spawn requests are recorded before simulation.")
      ],
      Plan(1, [ComponentSystemType.CombatProjectileSpawn, ComponentSystemType.SpatialSimulation]),
      rules);
  string governedOrder = string.Join(">", governed.OrderedRegistrationKeys);
  Check(
      "coordination-rules-accept-compliant-schedule",
      governedOrder == "CombatProjectileSpawn>SpatialSimulation" &&
      governed.CoordinationRules.Count == 2,
      $"order={governedOrder} rules={governed.CoordinationRules.Count}");
}

using (ArchWorld world = ArchWorld.Create())
{
  // 规则要求先跑 MovementIntentOwner，而计划把它排在后面：规则必须把这种调度判为违规。
  EcsCoordinationRuleSet rules = EcsCoordinationRuleSet.FromRules(
      EcsCoordinationRule.Before(
          ComponentSystemType.MovementIntentOwner,
          ComponentSystemType.SpatialSimulation));
  EcsServerSchedulingFailureKind? violated = CaptureExceptionWithRules(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.SpatialSimulation,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.MovementIntentOwner,
              new NoopSystem(world))
      ],
      rules);
  Check(
      "coordination-rule-order-violation-is-rejected",
      violated == EcsServerSchedulingFailureKind.CoordinationRuleViolation,
      Describe(violated, "order rule"));
}

using (ArchWorld world = ArchWorld.Create())
{
  EcsCoordinationRuleSet rules = EcsCoordinationRuleSet.FromRules(
      EcsCoordinationRule.RequiresReason(ComponentSystemType.WorldTick));
  EcsServerSchedulingFailureKind? violated = CaptureExceptionWithRules(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldTick,
              new NoopSystem(world))
      ],
      rules);
  Check(
      "coordination-rule-missing-reason-is-rejected",
      violated == EcsServerSchedulingFailureKind.CoordinationRuleViolation,
      Describe(violated, "reason rule"));
}

using (ArchWorld world = ArchWorld.Create())
{
  // 规则点名一个本调度里没注册的正式键，必须被拒绝，而不是被静默跳过。
  EcsCoordinationRuleSet rules = EcsCoordinationRuleSet.FromRules(
      EcsCoordinationRule.RequiresReason(ComponentSystemType.NpcAiIntent));
  EcsServerSchedulingFailureKind? violated = CaptureExceptionWithRules(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldTick,
              new NoopSystem(world))
      ],
      rules);
  Check(
      "coordination-rule-unknown-key-is-rejected",
      violated == EcsServerSchedulingFailureKind.CoordinationRuleViolation,
      Describe(violated, "unknown key"));
}

// 规则种类是封闭集合：阶段规则退役后，那个位置不能被悄悄复用成别的语义。
Check(
    "coordination-rule-kinds-are-closed",
    Enum.GetValues<EcsCoordinationRuleKind>().Length == 2 &&
    !Enum.IsDefined(typeof(EcsCoordinationRuleKind), (byte)1) &&
    EcsCoordinationRuleKind.RequiresReason == (EcsCoordinationRuleKind)2,
    $"kinds=[{string.Join(",", Enum.GetNames<EcsCoordinationRuleKind>())}]");

// ---- 规则构造自校验：同键自比较必须当场拒绝 ----
bool selfRuleRejected = false;
try
{
  _ = EcsCoordinationRule.Before(
      ComponentSystemType.WorldTick,
      ComponentSystemType.WorldTick);
}
catch (ArgumentException)
{
  selfRuleRejected = true;
}

Check(
    "coordination-rule-rejects-self-ordering",
    selfRuleRejected,
    $"rejected={selfRuleRejected}");

// ---- 枚举键是封闭集合：未定义的数值不能成为注册键 ----
bool undefinedKeyRejected = false;
try
{
  using ArchWorld world = ArchWorld.Create();
  _ = new EcsServerSystemRegistration(
      (ComponentSystemType)200,
      new NoopSystem(world));
}
catch (ArgumentOutOfRangeException)
{
  undefinedKeyRejected = true;
}

Check(
    "registration-rejects-undefined-key-value",
    undefinedKeyRejected,
    $"rejected={undefinedKeyRejected}");

// ---- 屏障契约：单 tick 只播放一次，且屏障落在计划给出的位置 ----
using (ArchWorld world = ArchWorld.Create())
{
  ProbeSystem preparation = new(world, "Preparation");
  ProbeSystem simulation = new(world, "Simulation");
  ProbeSystem commit = new(world, "Commit");
  ProbeSystem projection = new(world, "Projection");
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.CommunicationIngressPreparation,
              preparation),
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldTick,
              simulation),
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldInteractionCommit,
              commit),
          new EcsServerSystemRegistration(
              ComponentSystemType.NetworkNpcProjection,
              projection)
      ],
      Plan(
          3,
          [ComponentSystemType.CommunicationIngressPreparation],
          [ComponentSystemType.WorldTick],
          [ComponentSystemType.WorldInteractionCommit],
          [ComponentSystemType.NetworkNpcProjection]));
  server.Initialize();
  server.Update(0L, 1f / 60f);
  EcsServerCommandBuffer? buffer = preparation.Buffer;
  Check(
      "playback-exactly-once",
      buffer is not null &&
      buffer.PlaybackCount == 1 &&
      buffer.IsPlayedBack &&
      !server.IsFaulted,
      $"playbacks={buffer?.PlaybackCount} playedBack={buffer?.IsPlayedBack} " +
      $"faulted={server.IsFaulted}");

  // 屏障必须落在计划给出的位置：屏障前的三段看不到播放，屏障后的投影看到。
  Check(
      "barrier-precedes-the-last-segment",
      preparation.PlayedWhenEntering == false &&
      simulation.PlayedWhenEntering == false &&
      commit.PlayedWhenEntering == false &&
      projection.PlayedWhenEntering == true &&
      server.SegmentPlan.BarrierAfterSegmentIndex == 3,
      $"prep={preparation.PlayedWhenEntering} sim={simulation.PlayedWhenEntering} " +
      $"commit={commit.PlayedWhenEntering} proj={projection.PlayedWhenEntering} " +
      $"barrierAfter={server.SegmentPlan.BarrierAfterSegmentIndex}");
}

// ---- 屏障位来自计划而不是系统个数：同样的注册，换计划就换播放位置 ----
using (ArchWorld world = ArchWorld.Create())
{
  ProbeSystem earliest = new(world, "Earliest");
  ProbeSystem latest = new(world, "Latest");
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.CommunicationIngressPreparation,
              earliest),
          new EcsServerSystemRegistration(
              ComponentSystemType.NetworkNpcProjection,
              latest)
      ],
      Plan(
          1,
          [ComponentSystemType.CommunicationIngressPreparation],
          [ComponentSystemType.NetworkNpcProjection]));
  server.Initialize();
  server.Update(0L, 1f / 60f);
  Check(
      "barrier-position-comes-from-the-plan",
      earliest.PlayedWhenEntering == false &&
      latest.PlayedWhenEntering == true &&
      server.SegmentPlan.BarrierAfterSegmentIndex == 1,
      $"earliest={earliest.PlayedWhenEntering} latest={latest.PlayedWhenEntering} " +
      $"barrierAfter={server.SegmentPlan.BarrierAfterSegmentIndex}");
}

// ---- 屏障之后再写结构：必须立即失败，而不是被末尾的兜底播放掩盖 ----
using (ArchWorld world = ArchWorld.Create())
{
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldInteractionCommit,
              new NoopSystem(world)),
          new EcsServerSystemRegistration(
              ComponentSystemType.NetworkNpcProjection,
              new StructuralWriteSystem(world))
      ],
      Plan(
          1,
          [ComponentSystemType.WorldInteractionCommit],
          [ComponentSystemType.NetworkNpcProjection]));
  server.Initialize();
  string outcome;
  try
  {
    server.Update(0L, 1f / 60f);
    outcome = "no-exception";
  }
  catch (InvalidOperationException exception)
  {
    outcome = exception.Message;
  }

  Check(
      "structural-write-after-barrier-is-rejected",
      outcome.Contains("already been played back", StringComparison.Ordinal) &&
      server.IsFaulted,
      $"message={outcome} faulted={server.IsFaulted}");
}

// ---- 屏障落在最后一段之后仍然只播放一次：不再有"末段兜底"这条路 ----
// 这条是特征断言：计划把屏障放到最后，所有系统都看不到播放，但 tick 结束时缓冲已经播放过，
// 且只播放过一次。它证明兜底播放已被删除——否则这里会出现第二次播放。
using (ArchWorld world = ArchWorld.Create())
{
  ProbeSystem preparation = new(world, "Preparation");
  ProbeSystem simulation = new(world, "Simulation");
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(
              ComponentSystemType.CommunicationIngressPreparation,
              preparation),
          new EcsServerSystemRegistration(
              ComponentSystemType.WorldTick,
              simulation)
      ],
      Plan(
          2,
          [ComponentSystemType.CommunicationIngressPreparation],
          [ComponentSystemType.WorldTick]));
  server.Initialize();
  server.Update(0L, 1f / 60f);
  EcsServerCommandBuffer? buffer = preparation.Buffer;
  bool observed = preparation.PlayedWhenEntering || simulation.PlayedWhenEntering;
  Check(
      "characterization-barrier-at-the-end-still-plays-once",
      buffer is not null && buffer.IsPlayedBack && buffer.PlaybackCount == 1 && !observed,
      $"playbacks={buffer?.PlaybackCount} playedBack={buffer?.IsPlayedBack} " +
      $"observedBySystem={observed}");
}


// ---- 屏障契约：写者必须在屏障前，新实体读者必须在屏障后 ----
// 这三条是 §12 的 A1/A2：写错了不会在运行期报错，只会静默丢实体或读到上一 tick 的世界。
EcsSegmentPlan<ComponentSystemType> productionLike = Plan(
    3,
    [ComponentSystemType.CommunicationIngressPreparation],
    [ComponentSystemType.EntitySpawn],
    [ComponentSystemType.CombatPlayerDeathRespawn],
    [ComponentSystemType.NetworkNpcProjection]);

bool contractAccepted = true;
string contractMessage = "accepted";
try
{
  EcsBarrierContract.Validate(
      productionLike,
      structuralWriters:
      [
          ComponentSystemType.CommunicationIngressPreparation,
          ComponentSystemType.EntitySpawn,
          ComponentSystemType.CombatPlayerDeathRespawn,
      ],
      freshEntityReaders: [ComponentSystemType.NetworkNpcProjection]);
}
catch (EcsServerSchedulingException exception)
{
  contractAccepted = false;
  contractMessage = $"{exception.Kind}: {exception.Message}";
}

Check(
    "barrier-contract-accepts-the-production-layout",
    contractAccepted,
    contractMessage);

// 写者被放到屏障之后：它的结构变更永远不会被播放。
EcsSegmentPlan<ComponentSystemType> lateWriter = Plan(
    1,
    [ComponentSystemType.CommunicationIngressPreparation],
    [ComponentSystemType.EntitySpawn]);

EcsServerSchedulingFailureKind? lateWriterKind = null;
string lateWriterMessage = "no-exception";
try
{
  EcsBarrierContract.Validate(
      lateWriter,
      structuralWriters: [ComponentSystemType.EntitySpawn],
      freshEntityReaders: []);
}
catch (EcsServerSchedulingException exception)
{
  lateWriterKind = exception.Kind;
  lateWriterMessage = exception.Message;
}

Check(
    "barrier-contract-rejects-a-writer-after-the-barrier",
    lateWriterKind == EcsServerSchedulingFailureKind.BarrierViolation &&
    lateWriterMessage.Contains("EntitySpawn", StringComparison.Ordinal),
    lateWriterMessage);

// 读者被放到屏障之前：它看不到本 tick 创建的实体。
EcsSegmentPlan<ComponentSystemType> earlyReader = Plan(
    1,
    [ComponentSystemType.NetworkNpcProjection],
    [ComponentSystemType.EntitySpawn]);

EcsServerSchedulingFailureKind? earlyReaderKind = null;
string earlyReaderMessage = "no-exception";
try
{
  EcsBarrierContract.Validate(
      earlyReader,
      structuralWriters: [ComponentSystemType.EntitySpawn],
      freshEntityReaders: [ComponentSystemType.NetworkNpcProjection]);
}
catch (EcsServerSchedulingException exception)
{
  earlyReaderKind = exception.Kind;
  earlyReaderMessage = exception.Message;
}

Check(
    "barrier-contract-rejects-a-reader-before-the-barrier",
    earlyReaderKind == EcsServerSchedulingFailureKind.BarrierViolation &&
    earlyReaderMessage.Contains("NetworkNpcProjection", StringComparison.Ordinal),
    earlyReaderMessage);

// 负向用例（P7-6 前半）：把一个真的会建/毁实体的系统从写者集合里去掉，断言 A1 不会误报 ——
// 说明这条断言有载荷，去掉即失效，而不是"永远通过"。
bool noWriterListAccepted = true;
try
{
  EcsBarrierContract.Validate(
      Plan(
          1,
          [ComponentSystemType.CommunicationIngressPreparation],
          [ComponentSystemType.NetworkNpcProjection]),
      structuralWriters: [],
      freshEntityReaders: [ComponentSystemType.NetworkNpcProjection]);
}
catch (EcsServerSchedulingException)
{
  noWriterListAccepted = false;
}

Check(
    "barrier-contract-does-not-fire-without-the-writer-declaration",
    noWriterListAccepted,
    $"accepted={noWriterListAccepted}");

// 负向用例（P7-6 后半）：把 CommunicationIngressPreparation 挪到投影段，写者集合仍包含它 → 必须报错。
EcsServerSchedulingFailureKind? movedIngressKind = null;
string movedIngressMessage = "no-exception";
try
{
  EcsBarrierContract.Validate(
      Plan(
          1,
          [ComponentSystemType.WorldTick],
          [ComponentSystemType.CommunicationIngressPreparation]),
      structuralWriters: [ComponentSystemType.CommunicationIngressPreparation],
      freshEntityReaders: []);
}
catch (EcsServerSchedulingException exception)
{
  movedIngressKind = exception.Kind;
  movedIngressMessage = exception.Message;
}

Check(
    "barrier-contract-rejects-a-moved-ingress-preparation",
    movedIngressKind == EcsServerSchedulingFailureKind.BarrierViolation &&
    movedIngressMessage.Contains("CommunicationIngressPreparation", StringComparison.Ordinal),
    movedIngressMessage);

// 写者/读者不在计划里：同样是构造期失败，而不是被静默跳过。
EcsServerSchedulingFailureKind? unknownWriterKind = null;
try
{
  EcsBarrierContract.Validate(
      Plan(1, [ComponentSystemType.WorldTick]),
      structuralWriters: [ComponentSystemType.ChatDomain],
      freshEntityReaders: []);
}
catch (EcsServerSchedulingException exception)
{
  unknownWriterKind = exception.Kind;
}

Check(
    "barrier-contract-rejects-a-role-outside-the-plan",
    unknownWriterKind == EcsServerSchedulingFailureKind.BarrierViolation,
    Describe(unknownWriterKind, "role outside the plan"));


// ---- 角色声明位：写者/读者必须由注册自己说出来，而不是另存一份名单 ----
using (ArchWorld world = ArchWorld.Create())
{
  EcsServerSystemRegistration writer = new(
      ComponentSystemType.EntitySpawn,
      new NoopSystem(world),
      structurallyWrites: true);
  EcsServerSystemRegistration reader = new(
      ComponentSystemType.NetworkNpcProjection,
      new NoopSystem(world),
      readsFreshEntities: true);
  EcsServerSystemRegistration plain = new(
      ComponentSystemType.WorldTick,
      new NoopSystem(world));

  Check(
      "registration-carries-the-structural-roles",
      writer.StructurallyWrites && !writer.ReadsFreshEntities &&
      reader.ReadsFreshEntities && !reader.StructurallyWrites &&
      !plain.StructurallyWrites && !plain.ReadsFreshEntities,
      $"writer={writer.StructurallyWrites}/{writer.ReadsFreshEntities} " +
      $"reader={reader.ReadsFreshEntities}/{reader.StructurallyWrites} " +
      $"plain={plain.StructurallyWrites}/{plain.ReadsFreshEntities}");
}

// ---- 段计时：每段各记一次，且只记自己那一段 ----
using (ArchWorld world = ArchWorld.Create())
{
  SlowSystem slow = new(world, 6);
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(ComponentSystemType.CommunicationIngressPreparation, slow),
          new EcsServerSystemRegistration(ComponentSystemType.WorldTick, new NoopSystem(world)),
      ],
      Plan(
          1,
          [ComponentSystemType.CommunicationIngressPreparation],
          [ComponentSystemType.WorldTick]));
  server.Initialize();
  server.Update(0L, 1f / 60f);
  IReadOnlyList<double> milliseconds = server.SegmentMilliseconds;
  string slowest = string.Join(" ", server.DescribeSlowestSegments());
  Check(
      "segment-timing-is-recorded-per-segment",
      milliseconds.Count == 2 &&
      milliseconds[0] > 0.5 &&
      milliseconds[1] < milliseconds[0] &&
      slowest.StartsWith("0::", StringComparison.Ordinal) &&
      slowest.Contains("ms", StringComparison.Ordinal),
      $"seg0={milliseconds[0]:F2} seg1={milliseconds[1]:F2} slowest=[{slowest}]");
}

// ---- 失败归因：异常消息里必须点名失败的系统键 ----
using (ArchWorld world = ArchWorld.Create())
{
  EcsServer server = EcsServer.Create(
      world,
      [
          new EcsServerSystemRegistration(ComponentSystemType.WorldTick, new ThrowingSystem(world)),
          new EcsServerSystemRegistration(ComponentSystemType.NetworkNpcProjection, new NoopSystem(world)),
      ],
      Plan(
          1,
          [ComponentSystemType.WorldTick],
          [ComponentSystemType.NetworkNpcProjection]));
  server.Initialize();
  string message = "no-exception";
  try
  {
    server.Update(0L, 1f / 60f);
  }
  catch (InvalidOperationException exception)
  {
    message = exception.Message;
  }

  Check(
      "failed-system-is-named-in-the-exception",
      message.Contains("WorldTick", StringComparison.Ordinal) &&
      message.Contains("tick 0", StringComparison.Ordinal) &&
      server.IsFaulted,
      $"message={message} faulted={server.IsFaulted}");
}

Console.WriteLine();
Console.WriteLine(
    failures == 0
        ? "PASS: segments decide the order, the barrier runs once where the plan puts it, " +
          "plans, coordination rules and the barrier role contract reject bad schedules."
        : $"FAIL: {failures} check(s) failed.");
return failures == 0 ? 0 : 1;

sealed class NoopSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public NoopSystem(ArchWorld world) : base(world)
  {
  }

  public override void Update(in EcsServerTickContext context)
  {
  }
}

sealed class CountingSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public CountingSystem(ArchWorld world) : base(world)
  {
  }

  public static int Ticks { get; set; }

  public override void Update(in EcsServerTickContext context)
  {
    Ticks++;
  }
}

/// <summary>把"我跑过了"写进共享日志，用于断言屏障与段的先后。</summary>
sealed class LogSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly List<string> _log;

  public LogSystem(ArchWorld world, string label, List<string> log) : base(world)
  {
    Label = label;
    _log = log;
  }

  public string Label { get; }

  public override void Update(in EcsServerTickContext context)
  {
    _log.Add(Label);
  }
}

/// <summary>记录进入本系统时结构缓冲是否已经播放过，并留下缓冲引用供事后清点调用次数。</summary>
sealed class ProbeSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public ProbeSystem(ArchWorld world, string label) : base(world)
  {
    Label = label;
  }

  public string Label { get; }

  public bool PlayedWhenEntering { get; private set; }

  public EcsServerCommandBuffer? Buffer { get; private set; }

  public override void Update(in EcsServerTickContext context)
  {
    Buffer = context.Commands;
    PlayedWhenEntering = context.Commands?.IsPlayedBack ?? false;
  }
}

/// <summary>占用一段固定时间的系统：用于断言按段计时落在自己那一段上。</summary>
sealed class SlowSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly int _spin;

  public SlowSystem(ArchWorld world, int spin) : base(world)
  {
    _spin = spin;
  }

  public override void Update(in EcsServerTickContext context)
  {
    Thread.SpinWait(_spin * 20000);
  }
}

/// <summary>总是抛异常的系统：用于断言失败归因点名了它。</summary>
sealed class ThrowingSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public ThrowingSystem(ArchWorld world) : base(world)
  {
  }

  public override void Update(in EcsServerTickContext context)
  {
    throw new InvalidOperationException("deliberate failure for the attribution probe.");
  }
}

/// <summary>屏障之后再写结构的越界系统：用于证明越界会立即失败。</summary>
sealed class StructuralWriteSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public StructuralWriteSystem(ArchWorld world) : base(world)
  {
  }

  public override void Update(in EcsServerTickContext context)
  {
    context.CommandBuffer.Create();
  }
}
