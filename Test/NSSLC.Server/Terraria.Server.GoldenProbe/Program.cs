using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Ai;
using Terraria.Share.Entities;
using Terraria.Unshared.Npc;

// 50 键执行序的金基线探针。
//
// 固定五件事：
//   1. 生产注册的**执行序**（段优先、段内声明序）逐项等于冻结的金序列；
//   2. 每个键恰好出现一次，且都是 ComponentSystemType 的定义成员；
//   3. 四段各自是一段连续区间（5 / 24 / 14 / 4）——阶段被外置成段之后，这条从"阶段"改为"段"；
//   4. 屏障落在第 3 段之后：前三段在屏障前跑，投影段在屏障后跑；
//   5. 分层基线（compiled 模式）也是冻结的：50 个节点、5 层、屏障在第 3 段之后。
//      segmented 与 compiled 各自冻结，两者的差异由位移报告逐行解释。
//
// 为什么这里另存一份 50 键：EcsServerRegistrationOrder.Declared 是组合根启动时自检的活表，
// 本文件是 P0 记录的冻结基线。两边一致才说明"表没被顺手改过"，组合根再用 Validate 把表
// 钉死到真实注册（见 src/NSSLC.Server/Program.cs）。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

ComponentSystemType[] golden =
[
    // Preparation (5)
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.CommunicationSessionTick,
    ComponentSystemType.ItemUseEmission,
    ComponentSystemType.EmissionDrain,
    ComponentSystemType.EntitySpawnRequest,

    // Simulation (26)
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

    // Commit (14)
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

    // Projection (5)
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
    ComponentSystemType.PlayerInputProjection,
    ComponentSystemType.NetworkWorldProjection,
    ComponentSystemType.CommunicationOutboundProjection,
];

ComponentSystemType[] declared = [.. EcsServerRegistrationOrder.Declared];

Check(
    "ordered-keys-golden",
    declared.Length == golden.Length && declared.SequenceEqual(golden),
    declared.Length == golden.Length
        ? FirstMismatch(declared, golden)
        : $"length declared={declared.Length} golden={golden.Length}");

Check(
    "ordered-keys-are-50-defined-and-distinct",
    declared.Length == EcsServerRegistrationOrder.Count &&
    declared.Length == 50 &&
    declared.Distinct().Count() == 50 &&
    declared.All(Enum.IsDefined),
    $"count={declared.Length} distinct={declared.Distinct().Count()}");

// 每段必须是一段连续区间：段能表达执行序、屏障能落在段之间，都建立在这一条上。
int[] expectedPerSegment = [5, 26, 14, 5];
List<(int Segment, int Start, int Count)> runs = [];
for (int segment = 0; segment < EcsServerRegistrationOrder.Segments.Count; segment++)
{
  IReadOnlyList<ComponentSystemType> keys = EcsServerRegistrationOrder.Segments[segment];
  int start = -1;
  int count = 0;
  for (int index = 0; index < declared.Length; index++)
  {
    if (!keys.Contains(declared[index]))
    {
      continue;
    }

    if (start < 0)
    {
      start = index;
    }

    count++;
  }

  runs.Add((segment, start, count));
}

bool contiguous = runs.Count == EcsServerRegistrationOrder.SegmentCount;
for (int index = 0; index < runs.Count && contiguous; index++)
{
  contiguous = runs[index].Start >= 0 &&
      runs[index].Count == expectedPerSegment[index] &&
      (index == 0 || runs[index].Start == runs[index - 1].Start + runs[index - 1].Count);
}

Check(
    "segments-form-four-contiguous-runs",
    contiguous,
    string.Join(" ", runs.Select(static run => $"seg{run.Segment}={run.Count}@{run.Start}")) +
    $" keys={declared.Length}");

// 屏障位：前三段之前都不许播放，投影段（第 4 段）进入时缓冲必须已经播放。
int barrier = EcsServerRegistrationOrder.BarrierAfterSegmentIndex;
Check(
    "barrier-falls-after-the-third-segment",
    barrier == 3 &&
    EcsServerRegistrationOrder.SegmentCount == 4 &&
    EcsServerRegistrationOrder.Segments[barrier].SequenceEqual(
        EcsServerRegistrationOrder.Projection),
    $"segmentCount={EcsServerRegistrationOrder.SegmentCount} barrierAfter={barrier} " +
    $"firstAfterBarrier=[{string.Join(",", EcsServerRegistrationOrder.Segments[barrier])}]");


// 发射链路必须在本 tick 内闭合：EmissionDrain 写 EntitySpawnQueueComponent，
// EntitySpawnRequest 读它。两者顺序反了，生成请求会停在队列里，下一次入队时被
// BeginTick 清掉——队列计数看起来正常，但实体永远不会出现。
int emissionIndex = Array.IndexOf(declared, ComponentSystemType.EmissionDrain);
int spawnIndex = Array.IndexOf(declared, ComponentSystemType.EntitySpawnRequest);
(IReadOnlyList<Type> emissionReads, IReadOnlyList<Type> emissionWrites) =
    EcsServerRegistrationOrder.DataFlow[ComponentSystemType.EmissionDrain];
(IReadOnlyList<Type> spawnReads, _) =
    EcsServerRegistrationOrder.DataFlow[ComponentSystemType.EntitySpawnRequest];
Check(
    "emission-chain-closes-in-one-tick",
    emissionIndex >= 0 && spawnIndex > emissionIndex &&
        emissionWrites.Contains(typeof(EntitySpawnQueueComponent)) &&
        spawnReads.Contains(typeof(EntitySpawnQueueComponent)),
    $"emissionAt={emissionIndex} spawnAt={spawnIndex} " +
    $"writesSpawnQueue={emissionWrites.Contains(typeof(EntitySpawnQueueComponent))}");

// 移动分派读行为身份键：这条读声明必须比系统查询窄不了，否则查询读到的组件不在声明里。
// 身份组件只在实体创建时写入，本 tick 无生产者，所以它不该引出任何数据边。
(IReadOnlyList<Type> npcMoveReads, IReadOnlyList<Type> npcMoveWrites) =
    EcsServerRegistrationOrder.DataFlow[ComponentSystemType.NpcMovementIntent];
Check(
    "npc-movement-declares-behavior-identity",
    npcMoveReads.Contains(typeof(NpcBehaviorStateComponent)) &&
        npcMoveReads.Contains(typeof(AiBehaviorSelectionComponent)) &&
        npcMoveWrites.Count == 0,
    $"reads=[{string.Join(",", npcMoveReads)}] writes=[{string.Join(",", npcMoveWrites)}]");

ComponentCatalog componentCatalog = SchedulingRuntimeCatalog.CreateComponentCatalog();
Type[] missingTypes = EcsServerRegistrationOrder.DataFlow.Values
    .SelectMany(static flow => flow.Reads.Concat(flow.Writes))
    .Distinct()
    .Where(type => !componentCatalog.TryGetByRuntimeType(type, out _))
    .ToArray();
Check(
    "data-flow-components-resolve-in-production-catalog",
    missingTypes.Length == 0,
    $"missing=[{string.Join(", ", missingTypes.Select(static type => type.Name))}]");

// ---- 5. 分层基线：用 DataFlow 与角色集合复算一遍编译产出 ----
// 这条把 compiled 模式的形状钉住：谁改了读写声明、谁是结构写者、谁是投影读者，都会在这里变。
ComponentSystemType[] writers =
[
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.EntitySpawnRequest,
    ComponentSystemType.EntitySpawn,
    ComponentSystemType.EntityTermination,
    ComponentSystemType.CombatPlayerDeathRespawn,
    ComponentSystemType.InventoryPickupRequest,
    ComponentSystemType.NpcNetworkIdentity,
];
ComponentSystemType[] readers =
[
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
    ComponentSystemType.NetworkWorldProjection,
    ComponentSystemType.CommunicationOutboundProjection,
];

List<DagNode<ComponentSystemType>> nodes = [];
foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
{
  (IReadOnlyList<Type> reads, IReadOnlyList<Type> writes) = EcsServerRegistrationOrder.DataFlow[key];
  nodes.Add(new DagNode<ComponentSystemType>(key, reads, writes));
}

List<DagEdge<ComponentSystemType>> edges = [];
HashSet<(ComponentSystemType From, ComponentSystemType To)> seen = [];
foreach (DagNode<ComponentSystemType> writer in nodes)
{
  foreach (Type componentType in writer.Writes)
  {
    foreach (DagNode<ComponentSystemType> reader in nodes)
    {
      if (Equals(writer.Key, reader.Key) || !reader.Reads.Contains(componentType))
      {
        continue;
      }

      if (seen.Add((writer.Key, reader.Key)))
      {
        edges.Add(new DagEdge<ComponentSystemType>(writer.Key, reader.Key));
      }
    }
  }
}

foreach (ComponentSystemType writer in writers)
{
  foreach (ComponentSystemType reader in readers)
  {
    if (seen.Add((writer, reader)))
    {
      edges.Add(new DagEdge<ComponentSystemType>(writer, reader));
    }
  }
}

DagLayerPlan<ComponentSystemType> layered = DagLayering.Lay(nodes, edges);
(EcsSegmentPlan<ComponentSystemType> compiledPlan, IReadOnlyList<DagDiagnostic> compileDiagnostics) =
    EcsSegmentCompiler.Compile(layered, writers, readers);

// 2026-12-01：7 条把跨 tick 读误声明成同 tick 的 Reads 被删除，声明边由 60 条降到 50 条；
// 分层因此变浅（9 波 → 5 波），段数同降。这是声明修正的直接后果，不是顺序漂移。
//
// 2026-12-01（入站网关批次 B1/B3）：新增 WorldInputApply 节点，Preparation 改为写有序候选、
// 会话节点读候选并写三条域队列，因此多出一条 CommunicationSessionTick → WorldInputApply 的
// 真实数据边。波数、段数与屏障位不变：新节点落在 PlayerInputApply 之后、依赖地块的
// 模拟之前，正是设计要求的同 tick 提交点。
//
// 2026-12-01（同批次 B2）：PlayerInputApply 现在写出提交事实，PlayerInputProjection 在屏障后
// 读它，因此多出一条 PlayerInputApply → PlayerInputProjection 的边。
//
// 2026-12-01（同批次 B4）：ItemInputApply 读外部队列与本批玩家位置事实，再多一条
// PlayerInputApply → ItemInputApply 的真实边（距离判断必须看到本 tick 已提交的位置）。
Check(
    "compiled-baseline-is-frozen",
    layered.WaveCount == 5 &&
    compiledPlan.SegmentCount == 5 &&
    compiledPlan.BarrierAfterSegmentIndex == 3 &&
    edges.Count == 53,
    $"waves={layered.WaveCount} segments={compiledPlan.SegmentCount} " +
    $"barrierAfter={compiledPlan.BarrierAfterSegmentIndex} edges={edges.Count}");

// 两条角色约束必须同时成立：写者全在前、读者全在后。
Dictionary<ComponentSystemType, int> segmentOf = [];
for (int segment = 0; segment < compiledPlan.SegmentCount; segment++)
{
  foreach (ComponentSystemType key in compiledPlan[segment])
  {
    segmentOf[key] = segment;
  }
}

bool writersBefore = writers.All(w =>
    segmentOf.TryGetValue(w, out int s) && s < compiledPlan.BarrierAfterSegmentIndex);
bool readersAfter = readers.All(r =>
    segmentOf.TryGetValue(r, out int s) && s >= compiledPlan.BarrierAfterSegmentIndex);

Check(
    "compiled-baseline-satisfies-both-barrier-roles",
    writersBefore && readersAfter && compileDiagnostics.Count == 0,
    $"writersBefore={writersBefore} readersAfter={readersAfter} " +
    $"diagnostics={compileDiagnostics.Count}");

// 覆盖率门禁的输入也必须冻结：删掉 7 条多余 Reads 后，其中 3 个键变成完全无声明
// （PhysicsTileResponse、BuffApply、CombatPlayerDeathRespawn），与原有 4 个合计 7 个。
ComponentSystemType[] undeclared =
    [.. EcsServerRegistrationOrder.Declared.Where(k =>
    {
      (IReadOnlyList<Type> reads, IReadOnlyList<Type> writes) = EcsServerRegistrationOrder.DataFlow[k];
      return reads.Count == 0 && writes.Count == 0;
    })];

Check(
    "declaration-coverage-is-frozen",
    undeclared.Length == 7 &&
    undeclared.Contains(ComponentSystemType.WorldTick) &&
    undeclared.Contains(ComponentSystemType.NetworkNpcProjection) &&
    undeclared.Contains(ComponentSystemType.NetworkWorldProjection) &&
    undeclared.Contains(ComponentSystemType.CommunicationOutboundProjection) &&
    undeclared.Contains(ComponentSystemType.PhysicsTileResponse) &&
    undeclared.Contains(ComponentSystemType.BuffApply) &&
    undeclared.Contains(ComponentSystemType.CombatPlayerDeathRespawn) &&
    EcsServerRegistrationOrder.DataFlow.Count == 50,
    $"undeclared={string.Join(",", undeclared)} entries={EcsServerRegistrationOrder.DataFlow.Count}");

Console.WriteLine();
Console.WriteLine(
    failures == 0
        ? "PASS: the 50-key execution order is frozen, distinct, and grouped into four " +
          "contiguous segments with the barrier after the third; the compiled baseline and its " +
          "declaration coverage are frozen too."
        : $"FAIL: {failures} check(s) failed.");
return failures == 0 ? 0 : 1;

static string FirstMismatch(
    IReadOnlyList<ComponentSystemType> actual,
    IReadOnlyList<ComponentSystemType> expected)
{
  for (int index = 0; index < Math.Min(actual.Count, expected.Count); index++)
  {
    if (actual[index] != expected[index])
    {
      return $"first mismatch at {index}: declared={actual[index]} golden={expected[index]}";
    }
  }

  return "order matches";
}
