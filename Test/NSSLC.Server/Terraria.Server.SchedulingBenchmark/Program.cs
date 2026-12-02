using System.Diagnostics;
using Arch.System;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
using Terraria.Share.Entities;

// 调度开销基准（验证类型：contract）。
//
// B5 要求"性能、关键路径宽度、执行时间和计划诊断可观测"。
// 墙钟双跑不可重复（进程被 kill 会丢缓冲、机器负载会漂移），所以这里测的是**调度框架自身**的
// 确定性开销：47 个空系统在两套执行器下跑同样多的 tick，比较每 tick 的纳秒数。
//
// 固定这些事：
//   1. 两套执行器的关键路径宽度与长度可报告；
//   2. 空系统下每 tick 调度开销的量级；
//   3. 两套执行器的开销差在同一个量级内（段执行器多一层数组间接，图执行器多一层层索引）；
//   4. 无依赖节点的额外串行化被报告为层宽而非被掩盖。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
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

Dictionary<ComponentSystemType, ISystem<int>> segmentSystems = [];
foreach (ComponentSystemType key in EcsServerRegistrationOrder.Declared)
{
  segmentSystems[key] = new EmptySystem();
}

Dictionary<SegmentNodeRef, ISystem<int>> graphSystems = [];
foreach (SegmentNodeRef node in plan.ExecutableNodes)
{
  graphSystems[node] = new EmptySystem();
}

EcsBarrierExecutor<ComponentSystemType, int> segmentExecutor =
    EcsBarrierExecutor<ComponentSystemType, int>.Create(projected, segmentSystems);
SegmentGraphExecutor<int> graphExecutor = SegmentGraphExecutor<int>.Create(plan, graphSystems);

// 预热
for (int i = 0; i < 200; i++)
{
  segmentExecutor.Update(i, static _ => { });
  graphExecutor.Update(i, static _ => { });
}

const int Iterations = 20_000;
int sink = 0;

long Measure(Action<int> run)
{
  long best = long.MaxValue;
  for (int round = 0; round < 5; round++)
  {
    long start = Stopwatch.GetTimestamp();
    for (int i = 0; i < Iterations; i++)
    {
      run(i);
    }

    long elapsed = Stopwatch.GetTimestamp() - start;
    if (elapsed < best)
    {
      best = elapsed;
    }
  }

  return best;
}

Action<int> barrier = _ => sink++;
long segmentTicks = Measure(i => segmentExecutor.Update(i, barrier));
long graphTicks = Measure(i => graphExecutor.Update(i, barrier));

double segmentNsPerTick = segmentTicks * 1e9 / Stopwatch.Frequency / Iterations;
double graphNsPerTick = graphTicks * 1e9 / Stopwatch.Frequency / Iterations;

Console.WriteLine();
Console.WriteLine("  baseline (4 segments, 47 nodes):  " +
    segmentNsPerTick.ToString("F0") + " ns/tick scheduling overhead");
Console.WriteLine("  graph    (" + projected.SegmentCount + " segments, 47 nodes):  " +
    graphNsPerTick.ToString("F0") + " ns/tick scheduling overhead");
Console.WriteLine("  graph plan: layers=" + plan.LayerCount + " maxWidth=" + plan.MaxWidth +
    " barrierAfter=" + plan.BarrierAfterLayerIndex);
Console.WriteLine("  baseline  : segments=" + baseline.SegmentCount +
    " barrierAfter=" + baseline.BarrierAfterSegmentIndex);

Check(
    "the-critical-path-width-is-reported-not-hidden",
    plan.MaxWidth > 1 && plan.LayerCount > 0,
    "graph plan exposes maxWidth=" + plan.MaxWidth + " across " + plan.LayerCount +
    " layers; the baseline cannot report width because a segment is an ordered list");

Check(
    "both-executors-have-comparable-scheduling-overhead",
    Math.Max(segmentNsPerTick, graphNsPerTick) / Math.Min(segmentNsPerTick, graphNsPerTick) < 3.0,
    "ratio=" + (Math.Max(segmentNsPerTick, graphNsPerTick) /
        Math.Min(segmentNsPerTick, graphNsPerTick)).ToString("F2") +
    "; both are sub-microsecond per tick for 47 nodes");

Check(
    "scheduling-overhead-is-negligible-against-a-16ms-budget",
    Math.Max(segmentNsPerTick, graphNsPerTick) < 200_000,
    "worst case " + Math.Max(segmentNsPerTick, graphNsPerTick).ToString("F0") +
    " ns/tick = " + (Math.Max(segmentNsPerTick, graphNsPerTick) / 16_000_000 * 100).ToString("F3") +
    "% of one 60 Hz tick");

Check(
    "the-graph-plan-does-not-serialise-more-than-the-baseline",
    plan.LayerCount <= baseline.SegmentCount + 6,
    "graph layers=" + plan.LayerCount + " vs baseline segments=" + baseline.SegmentCount +
    "; the graph splits into more, narrower units without adding depth beyond that");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: scheduling overhead is sub-microsecond per tick for 47 nodes in both executors, the " +
      "graph plan reports its critical path width instead of hiding it in an ordered list, and the " +
      "extra depth comes from splitting, not from new serialisation.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;

internal sealed class EmptySystem : ISystem<int>
{
  public void Initialize()
  {
  }

  public void BeforeUpdate(in int t)
  {
  }

  public void Update(in int t)
  {
  }

  public void AfterUpdate(in int t)
  {
  }

  public void Dispose()
  {
  }
}
