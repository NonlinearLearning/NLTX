using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 49 键执行序的金基线探针。
//
// 固定五件事：
//   1. 生产注册的**执行序**（段优先、段内声明序）逐项等于冻结的金序列；
//   2. 每个键恰好出现一次，且都是 ComponentSystemType 的定义成员；
//   3. 四段各自是一段连续区间（7 / 24 / 14 / 4）——阶段被外置成段之后，这条从"阶段"改为"段"；
//   4. 屏障落在第 3 段之后：前三段在屏障前跑，投影段在屏障后跑；
//   5. 分层基线（compiled 模式）也是冻结的：49 个节点、9 层、屏障在第 8 层之前。
//      segmented 与 compiled 各自冻结，两者的差异由位移报告逐行解释。
//
// 为什么这里另存一份 49 键：EcsServerRegistrationOrder.Declared 是组合根启动时自检的活表，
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
    // Preparation (7)
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.CommunicationSessionTick,
    ComponentSystemType.CombatProjectileSpawn,
    ComponentSystemType.CombatProjectileTargetAcquisition,
    ComponentSystemType.CombatProjectileAiMovement,
    ComponentSystemType.ProjectileItemUseSpawn,
    ComponentSystemType.CombatProjectileEmissionDrain,

    // Simulation (24)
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

    // Commit (14)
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

    // Projection (4)
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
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
    "ordered-keys-are-49-defined-and-distinct",
    declared.Length == EcsServerRegistrationOrder.Count &&
    declared.Length == 49 &&
    declared.Distinct().Count() == 49 &&
    declared.All(Enum.IsDefined),
    $"count={declared.Length} distinct={declared.Distinct().Count()}");

// 每段必须是一段连续区间：段能表达执行序、屏障能落在段之间，都建立在这一条上。
int[] expectedPerSegment = [7, 24, 14, 4];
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


// ---- 5. 分层基线：用 DataFlow 与角色集合复算一遍编译产出 ----
// 这条把 compiled 模式的形状钉住：谁改了读写声明、谁是结构写者、谁是投影读者，都会在这里变。
ComponentSystemType[] writers =
[
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.CombatProjectileSpawn,
    ComponentSystemType.ProjectileItemUseSpawn,
    ComponentSystemType.EntitySpawn,
    ComponentSystemType.CombatProjectileTermination,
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

Check(
    "compiled-baseline-is-frozen",
    layered.WaveCount == 9 &&
    compiledPlan.SegmentCount == 9 &&
    compiledPlan.BarrierAfterSegmentIndex == 8 &&
    edges.Count == 65,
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

// 覆盖率门禁的输入也必须冻结：45/49 有声明，剩下 4 个是确实没有组件级读写的那 4 个。
ComponentSystemType[] undeclared =
    [.. EcsServerRegistrationOrder.Declared.Where(k =>
    {
      (IReadOnlyList<Type> reads, IReadOnlyList<Type> writes) = EcsServerRegistrationOrder.DataFlow[k];
      return reads.Count == 0 && writes.Count == 0;
    })];

Check(
    "declaration-coverage-is-frozen",
    undeclared.Length == 4 &&
    undeclared.Contains(ComponentSystemType.WorldTick) &&
    undeclared.Contains(ComponentSystemType.NetworkNpcProjection) &&
    undeclared.Contains(ComponentSystemType.NetworkWorldProjection) &&
    undeclared.Contains(ComponentSystemType.CommunicationOutboundProjection) &&
    EcsServerRegistrationOrder.DataFlow.Count == 49,
    $"undeclared={string.Join(",", undeclared)} entries={EcsServerRegistrationOrder.DataFlow.Count}");

Console.WriteLine();
Console.WriteLine(
    failures == 0
        ? "PASS: the 49-key execution order is frozen, distinct, and grouped into four " +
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
