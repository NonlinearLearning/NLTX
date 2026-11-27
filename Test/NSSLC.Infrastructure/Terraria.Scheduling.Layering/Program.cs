using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Share.Entities;

// 分层调度（层级分组 + 屏障前置断言）的可执行探针。
//
// 固定六件事：
//   1. level(n) = 1 + max(level(pred))：节点等的是最深的前置，不是任意一个前置；
//   2. 同一层就是并行单位：层内无声明边，层间必须等齐；
//   3. 层内两节点若读写相交，必须报 SameLayerConflict —— 分层不等于可并行；
//   4. 边与声明序相反时必须报 OrderConflict（不静默改序）；
//   5. 环必须报错，且结果仍然完整（不可达节点进入末层）；
//   6. 屏障位置可被断言：结构写者必须在屏障波之前，新实体读者必须在之后；
//   7. 段编译器把波次切成段，屏障位由 max(level(写者)) 推出，位移报告可被断言。
//
// 键类型用正式的 ComponentSystemType，避免探针自造命名空间。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

DagNode<ComponentSystemType> Node(ComponentSystemType key, Type[]? reads = null, Type[]? writes = null)
    => new(key, reads ?? [], writes ?? []);

string Levels(DagLayerPlan<ComponentSystemType> plan)
    => string.Join(",", plan.Waves.Select(w => "[" + string.Join(">", w) + "]"));

// ---- 1. 用户给出的例子：A->B->G->H, G->F, B->H ----
ComponentSystemType a = ComponentSystemType.CommunicationIngressPreparation;
ComponentSystemType b = ComponentSystemType.CommunicationSessionTick;
ComponentSystemType g = ComponentSystemType.WorldTick;
ComponentSystemType h = ComponentSystemType.NpcAiIntent;
ComponentSystemType f = ComponentSystemType.GravityTick;

DagNode<ComponentSystemType>[] example = [Node(a), Node(b), Node(g), Node(h), Node(f)];
DagEdge<ComponentSystemType>[] exampleEdges =
[
  new(a, b), new(b, g), new(g, h), new(g, f), new(b, h),
];

DagLayerPlan<ComponentSystemType> plan = DagLayering.Lay(example, exampleEdges);
Check(
    "level-is-longest-chain",
    plan.LevelOf(a) == 0 && plan.LevelOf(b) == 1 && plan.LevelOf(g) == 2 &&
        plan.LevelOf(h) == 3 && plan.LevelOf(f) == 3,
    $"A={plan.LevelOf(a)} B={plan.LevelOf(b)} G={plan.LevelOf(g)} H={plan.LevelOf(h)} F={plan.LevelOf(f)}");
Check("hit-waits-for-all-prerequisites", plan.LevelOf(h) == 3, "H has B and G, so it sits in wave 3");
Check("wave-count-is-critical-path", plan.WaveCount == 4, $"waves={plan.WaveCount}");
Check("widest-wave", plan.MaxWidth == 2, $"maxWidth={plan.MaxWidth}");
Check(
    "waves-are-declaration-ordered-inside",
    Levels(plan) ==
        "[CommunicationIngressPreparation],[CommunicationSessionTick],[WorldTick]," +
        "[NpcAiIntent>GravityTick]",
    Levels(plan));
Check("no-error-diagnostics", !plan.HasErrors, $"errors={plan.Diagnostics.Count(d => d.Severity == DagDiagnosticSeverity.Error)}");

// ---- 2. 加一条分支 B->J->H：G、J 同层 ----
ComponentSystemType j = ComponentSystemType.ItemTick;
DagNode<ComponentSystemType>[] branched = [Node(a), Node(b), Node(g), Node(j), Node(h), Node(f)];
DagEdge<ComponentSystemType>[] branchedEdges =
[
  new(a, b), new(b, g), new(b, j), new(g, h), new(g, f), new(j, h),
];

DagLayerPlan<ComponentSystemType> branchPlan = DagLayering.Lay(branched, branchedEdges);
Check(
    "branch-merges-at-deepest",
    branchPlan.Waves[2].Count == 2 && branchPlan.LevelOf(h) == 3 && branchPlan.LevelOf(f) == 3,
    $"G/J same wave={branchPlan.Waves[2].Count}, H={branchPlan.LevelOf(h)}");

// ---- 3. 同层读写冲突：分层不等于可并行 ----
Type queue = typeof(List<int>);
DagNode<ComponentSystemType>[] conflicting =
[
  Node(b),
  Node(g, writes: [queue]),
  Node(j, writes: [queue]),
];
DagEdge<ComponentSystemType>[] conflictingEdges = [new(b, g), new(b, j)];
DagLayerPlan<ComponentSystemType> conflictPlan = DagLayering.Lay(conflicting, conflictingEdges);
Check(
    "same-layer-conflict-is-reported",
    conflictPlan.Diagnostics.Any(d => d.Code == DagDiagnosticCode.SameLayerConflict),
    string.Join("; ", conflictPlan.Diagnostics
        .Where(d => d.Code == DagDiagnosticCode.SameLayerConflict)
        .Select(d => d.Message)));

// ---- 4. 边与声明序相反 ----
DagNode<ComponentSystemType>[] reversed = [Node(g), Node(b)];
DagLayerPlan<ComponentSystemType> reversedPlan = DagLayering.Lay(reversed, [new(b, g)]);
Check(
    "order-conflict-is-reported",
    reversedPlan.Diagnostics.Any(d => d.Code == DagDiagnosticCode.OrderConflict),
    reversedPlan.Diagnostics.FirstOrDefault(d => d.Code == DagDiagnosticCode.OrderConflict)?.Message ?? "none");

// ---- 5. 环 ----
DagLayerPlan<ComponentSystemType> cyclic = DagLayering.Lay([Node(a), Node(b)], [new(a, b), new(b, a)]);
Check(
    "cycle-is-reported-and-result-stays-complete",
    cyclic.HasErrors && cyclic.Waves.Sum(w => w.Count) == 2,
    $"errors={cyclic.Diagnostics.Count(d => d.Severity == DagDiagnosticSeverity.Error)}, nodes={cyclic.Waves.Sum(w => w.Count)}");

// ---- 6. 屏障断言 ----
IReadOnlyList<DagDiagnostic> good = DagLayering.CheckBarrier(
    plan,
    structuralWriters: [g],
    freshEntityReaders: [h],
    barrierWave: 3);
Check("barrier-accepts-correct-placement", good.Count == 0, $"findings={good.Count}");

IReadOnlyList<DagDiagnostic> badWriter = DagLayering.CheckBarrier(
    plan,
    structuralWriters: [h],
    freshEntityReaders: [],
    barrierWave: 2);
Check(
    "barrier-rejects-late-writer",
    badWriter.Any(d => d.Code == DagDiagnosticCode.BarrierViolation),
    badWriter.FirstOrDefault()?.Message ?? "none");

IReadOnlyList<DagDiagnostic> badReader = DagLayering.CheckBarrier(
    plan,
    structuralWriters: [],
    freshEntityReaders: [b],
    barrierWave: 3);
Check(
    "barrier-rejects-early-reader",
    badReader.Any(d => d.Code == DagDiagnosticCode.BarrierViolation),
    badReader.FirstOrDefault()?.Message ?? "none");

// ---- 7. 孤立节点 ----
DagLayerPlan<ComponentSystemType> isolated = DagLayering.Lay([Node(a), Node(h)], []);
Check(
    "isolated-node-is-info-not-error",
    !isolated.HasErrors && isolated.Diagnostics.Any(d => d.Code == DagDiagnosticCode.IsolatedNode),
    $"level A={isolated.LevelOf(a)} H={isolated.LevelOf(h)}");


// ---- 8. 段编译器：波次 → 段计划，屏障由写者层级推出 ----
//
// A→B→C, B→Y：波次 [A] [B] [C>Y]（Y 只等 B，所以与 C 同层）。
ComponentSystemType compA = ComponentSystemType.CommunicationIngressPreparation;
ComponentSystemType compB = ComponentSystemType.CommunicationSessionTick;
ComponentSystemType compC = ComponentSystemType.CombatProjectileSpawn;
ComponentSystemType compY = ComponentSystemType.WorldTick;
DagLayerPlan<ComponentSystemType> compiled = DagLayering.Lay(
    [Node(compA), Node(compB), Node(compC), Node(compY)],
    [new(compA, compB), new(compB, compC), new(compB, compY)]);

(EcsSegmentPlan<ComponentSystemType> wavePlan, IReadOnlyList<DagDiagnostic> waveDiagnostics) =
    EcsSegmentCompiler.Compile(compiled, structuralWriters: [compB], freshEntityReaders: []);
Check(
    "compiler-cuts-the-plan-at-the-last-writer-level",
    wavePlan.BeforeBarrier.Count == 2 &&
    wavePlan.AfterBarrier.Count == 1 &&
    wavePlan.BeforeBarrier[0].SequenceEqual([compA]) &&
    wavePlan.BeforeBarrier[1].SequenceEqual([compB]) &&
    wavePlan.AfterBarrier[0].SequenceEqual([compC, compY]) &&
    wavePlan.BarrierAfterSegmentIndex == 2 &&
    waveDiagnostics.Count == 0,
    $"before={wavePlan.BeforeBarrier.Count} after={wavePlan.AfterBarrier.Count} " +
    $"barrierAfter={wavePlan.BarrierAfterSegmentIndex} plan={wavePlan}");

// 写者在最后一层：屏障跑到最后一段之后，所有段都是前段。
(EcsSegmentPlan<ComponentSystemType> lastWriterPlan, _) =
    EcsSegmentCompiler.Compile(compiled, structuralWriters: [compC], freshEntityReaders: []);
Check(
    "compiler-puts-the-barrier-after-a-writer-in-the-last-wave",
    lastWriterPlan.BeforeBarrier.Count == 3 &&
    lastWriterPlan.AfterBarrier.Count == 0 &&
    lastWriterPlan.BarrierAfterSegmentIndex == 3,
    $"plan={lastWriterPlan}");

// 空写者集合：k = -1，屏障在最前，整份计划都是后段。
(EcsSegmentPlan<ComponentSystemType> noWriterPlan, _) =
    EcsSegmentCompiler.Compile(compiled, structuralWriters: [], freshEntityReaders: []);
Check(
    "compiler-puts-the-barrier-first-when-nobody-writes-structure",
    noWriterPlan.BeforeBarrier.Count == 0 &&
    noWriterPlan.AfterBarrier.Count == 3 &&
    noWriterPlan.BarrierAfterSegmentIndex == 0,
    $"plan={noWriterPlan}");

// 无边：所有节点同属第 0 层，于是只有一段，段内是声明序，屏障落在这一段之后。
DagLayerPlan<ComponentSystemType> noEdges = DagLayering.Lay([Node(compA), Node(compB)], []);
(EcsSegmentPlan<ComponentSystemType> noEdgePlan, _) =
    EcsSegmentCompiler.Compile(noEdges, structuralWriters: [compA], freshEntityReaders: []);
Check(
    "compiler-handles-a-graph-without-edges",
    noEdgePlan.SegmentCount == 1 &&
    noEdgePlan.BeforeBarrier.Count == 1 &&
    noEdgePlan.AfterBarrier.Count == 0 &&
    noEdgePlan.BarrierAfterSegmentIndex == 1 &&
    noEdgePlan[0].SequenceEqual([compA, compB]),
    $"plan={noEdgePlan}");

// 写者不在图里：报 UnknownNode，而不是悄悄忽略。
(_, IReadOnlyList<DagDiagnostic> unknownWriter) =
    EcsSegmentCompiler.Compile(compiled, structuralWriters: [ComponentSystemType.ChatDomain], freshEntityReaders: []);
Check(
    "compiler-reports-a-writer-outside-the-graph",
    unknownWriter.Count == 1 &&
    unknownWriter[0].Code == DagDiagnosticCode.UnknownNode &&
    unknownWriter[0].Severity == DagDiagnosticSeverity.Error,
    unknownWriter.FirstOrDefault()?.Message ?? "none");

// 环：分层已报 Cycle，段编译器必须仍然产出完整计划（不吞节点）。
DagLayerPlan<ComponentSystemType> cyclicForCompiler = DagLayering.Lay(
    [Node(compA), Node(compB)],
    [new(compA, compB), new(compB, compA)]);
(EcsSegmentPlan<ComponentSystemType> cyclePlan, _) =
    EcsSegmentCompiler.Compile(cyclicForCompiler, structuralWriters: [], freshEntityReaders: []);
Check(
    "compiler-stays-complete-on-a-cyclic-graph",
    cyclicForCompiler.HasErrors &&
    cyclePlan.SegmentCount == cyclicForCompiler.WaveCount &&
    cyclePlan.SegmentCount > 0,
    $"waves={cyclicForCompiler.WaveCount} segments={cyclePlan.SegmentCount} plan={cyclePlan}");

// 位移报告：同样的顺序写成段计划 → 全 0；把 C 换到 Y 之后 → 只有 C/Y 两行位移。
EcsSegmentPlan<ComponentSystemType> currentPlan = EcsSegmentPlan<ComponentSystemType>.Create(
    [[compA], [compB], [compC], [compY]],
    []);

// 旧计划把 C 放在 Y 前、新计划把 C 和 Y 合成一段且 C 在前：flat 位置完全一致 → 全 0。
(EcsSegmentPlan<ComponentSystemType> sameOrder,
    IReadOnlyList<DagDiagnostic> sameDiagnostics,
    EcsSegmentReport<ComponentSystemType> sameReport) =
    EcsSegmentCompiler.CompileAndCompare(compiled, currentPlan, [compB], []);
Check(
    "report-shows-zero-displacement-for-an-unchanged-order",
    sameReport.AllDisplacementsZero &&
    sameReport.Rows.Count == 4 &&
    sameDiagnostics.Count == 0 &&
    sameOrder.SegmentCount == 3,
    $"shifted={sameReport.ShiftedCount} rows={sameReport.Rows.Count}");

// 反过来：旧计划 Y 在 C 前，新计划 C 在 Y 前 → 两行各移一位。
EcsSegmentPlan<ComponentSystemType> shiftedFromPlan = EcsSegmentPlan<ComponentSystemType>.Create(
    [[compA], [compB], [compY], [compC]],
    []);
(_, _, EcsSegmentReport<ComponentSystemType> shiftedReport) =
    EcsSegmentCompiler.CompileAndCompare(compiled, shiftedFromPlan, [compB], []);
Check(
    "report-shows-the-displacement-it-claims",
    shiftedReport.ShiftedCount == 2 &&
    !shiftedReport.AllDisplacementsZero &&
    shiftedReport.Rows.Single(r => r.Key == compC).Displacement == -1 &&
    shiftedReport.Rows.Single(r => r.Key == compY).Displacement == 1,
    string.Join(" ", shiftedReport.Lines().Where(l => l.Contains(compC.ToString()) || l.Contains(compY.ToString()))));


// ---- 9. 屏障位由两条角色约束共同推出 ----
//
// 同样的图，加一个"新实体读者"在最后一层：读者把屏障往后推不动（读者本来就该在屏障后），
// 屏障仍在写者之后。把读者放到第 0 层，两条约束就矛盾——必须报 BarrierViolation，而不是静默选一个。
(EcsSegmentPlan<ComponentSystemType> readerLatePlan, IReadOnlyList<DagDiagnostic> readerLateDiag) =
    EcsSegmentCompiler.Compile(
        compiled,
        structuralWriters: [compB],
        freshEntityReaders: [compY]);
Check(
    "compiler-keeps-the-barrier-when-the-reader-is-already-late",
    readerLatePlan.BarrierAfterSegmentIndex == 2 &&
    readerLateDiag.All(d => d.Code != DagDiagnosticCode.BarrierViolation),
    $"barrierAfter={readerLatePlan.BarrierAfterSegmentIndex} diag={readerLateDiag.Count}");

// 读者在写者之前（第 0 层），写者在第 2 层：没有任何屏障位能同时满足两条，必须报错。
(EcsSegmentPlan<ComponentSystemType> contradicted, IReadOnlyList<DagDiagnostic> conflictDiag) =
    EcsSegmentCompiler.Compile(
        compiled,
        structuralWriters: [compC],
        freshEntityReaders: [compA]);
Check(
    "compiler-reports-a-role-contradiction-instead-of-picking-a-side",
    conflictDiag.Any(d =>
        d.Code == DagDiagnosticCode.BarrierViolation &&
        d.Severity == DagDiagnosticSeverity.Error) &&
    contradicted.SegmentCount > 0,
    conflictDiag.FirstOrDefault(d => d.Code == DagDiagnosticCode.BarrierViolation)?.Message ?? "none");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: levels follow the longest chain, waves are the parallel unit, conflicts, barrier " +
      "placement and the wave-to-segment compilation are reported.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;
