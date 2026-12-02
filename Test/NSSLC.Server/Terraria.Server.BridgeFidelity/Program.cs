using Arch.System;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 桥接保真度（验证类型：contract）。
//
// 统一计划经 SegmentPlanProjection 投影成 EcsSegmentPlan 后，由生产执行器 EcsBarrierExecutor 运行。
// 本探针验证：投影不丢失任何排序信息 —— 生产执行器的实际调用序必须逐位等于图计划的 ExecutionOrder。
//
// 如果保真，那么"生产执行器仍是 EcsBarrierExecutor"只是一个实现选择，不是功能缺口；
// 如果不保真，就必须改 EcsServer 核心。
//
// 固定这些事：
//   1. 投影后的段计划覆盖 47 个键恰好一次；
//   2. EcsBarrierExecutor 的实际调用序 == SegmentGraphExecutor 的调用序；
//   3. 屏障在两个执行器里的位置对应同一批键；
//   4. 两边的失败归因都指向同一个键。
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
    ComponentSystemType.CommunicationSessionCommit,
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

SegmentGraphScheduling.Result result = SegmentGraphScheduling.Build(
    EcsServerRegistrationOrder.Declared,
    EcsServerRegistrationOrder.DataFlow,
    writers,
    readers,
    baseline,
    SegmentBarrierPolicy.Latest);

SegmentExecutionPlan plan = result.ExecutionPlan!;
EcsSegmentPlan<ComponentSystemType> projected = result.Projected!;

// ---- 1. 投影覆盖 ----
Check(
    "the-projection-names-every-key-exactly-once",
    projected.ValidateCoverage([.. EcsServerRegistrationOrder.Declared]).Count == 0,
    $"segments={projected.SegmentCount} barrierAfter={projected.BarrierAfterSegmentIndex}");

// ---- 2/3. 两个执行器的调用序对比 ----
Dictionary<ComponentSystemType, ISystem<int>> barrierSystems = [];
Dictionary<SegmentNodeRef, ISystem<int>> graphSystems = [];
foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
{
  barrierSystems[key] = new RecordingSystem(key.ToString());
}

foreach (SegmentNodeRef node in plan.ExecutableNodes)
{
  graphSystems[node] = new RecordingSystem(node.ToString()!);
}

EcsBarrierExecutor<ComponentSystemType, int> barrierExecutor =
    EcsBarrierExecutor<ComponentSystemType, int>.Create(projected, barrierSystems);
SegmentGraphExecutor<int> graphExecutor = SegmentGraphExecutor<int>.Create(plan, graphSystems);

Recorder.Trace.Clear();
int barrierPlays = 0;
barrierExecutor.Update(0, _ => { barrierPlays++; Recorder.Trace.Add("|"); });
List<string> barrierTrace = [.. Recorder.Trace];

Recorder.Trace.Clear();
int graphPlays = 0;
graphExecutor.Update(0, _ => { graphPlays++; Recorder.Trace.Add("|"); });
List<string> graphTrace = [.. Recorder.Trace];

Check(
    "the-projection-preserves-the-graph-execution-order",
    barrierTrace.SequenceEqual(graphTrace),
    barrierTrace.SequenceEqual(graphTrace)
        ? $"identical {barrierTrace.Count}-step trace including the barrier marker"
        : $"first difference at " +
          $"{Enumerable.Range(0, Math.Min(barrierTrace.Count, graphTrace.Count)).FirstOrDefault(i => barrierTrace[i] != graphTrace[i])}");

Check(
    "both-executors-fire-the-barrier-at-the-same-point",
    barrierPlays == 1 && graphPlays == 1 &&
        barrierTrace.IndexOf("|") == graphTrace.IndexOf("|"),
    $"barrier at position {barrierTrace.IndexOf("|")} in both");

// ---- 4. 失败归因一致 ----
ComponentSystemType failureKey = ComponentSystemType.WorldTick;
SegmentNodeRef failureNode = new SegmentNodeRef.Logical(new LogicalNodeId(failureKey.ToString()));
RecordingSystem failing = new("x") { Fail = true };

Dictionary<ComponentSystemType, ISystem<int>> failingBarrier = [];
foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
{
  failingBarrier[key] = key == failureKey ? failing : new RecordingSystem(key.ToString());
}

Dictionary<SegmentNodeRef, ISystem<int>> failingGraph = [];
foreach (SegmentNodeRef node in plan.ExecutableNodes)
{
  failingGraph[node] = node.Equals(failureNode) ? failing : new RecordingSystem(node.ToString()!);
}

EcsBarrierExecutor<ComponentSystemType, int> failingBarrierExecutor =
    EcsBarrierExecutor<ComponentSystemType, int>.Create(projected, failingBarrier);
SegmentGraphExecutor<int> failingGraphExecutor =
    SegmentGraphExecutor<int>.Create(plan, failingGraph);

bool barrierAttributed = false;
try
{
  failingBarrierExecutor.Update(0, _ => { });
}
catch (InvalidOperationException)
{
  barrierAttributed = failingBarrierExecutor.LastFailureKey == failureKey;
}

bool graphAttributed = false;
try
{
  failingGraphExecutor.Update(0, _ => { });
}
catch (InvalidOperationException)
{
  graphAttributed = failingGraphExecutor.LastFailureNode?.Equals(failureNode) == true;
}

Check(
    "both-executors-attribute-the-same-failure",
    barrierAttributed && graphAttributed,
    $"barrier={barrierAttributed} graph={graphAttributed} key={failureKey}");

Console.WriteLine();
Console.WriteLine(
    $"  trace length={barrierTrace.Count} barrier at {barrierTrace.IndexOf("|")} " +
    $"segments={projected.SegmentCount} layers={plan.LayerCount}");
Console.WriteLine($"  first 6: {string.Join(" ", barrierTrace.Take(6))}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: the projection is lossless. EcsBarrierExecutor running the projected plan produces " +
      "exactly the same call order and barrier position as SegmentGraphExecutor running the graph " +
      "plan, so the unified plan already drives production ordering.");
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
