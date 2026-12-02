using Arch.System;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 执行器级真实双跑（验证类型：chain）。
//
// 计划层双跑只比较两张表的形状；这里让两套执行器各自真正跑一遍同一批 47 个节点，比较调用轨迹。
//
// 固定这些事：
//   1. 两套执行器每 tick 都恰好调用 47 个节点、每个节点一次，不多不少；
//   2. 屏障在两边都恰好触发一次；
//   3. 新执行器的轨迹是声明偏序的一个合法线性化：每条依赖边两端顺序正确；
//   4. 旧基线的轨迹违反的依赖边数被如实报出（冻结表从未被声明边校验过）；
//   5. 角色约束在两边都成立：结构写者在屏障前、新实体读者在屏障后；
//   6. 连续多 tick 轨迹稳定，不随 tick 变化；
//   7. 节点抛异常时两套执行器都能归因到具体节点。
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
    SegmentBarrierPolicy.Latest);

SegmentExecutionPlan graphPlan = bridge.ExecutionPlan
    ?? throw new InvalidOperationException("the graph produced no execution plan");
EcsSegmentPlan<ComponentSystemType> projected = bridge.Projected
    ?? throw new InvalidOperationException("the graph produced no projected plan");

// ---- 建两套执行器 ----
Dictionary<ComponentSystemType, ISystem<int>> baselineSystems = [];
foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
{
  baselineSystems[key] = new RecordingSystem(key.ToString());
}

EcsBarrierExecutor<ComponentSystemType, int> baselineExecutor =
    EcsBarrierExecutor<ComponentSystemType, int>.Create(baseline, baselineSystems);

Dictionary<SegmentNodeRef, ISystem<int>> graphSystems = [];
foreach (SegmentNodeRef node in graphPlan.ExecutableNodes)
{
  graphSystems[node] = new RecordingSystem(node.ToString()!);
}

SegmentGraphExecutor<int> graphExecutor = SegmentGraphExecutor<int>.Create(graphPlan, graphSystems);

// ---- 跑一个 tick ----
Recorder.Trace.Clear();
int baselineBarriers = 0;
baselineExecutor.Update(0, _ => { baselineBarriers++; Recorder.Trace.Add("|"); });
List<string> baselineTrace = [.. Recorder.Trace];

Recorder.Trace.Clear();
int graphBarriers = 0;
graphExecutor.Update(0, _ => { graphBarriers++; Recorder.Trace.Add("|"); });
List<string> graphTrace = [.. Recorder.Trace];

List<string> baselineCalls = [.. baselineTrace.Where(t => t != "|")];
List<string> graphCalls = [.. graphTrace.Where(t => t != "|")];

Check(
    "both-executors-call-every-node-exactly-once",
    baselineCalls.Count == EcsServerRegistrationOrder.Count &&
        graphCalls.Count == EcsServerRegistrationOrder.Count &&
        baselineCalls.Distinct().Count() == baselineCalls.Count &&
        graphCalls.Distinct().Count() == graphCalls.Count,
    $"baseline={baselineCalls.Count} graph={graphCalls.Count} expected={EcsServerRegistrationOrder.Count}");

Check(
    "both-executors-call-the-same-node-set",
    baselineCalls.OrderBy(x => x, StringComparer.Ordinal)
        .SequenceEqual(graphCalls.OrderBy(x => x, StringComparer.Ordinal)),
    "same 47 keys, different order");

Check(
    "the-barrier-fires-exactly-once-in-both",
    baselineBarriers == 1 && graphBarriers == 1,
    $"baseline={baselineBarriers} graph={graphBarriers}");

// ---- 偏序校验 ----
List<(string From, string To)> edges = [];
foreach (SegmentDagEdge edge in graphPlan.Dag.Edges)
{
  if (edge.Edge.From is SegmentNodeRef.Logical from && edge.Edge.To is SegmentNodeRef.Logical to)
  {
    edges.Add((from.ToString()!, to.ToString()!));
  }
}

Dictionary<string, int> baselinePosition = [];
for (int index = 0; index < baselineCalls.Count; index++)
{
  baselinePosition[baselineCalls[index]] = index;
}

Dictionary<string, int> graphPosition = [];
for (int index = 0; index < graphCalls.Count; index++)
{
  graphPosition[graphCalls[index]] = index;
}

List<string> graphViolations = [];
List<string> baselineViolations = [];
foreach ((string from, string to) in edges)
{
  if (graphPosition[from] >= graphPosition[to])
  {
    graphViolations.Add($"{from}->{to}");
  }

  if (baselinePosition[from] >= baselinePosition[to])
  {
    baselineViolations.Add($"{from}->{to}");
  }
}

Check(
    "the-new-executor-is-a-valid-linearisation-of-the-declared-order",
    graphViolations.Count == 0,
    graphViolations.Count == 0
        ? $"all {edges.Count} declared edges respected"
        : string.Join(", ", graphViolations));

Console.WriteLine(
    $"  baseline violates {baselineViolations.Count}/{edges.Count} declared edges" +
    (baselineViolations.Count == 0 ? string.Empty : ": " + string.Join(", ", baselineViolations)));

// 这 7 条的方向都是「读者排在写者之前」，即读者读到的是上一 tick 的值。
// DataFlow 自己的文档写明：Reads = 本 tick 内由更早系统刚写、必须读到新值的组件；
// 跨 tick 读旧值不算。所以这 7 条要么是声明写多了，要么是顺序写错了——不能两者都对。
List<string> crossTick = [];
foreach (string violation in baselineViolations)
{
  string[] parts = violation.Split("->");
  (IReadOnlyList<Type> readerReads, IReadOnlyList<Type> _) =
      EcsServerRegistrationOrder.DataFlow[Enum.Parse<ComponentSystemType>(parts[1])];
  (IReadOnlyList<Type> _, IReadOnlyList<Type> writerWrites) =
      EcsServerRegistrationOrder.DataFlow[Enum.Parse<ComponentSystemType>(parts[0])];
  Type[] shared = [.. readerReads.Intersect(writerWrites)];
  crossTick.Add(
      $"{parts[0]}->{parts[1]} shares [{string.Join(",", shared.Select(t => t.Name))}] " +
      $"but {parts[1]} runs first, so it reads the previous tick's value");
}

// 2026-12-01 修复后：那 7 条多余 Reads 已从 DataFlow 删除，基线不再违反任何声明边。
// 本断言从"基线违反 7 条"改为"基线不违反任何边"——若又出现违反，说明有人把跨 tick 读
// 重新声明成了同 tick 读。
Check(
    "the-baseline-no-longer-violates-any-declared-edge",
    baselineViolations.Count == 0,
    baselineViolations.Count == 0
        ? $"all {edges.Count} declared edges respected by both executors"
        : $"baseline violates {baselineViolations.Count}: {string.Join(", ", baselineViolations)}");

foreach (string line in crossTick)
{
  Console.WriteLine($"  declaration conflict: {line}");
}

// 修复后两边都遵守全部声明边。剩下的差异只是破平位置与 3 个战斗结算键的屏障侧，
// 不再是"读本 tick 还是读上一 tick"这种实质语义差别。
Check(
    "both-executors-agree-on-every-declared-dependency",
    graphViolations.Count == 0 && baselineViolations.Count == 0,
    $"graph={graphViolations.Count} baseline={baselineViolations.Count} violations out of " +
    $"{edges.Count} edges; the remaining difference is tie-break and barrier side only");

// ---- 角色约束 ----
int baselineBarrierIndex = baselineTrace.IndexOf("|");
int graphBarrierIndex = graphTrace.IndexOf("|");

bool BaselineBeforeBarrier(ComponentSystemType key) =>
    baselineCalls.IndexOf(key.ToString()) < baselineBarrierIndex;
bool GraphBeforeBarrier(ComponentSystemType key) =>
    graphCalls.IndexOf(key.ToString()) < graphBarrierIndex;

Check(
    "structural-writers-run-before-the-barrier-in-both",
    writers.All(BaselineBeforeBarrier) && writers.All(GraphBeforeBarrier),
    $"baselineBarrierAt={baselineBarrierIndex} graphBarrierAt={graphBarrierIndex} writers={writers.Length}");

Check(
    "fresh-entity-readers-run-after-the-barrier-in-both",
    readers.All(r => !BaselineBeforeBarrier(r)) && readers.All(r => !GraphBeforeBarrier(r)),
    $"readers={readers.Length}");

// ---- 多 tick 稳定性 ----
List<string> firstGraphTick = [.. graphCalls];
bool stable = true;
for (int tick = 1; tick < 5; tick++)
{
  Recorder.Trace.Clear();
  graphExecutor.Update(tick, _ => Recorder.Trace.Add("|"));
  List<string> calls = [.. Recorder.Trace.Where(t => t != "|")];
  if (!calls.SequenceEqual(firstGraphTick))
  {
    stable = false;
  }
}

Check("the-call-order-is-stable-across-ticks", stable, "5 ticks, identical trace each time");

// ---- 失败归因 ----
RecordingSystem failing = new("x") { Fail = true };
ComponentSystemType failureKey = ComponentSystemType.WorldTick;
Dictionary<ComponentSystemType, ISystem<int>> failingBaseline = [];
foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
{
  failingBaseline[key] = key == failureKey ? failing : new RecordingSystem(key.ToString());
}

EcsBarrierExecutor<ComponentSystemType, int> failingExecutor =
    EcsBarrierExecutor<ComponentSystemType, int>.Create(baseline, failingBaseline);
bool baselineAttributed = false;
try
{
  failingExecutor.Update(0, _ => { });
}
catch (InvalidOperationException)
{
  baselineAttributed = failingExecutor.LastFailureKey == failureKey;
}

Dictionary<SegmentNodeRef, ISystem<int>> failingGraph = [];
SegmentNodeRef failureNode = new SegmentNodeRef.Logical(new LogicalNodeId(failureKey.ToString()));
foreach (SegmentNodeRef node in graphPlan.ExecutableNodes)
{
  failingGraph[node] = node.Equals(failureNode) ? failing : new RecordingSystem(node.ToString()!);
}

SegmentGraphExecutor<int> failingGraphExecutor =
    SegmentGraphExecutor<int>.Create(graphPlan, failingGraph);
bool graphAttributed = false;
try
{
  failingGraphExecutor.Update(0, _ => { });
}
catch (InvalidOperationException)
{
  graphAttributed = failingGraphExecutor.LastFailureNode is not null &&
      failingGraphExecutor.LastFailureNode.Equals(failureNode);
}

Check(
    "both-executors-attribute-a-failure-to-its-node",
    baselineAttributed && graphAttributed,
    $"baseline={baselineAttributed} graph={graphAttributed} key={failureKey}");

// ---- 轨迹差异摘要 ----
int moved = 0;
for (int index = 0; index < baselineCalls.Count; index++)
{
  if (baselineCalls[index] != graphCalls[index])
  {
    moved++;
  }
}

Console.WriteLine(
    $"  trace: baselineBarrierAt={baselineTrace.IndexOf("|")}/{baselineTrace.Count} " +
    $"graphBarrierAt={graphTrace.IndexOf("|")}/{graphTrace.Count} positionsChanged={moved}/47");
Console.WriteLine($"  baseline first 8: {string.Join(" ", baselineCalls.Take(8))}");
Console.WriteLine($"  graph    first 8: {string.Join(" ", graphCalls.Take(8))}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: both executors call the same 47 nodes exactly once with one barrier each, both " +
      $"respect all {edges.Count} declared edges, and both honour the barrier roles. The remaining " +
      "difference is tie-break position and which side of the barrier the combat settlement keys " +
      "run on.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

internal sealed class RecordingSystem : ISystem<int>
{
  private readonly string _name;

  public RecordingSystem(string name) => _name = name;

  public bool Fail { get; init; }

  public void Initialize()
  {
  }

  public void BeforeUpdate(in int t)
  {
  }

  public void Update(in int t)
  {
    if (Fail)
    {
      throw new InvalidOperationException($"{_name} failed on purpose");
    }

    Recorder.Trace.Add(_name);
  }

  public void AfterUpdate(in int t)
  {
  }

  public void Dispose()
  {
  }
}

internal static class Recorder
{
  public static List<string> Trace { get; } = [];
}
