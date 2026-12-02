using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 双 DAG 双跑差异报告（验证类型：chain）。
//
// 固定这些事：
//   1. 同一份 47 个生产注册，旧 segmented 基线与新段图计划各自给出完整计划；
//   2. 逐键比较段位/层内位/两侧屏障位置，输出位移与分类；
//   3. 每个已登记差异都要有判定：违反声明的依赖边 = 缺陷；只改破平位置 = 预期变化；
//   4. 结构写者越到屏障之后、新实体读者越到屏障之前 = 缺陷，不是"预期变化"；
//   5. 计划宽度、层数、段数、边数与执行耗时可观测；
//   6. 本批不采纳：旧基线仍跑，退出决策留给评审（计划 §5/§6 的门禁）。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

// B5 双跑显式选择最晚合法屏障位：替换计划时应改变尽可能少的可观察时机。
// 契约里默认也是 Latest；这里写出来是为了让报告能引用一个具名选择。
SegmentBarrierPolicy policy = SegmentBarrierPolicy.Latest;
ComponentSystemType[] writers = [.. EcsServerRegistrationOrder.Declared
    .Where(IsStructuralWriter)];

bool IsStructuralWriter(ComponentSystemType key) =>
    key is ComponentSystemType.CommunicationIngressPreparation   // CommunicationSystemRegistration
        or ComponentSystemType.EntitySpawnRequest                // CombatSystemRegistration
        or ComponentSystemType.CombatPlayerDeathRespawn          // CombatSystemRegistration
        or ComponentSystemType.EntityTermination                 // CombatSystemRegistration
        or ComponentSystemType.InventoryPickupRequest            // Program.BuildRegistrations
        or ComponentSystemType.EntitySpawn                       // Program.BuildRegistrations
        or ComponentSystemType.NpcNetworkIdentity;               // Program.BuildRegistrations

// 生产角色：Program.PartitionRoles 从注册的 structurallyWrites / readsFreshEntities 派生。
// 这里逐条镜像那两处声明（探针建不出真实系统，只能离线复述），漏一个键就会把屏障推错位置。
ComponentSystemType[] readers =
[
    ComponentSystemType.NetworkNpcProjection,
    ComponentSystemType.ChatNetworkProjection,
    ComponentSystemType.NetworkWorldProjection,
    ComponentSystemType.CommunicationOutboundProjection,
];

EcsSegmentPlan<ComponentSystemType> baseline = EcsSegmentPlan<ComponentSystemType>.Create(
    [
        EcsServerRegistrationOrder.Preparation,
        EcsServerRegistrationOrder.Simulation,
        EcsServerRegistrationOrder.Commit,
    ],
    [EcsServerRegistrationOrder.Projection]);

SegmentGraphScheduling.Result bridge = SegmentGraphScheduling.Build(
    EcsServerRegistrationOrder.Declared,
    EcsServerRegistrationOrder.DataFlow,
    writers,
    readers,
    baseline,
    policy);

SegmentExecutionPlan plan = bridge.ExecutionPlan
    ?? throw new InvalidOperationException("the graph produced no execution plan");
EcsSegmentPlan<ComponentSystemType> graphPlan = bridge.Projected
    ?? throw new InvalidOperationException("the graph produced no projected plan");

// ---- 0. 屏障策略是可选的，且两条策略都合法 ----
SegmentGraphScheduling.Result earliestBridge = SegmentGraphScheduling.Build(
    EcsServerRegistrationOrder.Declared,
    EcsServerRegistrationOrder.DataFlow,
    writers,
    readers,
    baseline,
    SegmentBarrierPolicy.Earliest);
EcsSegmentPlan<ComponentSystemType> earliestPlan = earliestBridge.Projected
    ?? throw new InvalidOperationException("no projected plan for the earliest policy");
SegmentDoubleRunReport earliestReport = SegmentDoubleRun.Compare(baseline, earliestPlan);
Console.WriteLine(
    $"  policy: latestBarrierAfter={bridge.Projected!.BarrierAfterSegmentIndex} " +
    $"earliestBarrierAfter={earliestPlan.BarrierAfterSegmentIndex} " +
    $"latestCrossings={SegmentDoubleRun.Compare(baseline, bridge.Projected).AcrossBarrierCount} " +
    $"earliestCrossings={earliestReport.AcrossBarrierCount}");
Check(
    "both-barrier-policies-are-valid-and-ordered",
    earliestPlan.BarrierAfterSegmentIndex <= bridge.Projected!.BarrierAfterSegmentIndex &&
        earliestReport.AcrossBarrierCount >=
            SegmentDoubleRun.Compare(baseline, bridge.Projected).AcrossBarrierCount,
    $"earliest={earliestPlan.BarrierAfterSegmentIndex} latest={bridge.Projected.BarrierAfterSegmentIndex}; " +
    "earlier playback can only push more keys behind it");

// ---- 1. 两套计划都完整 ----
Check(
    "both-plans-name-every-registration-exactly-once",
    baseline.ValidateCoverage([.. EcsServerRegistrationOrder.Declared]).Count == 0 &&
        graphPlan.ValidateCoverage([.. EcsServerRegistrationOrder.Declared]).Count == 0,
    $"baselineSegments={baseline.SegmentCount} graphSegments={graphPlan.SegmentCount}");

// ---- 2/3. 逐键差异与分类 ----
SegmentDoubleRunReport report = SegmentDoubleRun.Compare(baseline, graphPlan);
Console.WriteLine(
    $"  double-run: keys={report.Rows.Count} unchanged={report.UnchangedCount} " +
    $"within={report.WithinSegmentCount} across={report.AcrossSegmentsCount} " +
    $"barrierCrossings={report.AcrossBarrierCount} flippedPairs={report.FlippedPairCount} " +
    $"baselineBarrierAfter={baseline.BarrierAfterSegmentIndex} " +
    $"graphBarrierAfter={graphPlan.BarrierAfterSegmentIndex}");

Check(
    "the-comparison-produces-one-row-per-key",
    report.Rows.Count == EcsServerRegistrationOrder.Count,
    $"rows={report.Rows.Count}");

// ---- 4. 差异判定：依赖边是否仍被遵守 ----
Dictionary<ComponentSystemType, int> graphFlat = [];
int flat = 0;
for (int segment = 0; segment < graphPlan.SegmentCount; segment++)
{
  foreach (ComponentSystemType key in graphPlan[segment])
  {
    graphFlat[key] = flat++;
  }
}

Dictionary<ComponentSystemType, int> baselineFlat = [];
flat = 0;
for (int segment = 0; segment < baseline.SegmentCount; segment++)
{
  foreach (ComponentSystemType key in baseline[segment])
  {
    baselineFlat[key] = flat++;
  }
}

List<(string From, string To)> graphEdges = [];
foreach (SegmentDagEdge edge in plan.Dag.Edges)
{
  if (edge.Edge.From is SegmentNodeRef.Logical from && edge.Edge.To is SegmentNodeRef.Logical to)
  {
    graphEdges.Add((from.ToString(), to.ToString()));
  }
}

List<string> violated = [];
foreach ((string from, string to) in graphEdges)
{
  ComponentSystemType f = Enum.Parse<ComponentSystemType>(from);
  ComponentSystemType t = Enum.Parse<ComponentSystemType>(to);
  if (graphFlat[f] >= graphFlat[t])
  {
    violated.Add($"{f} -> {t} is violated by the graph plan");
  }
}

Check(
    "the-graph-plan-obeys-every-declared-dependency-edge",
    violated.Count == 0,
    violated.Count == 0
        ? $"checked {graphEdges.Count} declared edges"
        : string.Join(" | ", violated));

// 基线是否也遵守同一批边：不遵守的边就是"新计划反而更正确"的证据。
List<string> baselineViolated = [];
foreach ((string from, string to) in graphEdges)
{
  ComponentSystemType f = Enum.Parse<ComponentSystemType>(from);
  ComponentSystemType t = Enum.Parse<ComponentSystemType>(to);
  if (baselineFlat[f] >= baselineFlat[t])
  {
    baselineViolated.Add($"{f} -> {t}");
  }
}

Console.WriteLine(
    $"  baselineViolations={baselineViolated.Count}" +
    (baselineViolated.Count == 0 ? string.Empty : ": " + string.Join(", ", baselineViolated)));

// ---- 5. 屏障角色约束在新计划里必须成立 ----
List<string> barrierDefects = [];
foreach (SegmentDisplacement displacement in report.Rows)
{
  ComponentSystemType key = Enum.Parse<ComponentSystemType>(displacement.Key);
  bool graphBeforeBarrier = displacement.GraphSegment < graphPlan.BarrierAfterSegmentIndex;
  if (writers.Contains(key) && !graphBeforeBarrier)
  {
    barrierDefects.Add($"{key} is a structural writer but runs after the barrier");
  }
}

Check(
    "no-structural-writer-was-moved-behind-the-barrier",
    barrierDefects.Count == 0,
    barrierDefects.Count == 0
        ? $"writers={writers.Length} all before segment {graphPlan.BarrierAfterSegmentIndex}"
        : string.Join(" | ", barrierDefects));

List<string> readerDefects = [];
foreach (SegmentDisplacement displacement in report.Rows)
{
  ComponentSystemType key = Enum.Parse<ComponentSystemType>(displacement.Key);
  if (readers.Contains(key) && displacement.GraphSegment < graphPlan.BarrierAfterSegmentIndex)
  {
    readerDefects.Add($"{key} reads fresh entities but runs before the barrier");
  }
}

Check(
    "no-fresh-entity-reader-was-moved-ahead-of-the-barrier",
    readerDefects.Count == 0,
    readerDefects.Count == 0
        ? $"readers={readers.Length} all at or after segment {graphPlan.BarrierAfterSegmentIndex}"
        : string.Join(" | ", readerDefects));

// ---- 6. 差异分类与退出决策 ----
int movedKeys = report.Rows.Count - report.UnchangedCount;
int tieBreakOnly = report.WithinSegmentCount + report.AcrossSegmentsCount;
Check(
    "every-difference-is-classified",
    violated.Count == 0 && barrierDefects.Count == 0 && readerDefects.Count == 0 &&
        tieBreakOnly + report.AcrossBarrierCount == movedKeys,
    $"{movedKeys} moved: {tieBreakOnly} tie-break only (same partial order), " +
    $"{report.AcrossBarrierCount} cross the barrier (timing change, needs review), " +
    $"{violated.Count} dependency violations, {barrierDefects.Count + readerDefects.Count} role defects");

// 屏障跨越是真实时机变化：基线里 Commit 段在播放之前跑，图计划把它们放到播放之后。
// 这不是"预期变化"，也不是缺陷——它是本批必须交给评审的那张清单。
bool crossingsAreAfterBarrier = report.BarrierCrossings.All(row =>
    row.GraphSegment >= graphPlan.BarrierAfterSegmentIndex);
bool baselineHadThemBefore = report.BarrierCrossings.All(row =>
    row.BaselineSegment < baseline.BarrierAfterSegmentIndex);
Check(
    "barrier-crossings-are-the-review-list-not-a-silent-change",
    crossingsAreAfterBarrier && baselineHadThemBefore,
    $"{report.AcrossBarrierCount} keys move from before the playback to after it; " +
    "each one changes what it observes in the same tick");

Check(
    "the-baseline-keeps-running-until-review",
    !bridge.Adopted && ReferenceEquals(bridge.Plan, baseline),
    $"adopted={bridge.Adopted}; exit decision belongs to the change review, not to this batch");

// ---- 7. 可观测性 ----
Check(
    "plan-shape-is-observable",
    plan.LayerCount > 0 && plan.MaxWidth > 0 && plan.PlanIdentity.Length == 64 &&
        plan.Dag.GraphHash.Length == 64,
    $"layers={plan.LayerCount} width={plan.MaxWidth} edges={plan.Dag.Edges.Count} " +
    $"segments={graphPlan.SegmentCount} graphHash={plan.Dag.GraphHash[..12]} " +
    $"planId={plan.PlanIdentity[..12]}");

foreach (SegmentDisplacement row in report.BarrierCrossings)
{
  Console.WriteLine($"  barrier crossing: {row}");
}

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: both plans cover the 47 registrations, the graph plan obeys every declared " +
      "dependency edge, no structural writer or fresh-entity reader is on the wrong side of the " +
      "barrier, and the barrier crossings are listed for review instead of being adopted.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

