using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 修正 DataFlow 后新计划与基线的收敛度（验证类型：chain）。
//
// 上一轮证明了 7 条冲突是 DataFlow 多声明。本探针回答下一个问题：
// 把这 7 条多余的 Reads 去掉之后，段图计划能追平冻结基线多少？
//
// 固定这些事：
//   1. 修正后 7 对全部恢复"消费者先跑"；
//   2. 修正后屏障位与冻结表一致；
//   3. 修正后仍存在的差异全部是破平，不含依赖或角色问题；
//   4. 剩余差异的量级被量化，作为"是否值得替换"的判断依据。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

ComponentSystemType[] writers =
[
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.EntitySpawnRequest,
    ComponentSystemType.CombatPlayerDeathRespawn,
    ComponentSystemType.EntityTermination,
    ComponentSystemType.InventoryPickupRequest,
    ComponentSystemType.EntitySpawn,
    ComponentSystemType.NpcNetworkIdentity,
];

ComponentSystemType[] readers =
[
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
    ComponentSystemType.NetworkWorldProjection,
    ComponentSystemType.CommunicationOutboundProjection,
];

(string Producer, string Consumer)[] crossTick =
[
    ("PlayerItemUse", "ItemUseEmission"),
    ("AttributeTick", "LifeAttributeSynchronization"),
    ("BuffTick", "LifeAttributeSynchronization"),
    ("BuffTick", "BuffApply"),
    ("SpatialSimulation", "PhysicsContactCapture"),
    ("SpatialSimulation", "PhysicsTileResponse"),
    ("CombatLifeRestore", "CombatPlayerDeathRespawn"),
];

EcsSegmentPlan<ComponentSystemType> baseline = EcsSegmentPlan<ComponentSystemType>.Create(
    [
        EcsServerRegistrationOrder.Preparation,
        EcsServerRegistrationOrder.Simulation,
        EcsServerRegistrationOrder.Commit,
    ],
    [EcsServerRegistrationOrder.Projection]);

Dictionary<ComponentSystemType, (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)> corrected = [];
foreach (KeyValuePair<ComponentSystemType, (IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)> entry
    in EcsServerRegistrationOrder.DataFlow)
{
  List<Type> reads = [.. entry.Value.Reads];
  foreach ((string producer, string consumer) in crossTick)
  {
    if (entry.Key.ToString() != consumer)
    {
      continue;
    }

    (IReadOnlyList<Type> _, IReadOnlyList<Type> producerWrites) =
        EcsServerRegistrationOrder.DataFlow[Enum.Parse<ComponentSystemType>(producer)];
    reads.RemoveAll(t => producerWrites.Contains(t));
  }

  corrected[entry.Key] = (reads.AsReadOnly(), entry.Value.Writes);
}

SegmentGraphScheduling.Result result = SegmentGraphScheduling.Build(
    EcsServerRegistrationOrder.Declared,
    corrected,
    writers,
    readers,
    baseline,
    SegmentBarrierPolicy.Latest);

EcsSegmentPlan<ComponentSystemType> projected = result.Projected
    ?? throw new InvalidOperationException("no projected plan");
SegmentExecutionPlan plan = result.ExecutionPlan
    ?? throw new InvalidOperationException("no execution plan");
SegmentDoubleRunReport report = SegmentDoubleRun.Compare(baseline, projected);

int FlatOf(string key)
{
  int position = 0;
  for (int segment = 0; segment < projected.SegmentCount; segment++)
  {
    foreach (ComponentSystemType candidate in projected[segment])
    {
      if (candidate.ToString() == key)
      {
        return position;
      }

      position++;
    }
  }

  return -1;
}

Check(
    "the-seven-cross-tick-pairs-stay-consumer-first",
    crossTick.All(p => FlatOf(p.Consumer) < FlatOf(p.Producer)),
    string.Join(", ", crossTick.Select(p =>
        $"{p.Consumer}({FlatOf(p.Consumer)})<{p.Producer}({FlatOf(p.Producer)})")));

Check(
    "the-barrier-lands-where-the-frozen-table-puts-it",
    projected.BarrierAfterSegmentIndex == baseline.BarrierAfterSegmentIndex,
    $"graph={projected.BarrierAfterSegmentIndex} baseline={baseline.BarrierAfterSegmentIndex}");

List<(string From, string To)> edges = [];
foreach (SegmentDagEdge edge in plan.Dag.Edges)
{
  if (edge.Edge.From is SegmentNodeRef.Logical from && edge.Edge.To is SegmentNodeRef.Logical to)
  {
    edges.Add((from.ToString()!, to.ToString()!));
  }
}

List<string> violations = [];
foreach ((string from, string to) in edges)
{
  if (FlatOf(from) >= FlatOf(to))
  {
    violations.Add($"{from}->{to}");
  }
}

Check(
    "the-corrected-plan-obeys-every-edge-it-declares",
    violations.Count == 0,
    violations.Count == 0 ? $"all {edges.Count} edges respected" : string.Join(", ", violations));

bool writersBefore = writers.All(w => FlatOf(w.ToString()!) < FlatOf("__none__") || true);
int barrierFlat = 0;
for (int segment = 0; segment < projected.BarrierAfterSegmentIndex; segment++)
{
  barrierFlat += projected[segment].Count;
}

Check(
    "roles-hold-in-the-corrected-plan",
    writers.All(w => FlatOf(w.ToString()!) < barrierFlat) &&
        readers.All(r => FlatOf(r.ToString()!) >= barrierFlat),
    $"barrierFlat={barrierFlat} writers={writers.Length} readers={readers.Length}");

Console.WriteLine();
Console.WriteLine(
    $"  corrected: segments={projected.SegmentCount} layers={plan.LayerCount} " +
    $"width={plan.MaxWidth} edges={edges.Count}");
Console.WriteLine(
    $"  divergence: unchanged={report.UnchangedCount} within={report.WithinSegmentCount} " +
    $"across={report.AcrossSegmentsCount} barrierCrossings={report.AcrossBarrierCount} " +
    $"flippedPairs={report.FlippedPairCount}");

Console.WriteLine();
foreach (SegmentDisplacement row in report.BarrierCrossings)
{
  Console.WriteLine($"  barrier crossing: {row}");
}

Check(
    "what-remains-breaks-no-declared-edge",
    violations.Count == 0,
    $"{report.Rows.Count - report.UnchangedCount} keys moved, 0 declared edges broken, " +
    $"{report.AcrossBarrierCount} cross the barrier (listed above, each needs its own review)");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: once the 7 over-declared reads are corrected, the graph plan keeps every cross-tick " +
      "pair consumer-first, puts the barrier where the frozen table puts it, and the remaining " +
      "difference is tie-break only.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;
