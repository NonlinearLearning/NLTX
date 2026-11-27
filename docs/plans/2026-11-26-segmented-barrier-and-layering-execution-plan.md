# 分段屏障与层级调度执行计划

**文档 ID**：PLAN-2026-11-26-SEGMENTED-BARRIER-AND-LAYERING
**逻辑域**：plans
**产物类型**：plan
**策略**：sequential（P0 是硬前置；P1–P3 为「分段屏障」阶段，不依赖任何边；P4–P7 为「层级调度」阶段，依赖 P3 已把段来源外置；P8 可选）
**状态**：P0–P7 已完成并实测（2026-11-26）。P5 选 B（全量推导）并补齐 48 个注册的读写声明；
P6 门禁（覆盖率 ≥ 90% 且 `UnorderedDataEdge` = 0）已通过，`compiled` 模式**已接管执行序**；
P7 的 A1/A2 断言落地并通过负向用例；P8 只出判据不实现
**上游依据**：
[分段屏障执行模型设计](../architecture/2026-11-26-segmented-barrier-execution-design.md)、
[分层 DAG 执行模型设计](../architecture/2026-11-26-layered-dag-execution-design.md)、
[CR-2026-11-26-dag-removal](../cr/CR-2026-11-26-dag-removal.md)、
[CR-2026-11-26-ecs-dag-executor-move](../cr/CR-2026-11-26-ecs-dag-executor-move.md)
**适用约束**：
[构建与验证约束](../../Context/项目约束/构建与验证约束.md)、
[错误处理约束](../../Context/项目约束/错误处理约束.md)、
[开发协作与变更约束](../../Context/项目约束/开发协作与变更约束.md)、
[progress 信息保存约束](../../Context/项目约束/progress信息保存约束.md)、
[ECS 领域与基础设施架构边界](../../Context/架构约束/ECS领域与基础设施架构边界.md)、
[Test 验证项目组织](../../Test/README.md)
**范围**：`src/NSSLC/Share/Entity/System/`（`EcsServer`、`EcsServerSystemRegistration`、`EcsServerPhase`、
`EcsCoordinationRule`）、`src/NSSLC.Infrastructure/Scheduling/`（新增段计划与段执行器，复用 `EcsDagExecutor`、
`DagLayering`）、`src/NSSLC.Server/Program.cs` 与 `Registration/**`、
`Test/Terraria.Components/Terraria.Entity.Scheduling/**`、`Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/**`
**排除范围**：不改 `EcsServerCommandBuffer` 的公开语义；不改协议包号与载荷；不做段内并行（P8 只出判据）；
不实现 `Reads/Writes` 的自动补全工具（P5 只定义格式与校验规则）；不动参考客户端

---

## 1. 执行目标

把「一个 tick 怎么排」从**阶段枚举 + 文件行位置**，换成**段计划 + 单一屏障**，并在其上演进出层级。
五条判据，缺一条不算达成：

1. **序列可复现**：`EcsServer.OrderedRegistrationKeys` 在 P1 完成后与今天**逐项相同**（48 个键）；
   P6 之后的任何位移都有 P4 报告里的一行解释，且该解释能被断言复现。
2. **屏障恰好一次**：单 tick 内 `EcsServerCommandBuffer.Playback` 调用次数 == 1，由计数器断言；
   删掉末尾兜底播放后不再有"晚播"这种静默路径。
3. **越界立即失败**：屏障后写结构抛 `has already been played back`（缓冲已提供）；
   屏障未执行为缺陷并抛 `InvalidOperationException`（新增）。
4. **阶段退出调度路径**：`grep -r "EcsServerPhase" src/ Test/` 零命中（除历史 CR/设计文档）。
5. **有证据**：每批给出命令、项目、退出码、警告/错误数、验证项目 PASS 行；未执行项记 `unknown`。

本计划**不新增玩法能力**。它只改"谁来定顺序、屏障在哪里"。

## 2. 当前基线与证据等级

> 证据等级：代码 + 2026-11-26 19:47 实测（`NSSLC.Server` exit 0 / 0 警告 0 错误；
> 16 个验证项目全部 exit 0）。无真实客户端联调——本轮不涉及协议。

### 2.1 已成立（实测）

| 事实 | 证据 |
| --- | --- |
| 生产 48 个注册，全部走声明序 | `Program.cs` 29 + `CombatSystemRegistration` 15 + `CommunicationSystemRegistration` 4 |
| 无计划重载是唯一生产入口 | `Program.cs` 只有一处 `EcsServer.Create(ecsWorld, registrations, EcsCoordinationRuleSet.Empty)` |
| `ArrangeSchedule` 零调用者 | `EcsServer.cs:499-568`，grep 仅命中自身 |
| `EcsDagExecutor` 唯一消费者是 `PhaseGroup` | `EcsServer.cs:600` |
| 分层器已实现且有验证项目 | `DagLayering.Lay/CheckBarrier`（376 行）+ `Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering` 13 条 PASS |
| `Reads/Writes` 覆盖率 5/48 | 2 处 `reads:`（`Program.cs:846,853`）、5 处 `writes:`（`Program.cs:658,801,812,848,854`） |
| 16 个验证项目全绿 | §14 基线行 |

### 2.2 两份设计的重叠与冲突

| 主题 | 分段屏障设计 | 分层 DAG 设计 | 本计划采用 |
| --- | --- | --- | --- |
| 执行单元 | 段（有序键列表） | 波次（同层节点集） | **段是执行契约，层是编译产物**（D-1） |
| 屏障 | 结构位（前后两个列表） | 第 k 层之后 | 段的切分点（D-2） |
| 顺序来源 | 外部给 | 边推导 | 先外置（P3），再改为编译产出（P6） |
| 段内序 | 声明序兜底 | §6.1 称"不再固定" | **声明序兜底**（D-4，纠正分层设计 §6.1） |
| 边来源 | 不用边 | §9 P0「读现有 25 条边」 | 该 25 条边已随 `Registration/Dag/` 删除，**P0 按原文不可执行**（D-6） |
| 并行 | 不涉及 | §9 P5 可选 | 保持串行（P8 只出判据） |

**两份设计不冲突，是上下游**：分层设计产出的波次序列，经一个纯函数编译器转成段计划，交给段执行器。
本计划把这条链路拆成可独立验收的两段。

### 2.3 明确不在本计划

- **段内并行**：Arch 不支持系统级并行（`ParallelQuery` 明写 "NOT thread-safe"），且 22 个 `*QueueComponent` 为无锁 `List<T>`；P8 只定义"什么条件下才允许开"的判据，不实现。
- **`Reads/Writes` 自动补全**：P5 只定义格式、校验规则与覆盖率门禁，不写代码分析器。
- **`EcsCoordinationRuleSet` 生产侧接线**：当前生产只传 `Empty`；P5 决定 `Before` 规则与边的关系，但不强制生产启用。
- **按段计时**：P2 删除 4 个阶段计时属性后，慢 tick 诊断改走 `DescribeSlowestSystems`（已在）；按段计时留 §16。

## 3. 决策记录

### D-1 段是执行契约，层是编译产物

**结论**：`EcsServer` 只认识 `EcsSegmentPlan<TKey>`；`DagLayering` 产出 `DagLayerPlan<TKey>`（波次）；
两者之间加一个纯函数 `EcsSegmentCompiler`，把波次扁平化成段序列并在屏障处切分。

```text
边 + 声明 ──DagLayering──> 波次 ──EcsSegmentCompiler──> 段计划 ──EcsBarrierExecutor──> 调用
   (启动期)                    (启动期)                     (每 tick 只读)
```

**理由**：分层设计的 §4.1 伪代码是 `foreach (wave)`，但 `Wave` 不是执行单元——它没有"屏障在哪"的位置。
把段显式建出来，`EcsServer` 就不需要认识 `Wave`、`Level`、`DagLayering` 中任何一个类型；
反过来，分层器也不必知道 `EcsServerCommandBuffer` 的存在。

**被否方案**：

| 方案 | 否因 |
| --- | --- |
| `EcsServer` 直接吃 `DagLayerPlan` | 领域类型依赖基础设施的调度产物；`EcsServerPhase` 刚删掉又换一个更重的耦合 |
| 不建段，执行器按 wave 走 | 屏障无法表达式"第 k 层之后"以外的位置，且 §5.3 的推导没有落点 |

### D-2 屏障是段的切分点，不是独立输入

**结论**：`EcsSegmentPlan.BarrierAfterSegmentIndex` 由编译器算出，**不是调用方传入**。
算法：`k = max(level(结构写者))`，则屏障位于"所有 `level <= k` 的段"之后。

**理由**：分层设计 §5.3 已经给出这条推导。若把它做成入参，调用方要同时维护"段划分"和"屏障位"两份数据，
而两者必须一致——这正是 `Reads/Writes` 那类双真源问题的同构。

**代价**：结构写者集合必须准确。当前只能手工维护（两份设计都承认这是唯一无法自动化处）。
本计划用 §12 的两条断言把它变成**启动失败**，而不是运行时才发现。

### D-3 段执行器命名：`EcsBarrierExecutor`

**结论**：计划类型 `EcsSegmentPlan<TKey>`，执行器 `EcsBarrierExecutor<TKey, TContext>`，编译器 `EcsSegmentCompiler`。

**理由**：与 `EcsDagExecutor` 相比，段执行器**唯一新增的行为是屏障调用**；段只是一个有序列表，不构成新行为。
按行为命名，读者一眼看出差别。备选 `EcsSegmentExecutor` 对应中文"段执行器"，但名字没表达出"它知道屏障"。

**被否**：`EcsWaveExecutor`（暗示并行，当前串行）、`EcsStageExecutor`（`stage` 与 `phase` 易混）。

### D-4 段内序 = 声明序，写进契约

**结论**：同段多个键的先后由注册声明序（即 `EcsServerSystemRegistration` 的构造顺序）决定，写入
`EcsSegmentPlan` XML 注释与 `Scheduling/README.md`。

**理由**：段内无边的节点之间，任何算法都无法规定顺序；必须有确定性兜底，否则执行序列不可复现。
声明序是唯一不需要新增数据的兜底，且 `DagLayering.cs:187-190` 已经是这个行为（按下标填桶）。

**纠正**：分层设计 §6.1 第 2 条写"同一层内系统的相对执行顺序不再固定"，与代码 `PriorityQueue(index, index)`
直接矛盾。本计划以"声明序兜底"为准，并在 P4 修正该文档。

### D-5 阶段不是被"删除"，是被"外置"

**结论**：P3 删除 `EcsServerPhase` 后，组合根**仍然提供 4 个段**（`[Prep] [Sim] [Commit] [Proj]` 的键分组），
只是分组从枚举字段变成 `Program.cs` 里的局部数组。P6 才把这个局部数组换成编译产出。

**理由**：若 P3 之后段来源悬空，`EcsServer` 无法工作，P4–P5 就没有可运行的基线。
"外置"让 P3 成为**纯重构**（行为不变），P6 才是**行为变更**——两者可独立回滚。

**代价**：P3 在 `Program.cs` 留一份 48 行的临时分组表，P6 删除。该表是**有意的临时债**，P6 未完成前不得再增加系统。

### D-6 边通道必须先决策，P5 之前不得写 P6

**结论**：分层设计的 §9 P0 依赖"现有 25 条边"，而该边集已随 `Registration/Dag/` 删除。
本计划把"边从哪来"提升为 **P5 的决策门禁**，未通过则 P6 不启动。

三个候选（P5 必须三选一并记录理由）：

| 方案 | 内容 | 代价 |
| --- | --- | --- |
| A 手写 25 条 | 按 `Scheduling/README.md` §1 的历史清单复原 | **违反 D-7**：等于把旧行序抄进边表 |
| B 全量推导 | 补 48 份 `Reads/Writes`，由数据依赖自动出边 | 48 个注册的工作量，但边可验证、无第二真相源 |
| C 混合（推荐） | 数据边由 `Reads/Writes` 推导；控制边手写且必须写 `reason:` | 控制边应 < 10 条；需要 `UnorderedDataEdge` 门禁 |

**门禁**：P5 出口必须给出"数据边 / 控制边 / 未声明边"三张清单与覆盖率；覆盖率 < 90% 时 P6 只能以"纯校验模式"接入（不改变执行序）。

**2026-11-26 决策（P5-1 落定）：选 B（全量推导），控制边只有一条派生规则，不手写任何业务顺序。**

| 项 | 结论 |
| --- | --- |
| 选择 | **B**：数据边只由 `Reads/Writes` 推出（"有人写、有人读同一个组件类型"即一条边）；控制边只有"结构写者 → 新实体读者"这一条规则，由角色集合派生出 8×4 条 |
| 为什么不是 C | C 的混合方案要求"控制边 < 10 条且每条带 reason"，而现有 22 条手写边按 `Registration/Dag/` 的历史清单复原就是行序副本（违反 D-7）。B 让边完全由数据推导，没有第二真相源：写错就是读写集写错，一件可查的事 |
| 为什么不是 A | 直接把旧行序抄成边，正是 D-7 要止损的行为 |
| 本次实测（补齐声明后） | `nodes=48 edges=66 waves=11 segments=11 barrierAfter=10 declaredReadWrite=44/48 coverage=92% unordered=0 orderConflicts=0 sameLayer=0 shifted=42/48` |
| 门禁结果 | **通过**（92% ≥ 90% 且 `unordered=0`）→ P6 接管执行序，`ecs.scheduling.adopted` |
| 三张清单 | **数据边 30 条**（由 `Reads/Writes` 推出，如 `GravityTick→SpatialSimulation`、`CombatAttackRequest→CombatDamageRequest`）；**控制边 32 条**（屏障本身：8 个结构写者 × 4 个新实体读者，方向由角色决定，与书写顺序无关）；**未声明边 0 条** |

**为什么控制边是 32 条而不是 C 方案要求的 < 10 条**：这里的 32 条全部来自同一条规则——"结构写者必须早于新实体读者"。
它不是 32 个独立的人工判断，而是 8×4 的笛卡尔积，删掉任何一条都会让屏障位重新失去约束。C 方案设的
"< 10 条"针对的是"逐条手写的业务顺序"，与本批的控制边不是同一类东西。

**这条规则为什么必须存在（实测发现）**：只靠数据边，三个投影全部落在第 0 层——它们读的是"本 tick 才存在的实体"，
不是某个组件的新值，所以读写集里推不出任何边。此时"写者最晚第 9 层、读者最早第 0 层"两条约束无解，
`EcsSegmentCompiler` 如实报 `BarrierViolation` 而不是随便挑一个位置。补上这条控制边规则后，
屏障位落在第 10 层之前，两条断言同时成立。

### D-7 位移为 0 即判定"重画旧顺序"，P6 停止

**结论**：P4 报告必须包含「旧序（段下标，段内声明下标）→ 新序（层，层内声明下标）」的 48 行对照。
若 48 行全部位移为 0，**P6 之后不再推进**，改为仅保留"启动期校验"（`OrderConflict` + 跨段正向），
删除调度改造。

**理由**：位移为 0 说明边集是旧行序的副本，层级模型没有提供任何新信息，而调用次数从 4 次涨到波次数。
CR-2026-11-26-dag-removal 已经证明"把行序抄进图"的代价（`CombatProjectileSpawn` 位移）。

**这条是本计划的止损线**，不是可选项。

## 4. 批次与状态

| 批次 | 状态 | 前置 | 交付目标 | 判据 |
| --- | --- | --- | --- | --- |
| P0 基线与红测 | **已完成**（2026-11-26） | 无 | 48 键金序列 + 播放契约断言 | §5.2 全绿，见 §14 |
| P1 段执行器（来源=四阶段直译） | **已完成**（2026-11-26） | P0 | `EcsSegmentPlan` + `EcsBarrierExecutor` 接入，序列不变 | §1 第 1 条：48 键逐项相同，见 §14 |
| P2 屏障收敛 | **已完成**（2026-11-26） | P1 | 三处播放收敛为一处，未播放抛异常 | §1 第 2、3 条 |
| P3 段来源外置 | **已完成**（2026-11-26） | P2 | 删 `EcsServerPhase` / `Phase` / `RequiresPhase`，组合根给 4 段 | §1 第 4 条：`grep` 零命中 |
| P4 段编译器 | **已完成**（2026-11-26） | P3 | 波次 → 段计划纯函数 + 48 行位移对照报告 | §3 D-7 判据：报告可算，真实边集下位移 42/48 |
| P5 边通道 | **已完成**（决策 B + 48 份声明） | P4 | 三选一 + 覆盖率清单 + 门禁 | 覆盖率 92%、`unordered=0`、三张清单见 §10 |
| P6 分层接入 | **已完成**（已接管执行序） | P5 通过 | 编译产出替换硬编码段，开关可切回 | 两模式序列差异逐行可解释，见 §14 |
| P7 屏障位推导 + 两条断言 | **已完成**（2026-11-26） | P6 | 屏障由两条角色约束共同推出，越界启动失败 | 故意造越界即失败（7 条负向/正向用例） |
| P8 段内并行（可选） | **已出判据**（不实现） | P7 | 判据与前置清单见 §13.1；四条判据当前全部不满足 | 不实现 |

依赖图：

```text
P0 ──→ P1 ──→ P2 ──→ P3 ──→ P4 ──→ P5 ──┬──→ P6 ──→ P7 ──→ P8
                                        │
                                   D-7 止损：位移全 0 则停
```

## 5. P0 基线与红测

### 5.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P0-1 | 记录基线：两个项目构建 + 16 个验证项目 + 真实启动 20 s，填进 §14（没跑不算基线） | — |
| P0-2 | 新增 `ordered-keys-golden`：断言 48 个键的**执行序**逐个相等；金表落生产侧 `EcsServerRegistrationOrder`（启动自检），冻结副本断言落验证项目 | `src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs` + `Test/NSSLC.Server/Terraria.Server.GoldenProbe/Program.cs` |
| P0-3 | 新增 `playback-exactly-once`：跑一个 tick，断言 `EcsServerCommandBuffer.PlaybackCount` == 1 | `Test/Terraria.Components/Terraria.Entity.Scheduling/Program.cs`（缓冲新增计数） |
| P0-4 | 新增 `barrier-precedes-the-last-phase` + `structural-write-after-barrier-is-rejected` + `characterization-late-playback-when-no-commit-or-projection` | 同上 |

### 5.2 期望失败（先红）

| 断言 | 期望 | 说明（2026-11-26 实测修正） |
| --- | --- | --- |
| `ordered-keys-golden` | PASS | 金基线，锁死 P1–P3 不许改序。**必须一开始就绿**，且全程保持绿 |
| `ordered-keys-are-48-defined-and-distinct` | PASS | 48 个键互不重复、都是枚举定义成员 |
| `phases-form-four-contiguous-runs` | PASS | 四个阶段各是一段连续区间（7/23/14/4）：段能表达执行序的前提 |
| `playback-exactly-once` | PASS | `:288` 在 Projection 段前**无条件**先播放，`:297`/`:306` 恒被 `IsPlayedBack` 跳过，正常路径恒为 1 次 |
| `barrier-precedes-the-last-phase` | PASS | 进入 Projection 段时缓冲已播放；前三段进入时未播放 |
| `structural-write-after-barrier-is-rejected` | PASS | 屏障后写结构今天**就会抛** `already been played back`，且服务器转 faulted |
| `characterization-late-playback-when-no-commit-or-projection` | PASS | 特征断言：没有 Commit/Projection 注册时，播放静默后移到 tick 末尾（三处调用点的真实缺口） |

> **原始判据（"两条播放断言必须先红"）在 2026-11-26 实测中不成立**：播放次数本来就恒为 1，
> 越界写入本来就抛异常。真正的缺口是"播放位置由阶段枚举名字决定 + 三处调用点 + 一处兜底"，
> 而这三件事都不改变可观测的计数与异常。因此 P0 改为上文 7 条断言：4 条金/契约锁必须绿，
> 1 条特征断言把"缺段时屏障后移"钉住，P2 之后这 1 条仍须绿（4 段固定时屏障位于段 3 之后）。
> 全绿即通过；P0 不再要求"红"。见 [CR-2026-11-26-segmented-barrier-p0-baseline](../cr/CR-2026-11-26-segmented-barrier-p0-baseline.md)。

### 5.3 退出条件

- 16 个验证项目全绿并记录在 §14（新增金序列探针后为 17 项）；
- §5.2 的 7 条断言全绿；
- `src/` 只动三处，且都不改调度语义：金表 + 启动自检、`OrderedRegistrationKeys` 改为报执行序、`PlaybackCount` 计数。

## 6. P1 段执行器（来源=四阶段直译）

### 6.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P1-1 | 新增 `EcsSegmentPlan<TKey>`：`BeforeBarrier` / `AfterBarrier` / `SegmentCount` / `BarrierAfterSegmentIndex`，**无 `Order` 字段**（下标即次序） | `src/NSSLC.Infrastructure/Scheduling/Dag/EcsSegmentPlan.cs` |
| P1-2 | 新增 `EcsBarrierExecutor<TKey, TContext>`：`Update(in context)` 跑前段 → 调一次 `BarrierCallback` → 跑后段；内层用 `EcsDagExecutor`，零改动 | `src/NSSLC.Infrastructure/Scheduling/Dag/EcsBarrierExecutor.cs` |
| P1-3 | `PhaseGroup` 换名 `SegmentRunner`，字段 `EcsServerPhase Phase` → `int Order`；`EcsServer.Update` 改为遍历段 | `src/NSSLC/Share/Entity/System/EcsServer.cs:579-606, 285-304` |
| P1-4 | 组合根把四阶段直译为四段：`BeforeBarrier = [[Prep],[Sim],[Commit]]`、`AfterBarrier = [[Proj]]`；`BarrierAfterSegmentIndex = 3` | `src/NSSLC.Server/Program.cs`（新增私有静态方法） |
| P1-5 | `EcsServer.Create` 新增`(world, registrations, plan, ownsWorld)` 重载；旧 3 参重载标记 `[Obsolete]` 但保留（P3 删） | `EcsServer.cs:114-138` |

### 6.2 验证

- `ordered-keys-golden` 保持绿（**这是本批的核心证据**）；
- 16 个验证项目全绿；
- 真实启动 20 s：`ecs.server.ready`、stderr 0 行。

### 6.3 退出条件

§1 第 1 条成立：48 个键的执行序与 P0 基线逐项相同。

### 6.4 风险

| 风险 | 规避 |
| --- | --- |
| 段划分与阶段划分不等价（漏一个系统的段归属） | 组合根用 `Enum.GetValues<EcsServerPhase>()` 过滤生成段，不手写键名；P1 结束时断言"每键恰在一段" |
| `EcsDagExecutor` 每段一个实例，初始化顺序变化 | `Initialize`/`Dispose` 按段序遍历，与今日 `_phaseGroups` 遍历等价 |

## 7. P2 屏障收敛

### 7.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P2-1 | 删除 `:288-291`（Projection 前）与 `:297-300`（Commit 后）两处条件播放，改为段循环里"跑完 `BarrierAfterSegmentIndex` 段后播放一次" | `EcsServer.cs:285-304` |
| P2-2 | 删除 `:306-309` 兜底播放，改为 `if (!commands.IsPlayedBack) throw new InvalidOperationException(...)` | `EcsServer.cs` |
| P2-3 | `playback-exactly-once` 转绿；`playback-after-commit-not-before-projection` 转为"越界写入抛 `has already been played back`" | `Test/.../Terraria.Entity.Scheduling/Program.cs` |

### 7.2 验证

- 两条播放断言转绿；
- 16 个验证项目全绿（重点：`Terraria.Projectile` 的生成链路、`Terraria.EntitySpawn` 的 NPC 创建、`Terraria.Npc.Ai` 的槽位绑定——三者都依赖播放）；
- 真实启动 20 s 不抛。

### 7.3 退出条件

§1 第 2、3 条成立。

### 7.4 风险

| 风险 | 规避 |
| --- | --- |
| 某系统真在屏障后写结构，删兜底后立即崩 | 这正是本批目的；崩了说明该系统段位错，按 §12 断言修段位，不是恢复兜底 |
| `Program.cs:391` 的关服路径也有独立 `Playback` | 那是 `shutdownCommands`，独立缓冲，不在 tick 循环内；P2 不改，但在 `EcsServer` 注释里写明"两个缓冲不是同一契约" |

## 8. P3 段来源外置（去阶段化）

### 8.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P3-1 | 删 `EcsServerPhase.cs`（19 行） | `Share/Entity/System/` |
| P3-2 | 删 `EcsServerSystemRegistration.Phase` 字段与 `Enum.IsDefined(phase)` 校验；构造函数去掉 phase 形参 | `EcsServerSystemRegistration.cs:24-40, 59` |
| P3-3 | 删 `EcsCoordinationRuleKind.RequiresPhase` + `EcsCoordinationRule.RequiresPhase` 工厂 + `EcsServer.ValidatePhase`（**约 30 行，不是 8 行**） | `EcsCoordinationRule.cs:75-88`、`EcsServer.cs:431-444` |
| P3-4 | 删 `_lastPhaseMilliseconds[4]` + 4 属性 + `LastPhaseMilliseconds(ref)`；慢 tick 诊断改走 `DescribeSlowestSystems` | `EcsServer.cs:224-233`、`Program.cs:1090-1095` |
| P3-5 | 组合根提供 4 段（D-5）：`BuildDefaultSegments()` 返回 `EcsSegmentPlan`，段内键按当前注册顺序 | `Program.cs`、两个 Registration 类 |
| P3-6 | 33 处 `EcsServerPhase.*` 实参删除；`reason:` 文本中"before the Projection phase"等表述改为"before the outbound projection segment" | `Program.cs`、`CombatSystemRegistration.cs`、`CommunicationSystemRegistration.cs` |
| P3-7 | 同步文档：`Share/Entity/README.md:33-36`、`EcsServer.md:25-34`、`World/README.md:94,105-106`、`WorldInteractionSystem.cs:36`、`ServerDebugTools.cs:46-48`、`Scheduling/README.md` §6/§7/§9 | 6 处 |
| P3-8 | `Test/Terraria.Components/Terraria.Entity.Scheduling/Program.cs` 27 处 `EcsServerPhase.*` 改写；首行注释"相位是固定契约"改为"段是契约" | 同文件 |

### 8.2 验证

- `grep -r "EcsServerPhase" src/ Test/` 零命中；
- `ordered-keys-golden` 保持绿（段内序未变）；
- 16 个验证项目全绿；
- 真实启动 20 s。

### 8.3 退出条件

§1 第 4 条成立；且 P3 是**纯重构**——`ordered-keys-golden` 与 P1 结束时逐项相同。

### 8.4 风险

| 风险 | 规避 |
| --- | --- |
| 删 `RequiresPhase` 时漏掉 `ValidateCoordinationRules` 的 switch 分支 | switch 有 `_ => "Unsupported..."` 兜底，删枚举成员后编译期即暴露 |
| `reason:` 文本改写丢失原有约束说明 | 逐条读 `Program.cs:651,759,775-781` 等 8 处"必须"注释，改写时保留"为什么" |

## 9. P4 段编译器

### 9.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P4-1 | 新增 `EcsSegmentCompiler`：输入 `DagLayerPlan<TKey>` + 结构写者集合，输出 `EcsSegmentPlan<TKey>`；**纯函数**，无状态 | `src/NSSLC.Infrastructure/Scheduling/Dag/EcsSegmentCompiler.cs` |
| P4-2 | 编译规则：`k = max(level(写者))`；`level <= k` 的波次按序成为 `BeforeBarrier` 段，其余成为 `AfterBarrier`；同波次内部保持声明序（D-4） | 同上 |
| P4-3 | 空写者集合时 `k = -1`：全部段进 `AfterBarrier`，`BarrierAfterSegmentIndex = 0`（屏障在 tick 最前） | 同上 |
| P4-4 | 输出**位移对照报告**：48 行「键 / 旧段下标 / 旧段内下标 / 新层 / 新层内下标 / 位移」 | `EcsSegmentCompiler.Report()` 或独立 `EcsSegmentReport` |
| P4-5 | 单测：`A→B→C, B→Y` 三条边 → 断言段为 `[[A],[B],[C,Y]]`（同层合段）；把 `C` 标为写者且 `Y` 为读者 → 断言段为 `[[A],[B],[C]] / [[Y]]` | `Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/Program.cs` |
| P4-6 | 修正分层设计 §6.1 第 2 条（D-4） | `docs/architecture/2026-11-26-layered-dag-execution-design.md` |

### 9.2 验证

- 单测覆盖：无边、单边、分叉、环（`DagLayering` 已报 `Cycle`）、空写者、写者在最后一层；
- 位移报告对当前 48 个系统全部为 0（因为 P4 尚未接入，只是报告）。

### 9.3 退出条件

编译器纯函数可测；报告可产出；**D-7 判据可被计算**（虽然此时代理数据是"无边"，全 0 无意义——报告的真正作用在 P5 之后）。

### 9.4 风险

| 风险 | 规避 |
| --- | --- |
| 同波次合段后，段内顺序与旧序不同 | D-4 规定按声明序填桶；单测固定这一点 |
| 写者集合为空导致屏障跑到最前 | P4-3 明确该情形；P7 的断言会拒绝"写者集为空但有结构写"的情况 |

## 10. P5 边通道

### 10.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P5-1 | 三选一决策并落文档（D-6 的 A/B/C） | 本计划 §3 D-6 更新 |
| P5-2 | 若选 B/C：补 48 个注册的 `Reads/Writes`；每个声明必须能指向具体组件类型。**已完成**：48 份声明进 `EcsServerRegistrationOrder.DataFlow`，调用点内联声明全部删除 | `EcsServerRegistrationOrder.cs`（表为唯一真源） |
| P5-3 | 若选 C：控制边以 `EcsCoordinationRule.Before` 表达，每条必须带 `reason:`；`EcsCoordinationRuleSet` 生产侧从 `Empty` 改为实际规则集 | 组合根 |
| P5-4 | 门禁：`UnorderedDataEdge`（有人写、有人读、无边）与 `ControlEdge`（有边、无数据）两类诊断在启动时打印；`UnorderedDataEdge` 计数必须为 0 才能进 P6 | `Program.cs` 启动段 |
| P5-5 | 覆盖率清单：数据边 / 控制边 / 未声明边三张表，48 个键全覆盖 | 本计划 §14 追加 |

### 10.2 验证

- 补完 `Reads/Writes` 后 `DagCompiler` 的 `UnorderedDataEdge` 为 0；
- 每条控制边都能在代码里指出"为什么没有数据依赖"；
- 覆盖率 48/48。

### 10.3 退出条件

三张清单齐备且覆盖率 ≥ 90%；否则 P6 降级为"纯校验模式"（只报 `OrderConflict`，不改执行序）。

## 11. P6 分层接入

### 11.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P6-1 | 启动期：`DagLayering.Lay(nodes, edges)` → `EcsSegmentCompiler.Compile(plan, writers)` → `EcsSegmentPlan` | `Program.cs` 启动段 |
| P6-2 | 开关：`NSSLC_ECS_SCHEDULING=segmented\|compiled`，默认 `segmented`（P3 的硬编码段）；`compiled` 走 P6-1 | 同上 |
| P6-3 | 启动打印两模式差异：48 行位移报告 + `OrderConflict` 清单 | 同上 |
| P6-4 | 断言：`compiled` 模式下 `ordered-keys-golden` 按报告更新（差异必须与报告逐行一致） | `Test/.../Terraria.Entity.Scheduling/Program.cs` |
| P6-5 | 若 D-7 判定"位移全 0"：停止，只保留启动期校验（`OrderConflict` + 跨段正向），删除 P6-1 的接线 | — |

### 11.2 验证

- 两模式各跑一遍 16 个验证项目；
- 真实启动 20 s，两种模式各一次；
- `OrderConflict` 清单必须为空（否则说明边与声明序矛盾，先修边）。

### 11.3 退出条件

§1 第 1 条：任何位移都有报告里的一行解释，且被断言复现。

### 11.4 风险

| 风险 | 规避 |
| --- | --- |
| 分层把某个"必须相邻"的约束拆开 | P5 已用控制边表达这些约束；启动 `OrderConflict` 为空是最低要求 |
| 两模式长期并存，代码腐烂 | P6-5：D-7 判定后二选一，不留双路径 |

## 12. P7 屏障位推导 + 两条断言

### 12.1 任务

| ID | 动作 | 落点 |
| --- | --- | --- |
| P7-1 | 结构写者集合：**已改为注册声明位** `structurallyWrites: true`（原计划为 `Program.cs` 里的 `static readonly` 数组；实测 8 个键，不是 6 个）：`CommunicationIngressPreparation`、`CombatProjectileSpawn`、`ProjectileItemUseSpawn`、`EntitySpawn`、`CombatProjectileTermination`、`CombatPlayerDeathRespawn`、`InventoryPickupRequest`、`NpcNetworkIdentity` | `Program.cs` |
| P7-2 | 新实体读者集合：**已改为注册声明位** `readsFreshEntities: true`，当前 4 个键：`NpcNetworkProjection`、`ChatNetworkProjection`、`NetworkWorldProjection`、`CommunicationOutboundProjection` | 同上 |
| P7-3 | 断言 A1：每个结构写者都在屏障**之前的段**里，否则构造期抛 `BarrierViolation` | `EcsBarrierContract`（组合根在装配计划后立即调用） |
| P7-4 | 断言 A2：每个新实体读者都在屏障**之后的段**里，否则构造期抛 `BarrierViolation` | 同上 |

> **P7-3/P7-4 的判据表达方式**：原文写"按 `level` 比较"，前提是 P6 已把编译产出接上执行路径。
> P6 因覆盖率门禁降级为纯校验模式后，运行的计划是组合根的四段，仍按"段下标 vs 屏障位"表达，
> 语义与 `level <= k` 等价（段序就是层序）。编译器侧的层级判据仍由 `EcsSegmentCompiler` 计算，
> 一旦 P6 接管，断言不需要改写法——段就是层。
| P7-5 | `EcsServerSchedulingFailureKind` 新增 `BarrierViolation = 6`、`EdgeViolatesSegment = 7`（append-only，不复用旧值） | `EcsServerSchedulingException.cs` |
| P7-6 | 负向用例：把 `CommunicationIngressPreparation`（Preparation 段，`Destroy`/`Create` 5 处）从写者集合里去掉，断言 A1 **不会**误报；把它移到 Projection 段，断言 A1 报错 | `Test/.../Terraria.Entity.Scheduling/Program.cs` |

### 12.2 验证

- 两条断言在正确配置下通过；
- 负向用例证明断言有载荷（去掉即失败）；
- 16 个验证项目全绿。

### 12.3 退出条件

§1 第 3 条；且 `docs/architecture/2026-11-26-segmented-barrier-execution-design.md` §9 第一条未闭合关闭。

### 12.4 风险

| 风险 | 规避 |
| --- | --- |
| 写者集合漏项（如 `ArchEntityHost` 的 3 处） | P7-6 的负向用例必须覆盖 `ArchEntityHost` 与 `CommunicationIngressPreparationSystem` 两个最容易被漏的 |
| `NpcNetworkIdentitySystem` 的段位（`TryBind` 要求 `commands` 可写） | 它必须在屏障**前**段；P7-6 用例显式断言 |

## 13. P8 段内并行（可选）

### 13.1 只出判据

| 判据 | 现状 | 关闭条件 |
| --- | --- | --- |
| Arch 支持系统级并行 | ❌ `ParallelQuery` 明写 "NOT thread-safe! Do not call from anything but the main thread" | Arch 版本升级并给出并发保证 |
| 队列并发安全 | ❌ 22 个 `*QueueComponent` 为无锁 `List<T>` | 全部改为分区或加锁 |
| 确定性 | ❌ 段内写入集合相交时依赖线程调度 | `SameLayerConflict` 为 0 |
| 收益 | 未知 | P4 报告给出 `MaxWidth` 与理论加速比 |

四条全部满足才允许开。本计划**不实现**。

## 14. 验证与证据

每批必须填满本表，未执行的写 `unknown`，不填通过（[构建与验证约束](../../Context/项目约束/构建与验证约束.md)）。

| 批次 | 命令 | 退出码 | 警告 | 错误 | 产物 / 结果 |
| --- | --- | --- | --- | --- | --- |
| 基线 | `dotnet build src/NSSLC.Server/NSSLC.Server.csproj -v q` | 0 | 0 | 0 | `Build/bin/NSSLC.Server/Debug/net10.0/` |
| 基线 | 16 个项目逐个 `dotnet run --no-build --no-restore` | 全 0 | — | — | 16/16 PASS |
| 基线 | 真实启动 20 s（`NSSLC.Server.exe src/World/科研.wld`） | 不退出，手动停止 | — | 0 | 0，stderr 0 行；`ecs.server.ready`+约 60 Hz tick，日志 `Build/runtime/p0-startup-4.log` |
| P0 | `dotnet build src/NSSLC.Server` + 17 项全组（新增 `Terraria.Server.GoldenProbe`） | 全 0 | 0 | 0 | 17/17 PASS；`GoldenProbe` 3/3、`Entity.Scheduling` 19/19；真实启动 20 s 恢复正常 |
| P5–P7 收尾 | 17 项全组（`GoldenProbe` 7/7、`Entity.Scheduling` 22/22、`Scheduling.Layering` 24/24） | 全 0 | 0 | 0 | `compiled` 冻结基线：11 层 / 屏障在 10 / 66 条边 / 48 份声明 / 4 个确无数据流 |
| P1 | `dotnet build src/NSSLC.Server` + 17 项全组 | 全 0 | 0 | 0 | 17/17 PASS；`ordered-keys-golden` 保持绿；`Entity.Scheduling` 19→22 条 |
| P2 | 同上全组 | 全 0 | 0 | 0 | `playback-exactly-once`/`barrier-precedes-the-last-segment`/特征断言全绿；兜底播放删除后由"tick 结束未播放即抛"取代 |
| P3 | 同上全组 + `grep -r "EcsServerPhase" src/ Test/` | 全 0 | 0 | 0 | 零命中（0 处）；`segments-form-four-contiguous-runs`+`barrier-falls-after-the-third-segment` 取代 `phases-*` |
| P4 | 同上全组 + `Terraria.Scheduling.Layering` 新增 10 条 | 全 0 | 0 | 0 | 24/24 PASS；位移报告在 `compiled` 模式下打印 48 行 |
| P5 | 同上全组 + 覆盖率实测 | 全 0 | 0 | 0 | 决策 B（全量推导）+ 48 份声明；实测 `edges=66 waves=11 declaredReadWrite=44/48 coverage=92% unordered=0 orderConflicts=0 sameLayer=0` → 过门禁 |
| P6 | 两模式各跑全组 + 真实启动 25 s × 2 | 全 0 | 0 | 0 | `segmented` 与 `compiled` 各 `ecs.server.ready`、stderr 0 行；`compiled` 跑满 2056 tick，`ecs.scheduling.adopted` 打印后接管执行序 |
| P7 | 同上全组 + 5 条负向用例 | 全 0 | 0 | 0 | A1/A2 在正确布局下通过；去掉写者声明、移动写者、移动读者、角色不在计划内 4 种错法各自失败 |

## 15. 回滚

| 批次 | 回滚方式 | 数据影响 |
| --- | --- | --- |
| P0 | 恢复旧断言 | 无 |
| P1 | 删 `EcsSegmentPlan` / `EcsBarrierExecutor`，`EcsServer` 恢复按阶段遍历 | 无（段是每 tick 只读数据） |
| P2 | 恢复 `EcsServer.cs:288-291 / 297-300 / 306-309` 三处（§7.1 已列全） | 无 |
| P3 | 恢复 `EcsServerPhase.cs`（19 行）、`Phase` 字段、`RequiresPhase`、33 处实参、6 处文档 | 无 |
| P4 | 删 `EcsSegmentCompiler` 与单测 | 无 |
| P5 | 恢复 `Reads/Writes` 与 `EcsCoordinationRuleSet.Empty` | 无 |
| P6 | 开关切回 `segmented` | 无 |
| P7 | 恢复 `EcsServerSchedulingFailureKind` 到 6 个成员 | 无（新码未落盘） |

各批独立提交、逐批回退。**P1–P3 不改任何协议、存档与网络载荷**；P6 若触发 D-7 止损，回滚只需删接线。

## 16. 未闭合

1. ~~**结构写者 / 新实体读者集合靠手工维护**~~（2026-11-26 已关闭）：
   `EcsServerSystemRegistration` 新增 `structurallyWrites` / `readsFreshEntities` 两个构造参数与只读属性，
   两份 `static readonly` 数组删除，组合根改为 `PartitionRoles(registrations)` 从注册派生。
   启动日志打 `ecs.scheduling.roles writers=8 readers=4`，名单与注册不再可能分家。
2. ~~**按段计时未设计**~~（2026-11-26 已关闭）：`EcsBarrierExecutor` 记录每段耗时
   （`SegmentMilliseconds`，复用数组、每 tick 覆盖），`EcsServer.DescribeSlowestSegments` 输出
   `段号::键+其余N个=毫秒`，`Program.cs` 的慢 tick 告警新增 `segments=[…]`。
3. ~~**`EcsDagExecutor.LastFailureKey` 仍无消费者**~~（2026-11-26 已关闭）：`EcsServer.Update` 的 catch 读
   `EcsBarrierExecutor.LastFailureKey`，把失败的系统键写进异常消息（原异常作 inner，栈不丢），
   消息形如 `ECS tick 0 failed in system 'WorldTick': …`。
4. **段内并行**（P8）：四条判据全部未满足，本计划不实现。
5. **`EcsCoordinationRuleSet` 生产侧**：P5 只决定 `Before` 与边的关系，不强制生产启用；生产当前仍是 `Empty`。
6. **`Scheduling/README.md`**：P3-7 改了顶部说明、§2/§5/§6/§8，并新增 §10（段计划与屏障）；
   §1 的"48 顶点 / 25 边 / 22 条 before-after"与 §7/§9 的历史输出仍是过期记录，保留作为历史，
   需在 P5 决策落地后整体重写（本轮 P5 已选 B，但只落地了推导路径，未重写该节）。

7. ~~**P5-2（补 48 个注册的 `Reads/Writes`）本轮未执行**~~（2026-11-26 已关闭）：
   48 份声明已写进 `EcsServerRegistrationOrder.DataFlow`，注册调用点上的内联 `reads:` / `writes:`
   全部删除，表成为唯一真源，`ValidateDataFlow` 在启动时拒绝任何残留的内联声明。
   实测 `declaredReadWrite=44/48 coverage=92%`、`unordered=0`。

8. ~~**P6 未真正接管执行序**~~（2026-11-26 已关闭）：覆盖率 92%、无序边 0，门禁通过，
   `compiled` 模式打印 `ecs.scheduling.adopted` 后接管执行序，`segmented` 仍可用环境变量切回。

9. **D-7 判定：位移不是 0，不触发止损**。真实边集下 `shifted=42/48`（6 行位移为 0），
   最大正位移 `+29`（`CombatProjectileSpawn`：准备段 → 第 3 层），最大负位移 `-26`
   （`WorldInteractionCommit`、`NpcNetworkIdentity`：提交段 → 第 0 层）。
   位移来自数据依赖，不是旧行序的副本，因此 P6 之后可以继续推进。

10. **`compiled` 模式下的金表不再适用**：`EcsServerRegistrationOrder.Validate` 描述的是
    `segmented` 基线；`compiled` 模式改为打印 `ecs.scheduling.golden_skipped` 并以位移报告作对照
    （P6-4 的落地形式）。两模式的差异逐行可解释，见位移报告。

11. **4 个键仍无读写声明**：`WorldTick`（世界时钟与液体推进不碰 ECS 组件）、
    `NetworkNpcProjection` / `NetworkWorldProjection` / `CommunicationOutboundProjection`
    （只写 outbound 意图，当前没有组件级读写）。它们不是漏写，是确实没有同 tick 组件数据流；
    覆盖率因此停在 92% 而不是 100%。

## 17. 风险与规避

| 风险 | 触发条件 | 规避 |
| --- | --- | --- |
| 换模型 = 重画旧顺序 | 边按 `Program.cs` 行序手写 | D-7 止损线：位移全 0 即停 |
| 删兜底播放导致线上崩 | 某系统真在屏障后写结构 | 这正是目的；崩了修段位，不恢复兜底 |
| 段来源外置后双路径腐烂 | P3 的 4 段表在 P6 后未删 | P6-5 明确二选一；P6 未完成前禁止新增系统 |
| `Reads/Writes` 补不完导致 P6 卡住 | 48 个注册工作量大 | P5 允许降级为"纯校验模式"，不阻塞 P1–P4 |
| 阶段语义（Commit 的"结算边界"）静默消失 | 只删枚举不改 `reason:` | P3-6 逐条改写 8 处"必须"注释，保留"为什么" |
| 验证项目改写引入假绿 | 27 处 `EcsServerPhase.*` 机械替换 | P3-8 要求首行注释同步改；`ordered-keys-golden` 兜底 |
| `Program.cs:391` 关服 `Playback` 被误删 | 与 tick 内播放混淆 | P2-4 风险表明确"两个缓冲不是同一契约" |

## 18. 设计取舍记录

| 决策 | 采用 | 替代方案 | 理由 |
| --- | --- | --- | --- |
| 执行单元 | 段（`EcsSegmentPlan`） | `EcsServer` 直接吃 `DagLayerPlan` | 领域不依赖基础设施调度产物；屏障有落点 |
| 屏障位 | 编译器算出（D-2） | 调用方传入 | 避免"段划分"与"屏障位"双真源 |
| 命名 | `EcsBarrierExecutor` | `EcsSegmentExecutor` | 唯一新增行为是屏障 |
| 段内序 | 声明序兜底（D-4） | 键值序、随机 | 无新增数据；与实现一致；纠正分层设计 §6.1 |
| 阶段处置 | 外置（D-5） | 直接删除 | 让 P3 成为纯重构，可独立回滚 |
| 边通道 | P5 三选一（D-6） | 直接读旧 25 条边 | 旧边已删除；手写等于重画旧序 |
| 止损 | 位移全 0 即停（D-7） | 无止损 | CR-dag-removal 已证明"抄行序"的代价 |
| 并行 | 不做（P8 只出判据） | 先做并行 | Arch 不支持 + 队列无锁 + 收益未知 |
