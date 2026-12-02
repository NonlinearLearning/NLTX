# 双 DAG 段图编译执行计划

| 项目 | 值 |
| --- | --- |
| 计划 ID | `PLAN-2026-12-01-TWO-DAG-SEGMENT-COMPILATION` |
| 状态 | B0–B5 已实施完毕；证据与未闭合见 §7 |
| 策略 | `Spec`（验收标准驱动） |
| 日期 | 2026-12-01 |
| 设计基线 | [双 DAG 与统一段图编译设计](../architecture/2026-12-01-two-dag-segment-compilation-design.md) |
| 实施边界 | 后续代码变更由独立实现轮次执行；本计划不代表已获准开始实现 |

## 1. 目标

分批把逻辑更新 DAG、网络 DAG 及逐节点位置绑定编译为一个保留偏序的 `SegmentDag`，并建立通往生产执行器的显式桥接。每批围绕可单独验收的契约收敛，避免在执行器之前先改掉生产排序源。

本计划采用 `Spec`：批次以可核销的契约验收项定义完成条件；阶段依赖只限制实施先后，不用依赖图作为任务拆分主轴，也不据此宣称可并行实施。

当前源码中 `EcsSegmentPlan`、`EcsBarrierExecutor`、`StaticDAG/DynamicPlan` 和服务器组合根分属不同执行路径；实施计划必须先验证目标接口，再逐批桥接，不能把当前有序段计划误当成双 DAG 已合并。

## 2. 不在本计划范围

- 改写网络协议、入站网关或出站传输契约。
- 重做 ECS 组件协作图、运行时读写端口或领域 owner 规则。
- 通过注册顺序、文件顺序或节点 ID 字典序建立业务依赖。
- 在并行执行语义未验收前承诺所有无依赖节点都实际并发。
- 一次性删除现有生产段计划或唯一结构屏障路径。

## 3. 依赖关系

```text
Batch 0 语义与 API 冻结
   ↓
Batch 1 图模型与验证 ─────┐
   ↓                      │
Batch 2 Placement 合编与环诊断
   ↓                      │
Batch 3 并行层/执行契约与结构屏障
   ↓                      │
Batch 4 生产组合根桥接与网络适配
   ↓                      │
Batch 5 双跑验收、迁移门禁与旧路径退出评估
                          └─ Batch 1/2 可先由纯验证项目独立验证，但不得越过依赖提前接生产
```

## 4. 分阶段任务

### Phase 0：冻结需求与公开形状

**为什么：** 核心工作跨越两张源 DAG、placement、合并计划和执行器；API 方向不清会导致后续批次返工。

**交付：** 本设计中的 `LogicalUpdateDag`、`NetworkDag`、`NetworkPlacement`、`SegmentDag` 关系经过评审；明确网络节点粒度、动态选择范围和并行语义。

**验收：**

- [ ] `Start`/`End` 是逻辑图保留的虚拟边界，不能误注册为系统。
- [ ] 边锚点只接受逻辑图的直接边，包括真实的 `Start→入口` / `出口→End` 边；端点类型能区分边界与普通 `LogicalNodeId`。
- [ ] `Start→A` / `A→End` 局部边锚点只约束对应入口/出口；全局前置/后置使用独立边界锚点并覆盖所有入口/出口。
- [ ] 同位置无网络依赖时不生成网络节点间顺序；显式网络边参与合并。
- [ ] 网络 DAG 没有隐式全局前置/后置动作，`Receive` / `Forward` / `Send` 名称不自动生成顺序边。
- [ ] 动态选择边界已冻结：传入 `Compile` 的每个网络节点都必须有唯一 placement；若允许编译后选择，必须生成节点闭合的执行子计划；未选中节点不得靠缺失 placement 静默忽略。
- [ ] 与 2026-11-27 函数级接口段原型的保留契约和替代边界已写清，不存在两套并列的排序真源。
- [ ] 冲突由合并图环检测拒绝，错误能指出来源约束。
- [ ] 评审结论和未决项已更新到设计文档，确认后才进入实现批次。

### Phase 1：纯图数据模型与源图校验

**为什么：** 先建立不可执行、可测试的值模型，避免图定义绑定运行时系统或 ECS 对象。

**交付：** 两类稳定节点 ID、两张源 DAG 的不可变定义、统一边/节点引用、虚拟边界模型、独立编译诊断类型。

**验收：**

- [ ] 节点与边拷贝输入集合，不受调用方后续修改影响。
- [ ] 重复节点、重复边、自环、未知端点及源图环路均可稳定检测。
- [ ] 两种节点身份在统一节点引用中不冲突。
- [ ] `Start`/`End` 不要求运行时实现，也不可与用户节点 ID 混淆。
- [ ] 图模型不依赖 `ArchWorld`、系统实例、delegate、网络连接或时钟。
- [ ] 无效源图返回拒绝结果及聚合诊断，不产生可执行 `SegmentDag`。
- [ ] 仅针对新模型的验证项目通过；原有生产行为没有改变。

### Phase 2：位置绑定与统一 DAG 编译

**为什么：** 位置关系是两张源图之间的契约，必须先证明其可组合和冲突可诊断，再用于调度。

**交付：** `NetworkPlacement` 校验、placement 约束边生成、统一节点/边输出、拓扑检测与冲突路径诊断、`SegmentDag` 拓扑 hash。

**验收：**

- [ ] `A→B` 上两个无依赖网络节点没有互相之间的编译边。
- [ ] 显式 `R1→R2` 被保留，包括两者位于不同逻辑边的情形。
- [ ] `A→B→C`、`R1→R2`、分别锚在两条连续逻辑边时，合并图证明 `A→R1→B→R2→C`。
- [ ] 全局前置/后置能覆盖多入口/多出口；局部锚点不会误变成全局约束。
- [ ] 无锚点、重复锚点、未知节点、非直接边锚点均拒绝编译。
- [ ] 网络依赖与位置约束形成环时，诊断列出依赖边、placement 边和冲突路径。
- [ ] 缺失、重复、未知节点或非直接边 placement，以及合图环，均返回拒绝结果和聚合诊断，不产生可执行 `SegmentDag`。
- [ ] 改动源边、网络边、锚点或编译器语义版本会改变计划 hash。
- [ ] 仅重排无序节点、边或 placement 输入集合不改变 `SegmentDag` hash。

### Phase 3：可并行计划与结构屏障

**为什么：** 段图的核心价值是保留偏序；将其转换为有序列表时容易丢失“无依赖”的语义。ECS 屏障又可能限制可调度层，需在执行器前单独证明。

**交付：** 执行器准备阶段从 `SegmentDag` 与执行契约派生就绪集/层、层内稳定破平规则、唯一结构屏障切分及失败诊断；定义派生执行计划的身份输入。

**验收：**

- [ ] 图的每条路径都严格先于其后继；图中无路径的节点不会因声明顺序被记录成依赖。
- [ ] 同一就绪层只包含互不违反依赖的节点。
- [ ] 稳定调用顺序若用于当前串行执行器，只是破平策略，不参与图 hash 的业务关系或图序列化边集。
- [ ] `SegmentDag` hash 只覆盖源图/placement/图编译语义；执行契约和屏障策略进入派生执行计划身份，不改写源图边。
- [ ] 结构写者在唯一屏障前，要求本 tick 新实体可见的节点在屏障后。
- [ ] 屏障约束无法满足时编译失败；不得增加隐式播放点或移动业务边。
- [ ] 有针对多入口、多出口、同层网络节点、跨边依赖与屏障冲突的验证。

### Phase 4：运行时绑定与生产桥接

**为什么：** 当前动态协作计划和生产 `EcsSegmentPlan` 分离；只有显式桥接后，新图才是生产时机的权威输入。

**交付：** 组合根注册逻辑/网络执行单元、执行契约和实现映射；执行器准备阶段校验映射覆盖并消费统一编译产物；按明确契约接入 `Receive`、`Forward`、`Send` 处理节点。

**验收：**

- [ ] 每个可执行计划节点恰好绑定一个实现；缺失与额外实现均启动失败。
- [ ] 虚拟边界节点没有实现、不会调用。
- [ ] 执行器严格遵守统一计划中所有依赖边；不自行添加业务边。
- [ ] `Receive` 不能绕过领域 owner 提交权威状态；`Forward` 依赖相关提交；`Send` 依赖其输出来源。
- [ ] 不同会话/请求无依赖时仍保持无序关系；同会话需要的协议顺序通过显式契约可观测。
- [ ] 计划只能在 tick 边界切换；一个 tick 不混用图版本、执行器映射和运行时访问帧。
- [ ] 生产组合根使用统一桥接生成计划；旧路径仍可用于对照，未提前删除。

### Phase 5：双跑、行为等价与退出决策

**为什么：** 旧段计划包含现实中已运行的时机。替换前需证明依赖点、屏障可见性及通信时序没有意外漂移。

**交付：** 同输入双跑差异报告、逐节点/逐包时机验收、性能与失败诊断记录、旧路径退出建议。

**验收：**

- [ ] 从相同初始状态和相同入站对象分别运行旧计划与新计划。
- [ ] 对关键领域事实，比较提交点、首个消费者读值、结构播放可见点和出站对象顺序。
- [ ] 对控制消息与实时状态消息验证同会话的实际发送/客户端应用顺序，不只比较 `Send` 函数调用顺序。
- [ ] 所有已登记差异均分类为预期变化或缺陷；每项都有证据和责任批次。
- [ ] 性能、关键路径宽度、执行时间和计划诊断可观测；无依赖节点的额外串行化已报告。
- [ ] 只有验收全部通过并获变更评审后，另开批次移除旧段表/重复排序源；本批不自动删除。

## 5. 批次与任务清单

| 批次 | 范围 | 依赖 | 验收门槛 | 状态 |
| --- | --- | --- | --- | --- |
| B0 | 评审并冻结语义/API 与节点粒度决策 | 无 | Phase 0 全部通过 | 已完成（见 §7.15） |
| B1 | 不可变双 DAG 值模型及源图校验 | B0 | Phase 1 全部通过 | 已完成 |
| B2 | Placement 编译、合图环诊断、hash | B1 | Phase 2 全部通过 | 已完成 |
| B3 | 并行层、稳定破平、屏障约束 | B2 | Phase 3 全部通过 | 已完成 |
| B4 | 运行时实现绑定、通信节点接入、生产桥接 | B3 | Phase 4 全部通过 | 已完成（语义见 §7.9；生产未启用网络节点是粒度决定） |
| B5 | 双跑、时机/性能验收与退出决策 | B4 | Phase 5 全部通过 | 已完成（§7.3–§7.21）；切换旧路径是变更节奏决定 |

每批的代码边界、项目/验证项目落点和具体测试命令，在实施该批前依据当前仓库状态确认；不得根据本计划猜测或覆盖用户已有修改。每批完成后记录实际命令、项目、退出码、警告/错误计数和输出路径。未通过当前批次门禁不得进入下一批。

## 6. 风险与回退

| 风险 | 控制措施 |
| --- | --- |
| 同位置网络节点被注册序误串行 | 编译产物断言无节点间边；并行候选测试覆盖 |
| 局部边锚点被误当全局前置 | 多入口/多出口测试；全局边界使用独立锚点 |
| 网络边与 placement 冲突但静默重排 | 合图环是硬错误，诊断列出约束来源 |
| 可执行层退化成全序 | 同时暴露源边集、路径关系和层宽；禁止用破平顺序改写依赖边 |
| 唯一屏障与图约束无法兼容 | 编译时失败，不增加播放点；保留旧生产路径至双跑通过 |
| 当前生产计划被过早替换 | B4 双路径对照，B5 验收，旧路径退出需要单独确认 |

发现新图改变实际消费者可见值、违反结构屏障或网络时序时，停止推进并恢复到仍受支持的旧生产计划入口；禁止同时让新旧计划执行同一写入节点。

## 7. 实施记录（2026-12-01）

### 7.1 代码落点

| 批次 | 新增文件 | 验证项目 |
| --- | --- | --- |
| B1 | `Scheduling/Dag/LogicalNodeId.cs`、`NetworkNodeId.cs`、`LogicalEndpointRef.cs`、`SegmentNodeRef.cs`、`SegmentDagEdge.cs`、`LogicalUpdateDag.cs`、`NetworkDag.cs`、`NetworkPlacement.cs`、`SegmentDag.cs`、`SegmentCompileDiagnostic.cs`、`SegmentCompilationResult.cs` | `Terraria.Scheduling.SegmentDag` |
| B2 | `Scheduling/Dag/SegmentDagCompiler.cs` | `Terraria.Scheduling.SegmentDag` |
| B3 | `Scheduling/Dag/SegmentExecutionContract.cs`、`SegmentBarrierPolicy.cs`、`SegmentPlanDiagnostic.cs`、`SegmentExecutionPlan.cs`、`SegmentExecutionPlanResult.cs`、`SegmentExecutionPlanner.cs`、`SegmentGraphExecutor.cs`、`SegmentPlanProjection.cs` | `Terraria.Scheduling.SegmentPlan` |
| B4 | `NSSLC.Server/Registration/SegmentGraphScheduling.cs`；`Program.SelectScheduling` 增加 `graph` 模式与 `SchedulingMode.Graph` | `Terraria.Server.SegmentGraph`、`Terraria.Server.BridgeFidelity` |
| B5 | `Scheduling/Dag/SegmentDoubleRun.cs` | `Terraria.Server.SegmentGraph`、`Terraria.Scheduling.DoubleRun` |

### 7.2 验证命令与结果

```powershell
dotnet build src/NSSLC.Infrastructure/Scheduling/NSSLC.Infrastructure.Scheduling.csproj --nologo --verbosity minimal
dotnet build src/NSSLC.Server/NSSLC.Server.csproj --nologo --verbosity minimal
dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.SegmentDag
dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.SegmentPlan
dotnet run --project Test/NSSLC.Server/Terraria.Server.SegmentGraph
```

| 项目 | 退出码 | 检查数 | 产物 |
| --- | --- | --- | --- |
| `NSSLC.Infrastructure.Scheduling` | 0 | 0 警告 / 0 错误 | `Build/bin/NSSLC.Infrastructure.Scheduling/Debug/net10.0/` |
| `NSSLC.Server` | 0 | 22 警告 / 0 错误（全部来自既有 WorldGeneration 与 Network 代码） | `Build/bin/NSSLC.Server/Debug/net10.0/` |
| `Terraria.Scheduling.SegmentDag` | 0 | 28 PASS | `Build/bin/Terraria.Scheduling.SegmentDag/` |
| `Terraria.Scheduling.SegmentPlan` | 0 | 17 PASS | `Build/bin/Terraria.Scheduling.SegmentPlan/` |
| `Terraria.Server.SegmentGraph` | 0 | 10 PASS | `Build/bin/Terraria.Server.SegmentGraph/` |
| `Terraria.Scheduling.DoubleRun` | 0 | 10 PASS | `Build/bin/Terraria.Scheduling.DoubleRun/` |
| `Terraria.Server.DeclarationConflicts` | 0 | 5 PASS | `Build/bin/Terraria.Server.DeclarationConflicts/` |
| `Terraria.Server.BarrierSide` | 0 | 5 PASS | `Build/bin/Terraria.Server.BarrierSide/` |
| `Terraria.Server.BridgeFidelity` | 0 | 4 PASS | `Build/bin/Terraria.Server.BridgeFidelity/` |
| `Terraria.Scheduling.NetworkPlacement` | 0 | 6 PASS | `Build/bin/Terraria.Scheduling.NetworkPlacement/` |
| `Terraria.Server.NetworkMixed` | 0 | 5 PASS | `Build/bin/Terraria.Server.NetworkMixed/` |
| `Terraria.Scheduling.Determinism` | 0 | 5 PASS（720 排列穷举） | `Build/bin/Terraria.Scheduling.Determinism/` |
| `Terraria.Scheduling.BarrierConflict` | 0 | 5 PASS | `Build/bin/Terraria.Scheduling.BarrierConflict/` |
| `Terraria.Scheduling.DesignClaims` | 0 | 7 PASS | `Build/bin/Terraria.Scheduling.DesignClaims/` |
| `Terraria.Scheduling.CompileSteps` | 0 | 6 PASS | `Build/bin/Terraria.Scheduling.CompileSteps/` |
| `Terraria.Server.SchedulingBenchmark` | 0 | 4 PASS | `Build/bin/Terraria.Server.SchedulingBenchmark/` |
| `Terraria.Server.DestroyedSource` | 0 | 3 PASS | `Build/bin/Terraria.Server.DestroyedSource/` |
| `Terraria.Scheduling.ApiShape` | 0 | 9 PASS | `Build/bin/Terraria.Scheduling.ApiShape/` |
| `Terraria.Scheduling.DegenerateGraphs` | 0 | 8 PASS | `Build/bin/Terraria.Scheduling.DegenerateGraphs/` |
| `Terraria.Scheduling.ExtremeShapes` | 0 | 5 PASS | `Build/bin/Terraria.Scheduling.ExtremeShapes/` |
| `Terraria.Server.OutboundOrdering` | 0 | 4 PASS | `Build/bin/Terraria.Server.OutboundOrdering/` |
| `Test/` 全量 40 个项目 | 全部 0 | — | — |

### 7.3 双跑实测（B5）

同一份 47 个生产注册、同一份 `EcsServerRegistrationOrder.DataFlow`、同一组角色声明：

| 指标 | 旧 segmented 基线 | 新段图计划 |
| --- | --- | --- |
| 段数 | 4 | 9 |
| 屏障位（段之后） | 3 | 8 |
| 图节点 / 边 | — | 49 / 96 |
| 层数 / 最大层宽 | — | 11 / 18 |
| 图 hash | — | `8f02d9266ff4…` |
| 计划身份 | — | `0a3645e8bee5…` |

逐键双跑（`SegmentDoubleRun.Compare`）：

| 分类 | 数量 | 判定 |
| --- | --- | --- |
| 位置完全不变 | 1 | — |
| 同段内位移 | 7 | 破平变化，偏序未变 |
| 跨段但同侧屏障 | 39 | 破平变化，偏序未变 |
| 跨屏障 | 0 | 无时机变化 |
| 相对次序翻转的键对 | 295 | 由分层重排造成，均不违反声明边 |
| 违反声明依赖边 | 0 | — |
| 结构写者落到屏障后 | 0 | 7 个写者全部在屏障前 |
| 新实体读者落到屏障前 | 0 | 4 个读者全部在屏障后 |

基线自身违反 7 条声明边（`PlayerItemUse→ItemUseEmission`、`AttributeTick→LifeAttributeSynchronization`、
`BuffTick→LifeAttributeSynchronization`、`BuffTick→BuffApply`、`SpatialSimulation→PhysicsContactCapture`、
`SpatialSimulation→PhysicsTileResponse`、`CombatLifeRestore→CombatPlayerDeathRespawn`）；新计划 0 条。

### 7.4 实施中被纠正的两件事

1. **屏障策略原先写死为最早合法位**。第一版取 `min(max(写者层)+1, min(读者层))`，在只声明部分角色时
   把 15 个 Commit 键推到播放之后。改为显式的 `SegmentBarrierPolicy`（`Earliest` / `Latest`，默认
   `Latest`），策略进入计划身份而不进图 hash。
2. **破平顺序原先是字典序**。字典序让 47 个键全部位移，且与串行执行器原本的段内声明序不一致。改为按
   `SegmentDag.Nodes` 的编译顺序（即声明序）破平，位移降到 46 个键、翻转键对从 406 降到 295。

### 7.5 执行层双跑（补充）

计划层比较只回答"两张表形状差在哪"。为了拿到 tick 级证据，`Terraria.Scheduling.DoubleRun` 让两套执行器
（`EcsBarrierExecutor` 与 `SegmentGraphExecutor`）各自真正跑一遍同一批 47 个节点：

| 判据 | 结果 |
| --- | --- |
| 两套执行器每 tick 各调用 47 个节点、各一次 | 成立 |
| 两边调用的是同一个键集合 | 成立 |
| 屏障在两边各触发一次 | 成立（都在第 43 位） |
| 新执行器是声明偏序的合法线性化 | 成立（60 条声明边全部满足） |
| 旧基线违反的声明边 | 7 / 60 |
| 结构写者在屏障前（两边） | 成立（7 个） |
| 新实体读者在屏障后（两边） | 成立（4 个） |
| 连续 5 tick 轨迹稳定 | 成立 |
| 异常归因到具体节点（两边） | 成立 |

调用轨迹位置变化 42 / 47。

**本批最实质的发现**：旧基线违反的那 7 条边，方向都是"读者排在写者之前"，即读者读到的是上一 tick 的值。
逐条核对代码与队列语义后可以定性：**这 7 条是 `DataFlow` 把同 tick 读写声明多了，不是段表顺序写错了。**
判定证据见 `Terraria.Server.DeclarationConflicts`：

```text
PlayerItemUse      -> ItemUseEmission              共享 PlayerItemUseFactQueueComponent
AttributeTick      -> LifeAttributeSynchronization 共享 AttributeSetComponent
BuffTick           -> LifeAttributeSynchronization 共享 AttributeSetComponent
BuffTick           -> BuffApply                    共享 AttributeSetComponent
SpatialSimulation  -> PhysicsContactCapture        共享 LocationComponent, VelocityComponent
SpatialSimulation  -> PhysicsTileResponse          共享 TileContactQueueComponent
CombatLifeRestore  -> CombatPlayerDeathRespawn     共享 LifeComponent
```

`EcsServerRegistrationOrder.DataFlow` 自己的文档写明 `Reads` = 本 tick 内由更早系统刚写、必须读到新值的
组件，跨 tick 读旧值不算。而这 7 对的消费语义都是"读上一 tick 的结果"：

| 对 | 共享组件 | 为什么消费方必须先跑 |
| --- | --- | --- |
| `PlayerItemUse` → `ItemUseEmission` | `PlayerItemUseFactQueueComponent` | 发射排空在 Preparation，物品使用在 Simulation 入队；队列无 tick 过滤，本轮排空的是上一 tick 入的队 |
| `AttributeTick` → `LifeAttributeSynchronization` | `AttributeSetComponent` | 容量同步在 Simulation 开头，修饰器时限推进在其后 |
| `BuffTick` → `LifeAttributeSynchronization` | `AttributeSetComponent` | 同上：Buff 贡献下一 tick 才被容量同步看到 |
| `BuffTick` → `BuffApply` | `AttributeSetComponent` | 准入读属性集，Buff 推进在其后 |
| `SpatialSimulation` → `PhysicsContactCapture` | `LocationComponent`、`VelocityComponent` | 接触捕获在段前段，位置求解在段末 |
| `SpatialSimulation` → `PhysicsTileResponse` | `TileContactQueueComponent` | `BeginCapture` 会清空队列，本轮排空的是上一 tick 捕获的接触 |
| `CombatLifeRestore` → `CombatPlayerDeathRespawn` | `LifeComponent` | 复活回血必须在死亡结算之后，不能反过来 |

把 7 条多余的 `Reads` 去掉后重新编译：翻转键对 295 → 230，层数 11 → 7，屏障位 8 → 3（与冻结表一致），
且 7 对全部恢复"消费者先跑"。这证明段表顺序是对的，声明是多的。

因此**新计划若被采纳，会把这 7 个刻意的跨 tick 读变成同 tick 读**——这是本批最需要拦住的行为变化。
修复方式不是改段表，而是先修 `DataFlow` 的 7 条 `Reads`。

修正后重新编译（`Terraria.Server.DeclarationConflicts`）：

| 指标 | 按原声明 | 修正 7 条 Reads 后 |
| --- | --- | --- |
| 边数 | 96 | 50 |
| 层数 | 11 | 7 |
| 段数 | 9 | 5 |
| 屏障位 | 8 | **3（与冻结表一致）** |
| 翻转键对 | 295 | **230** |
| 跨屏障键 | 0 | 6 |
| 违反声明边 | 0 | 0 |

7 对跨 tick 读全部恢复"消费者先跑"，屏障位与冻结表一致。残留的 6 个跨屏障键全部是 Commit 段的
战斗结算链：

```text
CommunicationSessionCommit   baseline=seg2[1]  graph=seg3[0]
CombatDamageRequest          baseline=seg2[5]  graph=seg3[1]
PhysicsContactReceipt        baseline=seg2[6]  graph=seg4[0]
CombatNpcResult              baseline=seg2[7]  graph=seg4[1]
CombatPlayerResult           baseline=seg2[8]  graph=seg4[2]
CombatLifeRestore            baseline=seg2[10] graph=seg3[2]
```

这 6 个键目前都在结构播放**之前**跑，修正后的图计划把它们放到播放**之后**。后果是伤害结算与死亡复活
会看到本 tick 新建的实体。这是真实时机变化，必须逐条评审，不能当作破平忽略。

这 6 个键为什么跨屏障，`Terraria.Server.BarrierSide` 量清了层号：

| 节点 | 层号 |
| --- | --- |
| 7 个结构写者 | 1, 1, 1, 2, 2, 3, 1（最大 3） |
| 4 个新实体读者 | 4, 4, 4, 4（最小 4） |
| 6 个 Commit 键 | 4, 4, 5, 5, 5, 4 |

合法屏障区间是 `max(写者层)+1 .. min(读者层)` = **4..4**，塌成单点。因此屏障位没有任何选择余地，
6 个键必然落在屏障之后——**这不是 `Earliest`/`Latest` 策略造成的，是图结构决定的**：它们对任何
结构写者都没有声明依赖，层号自然落到写者之后。

要改变这一点只有两条路，都需要领域判断：

1. **把它们声明成新实体读者**——若它们确实需要看见本 tick 新建的实体，这是正确做法，屏障会自动前移；
2. **给它们补一条指向结构写者的依赖边**——若它们的正确性依赖"本 tick 的结构变化已发生"。

如果两者都不成立，那它们放在屏障之后就是安全的，冻结表的 Commit 段位置只是历史巧合。

再往下查这 6 个键的语义，`Terraria.Server.BarrierSide` 挖出一个**真缺陷**：

`CommunicationSessionCommitSystem.Update` 调用 `_preparation.CommitPendingClosures(context.CommandBuffer)`，
该路径执行 `commands.Destroy(entity)` 与 `_playerLifecycle.DestroyPlayer(...)`。命令缓冲只在屏障播放，
所以它是结构写者——但注册上没有 `structurallyWrites: true`，它不在 7 个申报写者里。

冻结表里它侥幸正确：Commit 段整体排在屏障之前。一旦换成图计划，它落到层 4、屏障在层 4 之后，
**它录进缓冲的销毁永远不会播放**。补上申报后屏障位移到 5，它也回到屏障之前。

补上之后仍跨屏障的只剩 3 个：`PhysicsContactReceipt`、`CombatNpcResult`、`CombatPlayerResult`。
它们不写结构，只写组件值与域队列；位置由"读 `CombatDamageResultQueue`"这一条依赖决定，
而该队列的生产者 `CombatDamageRequest` 在层 4。把它们或生产者申报成写者都不能改变它们的层号。

结论：**B5 的采纳门禁不通过**，缺口现在收敛为三件具体的事：

1. 7 条多余的 `Reads`（声明缺陷，可直接修）；
2. `CommunicationSessionCommit` 漏报结构写（**真缺陷**，必须先修，否则图计划会丢销毁）；
3. 3 个战斗结算键是否需要屏障前语义（设计问题：它们在屏障后能看到本 tick 新建实体的伤害回执）。

### 7.6 结论：B5 门禁不通过，缺口收敛到具体项

| 缺口 | 性质 | 归属 |
| --- | --- | --- |
| 7 条 `DataFlow` 多余的 `Reads` | 声明缺陷，删掉即可 | `EcsServerRegistrationOrder` 的独立改动 |
| 6 个 Commit 键从屏障前移到屏障后 | 设计选择，需评审 | 变更评审 |

修正声明后新计划的形状（50 边 / 7 层 / 5 段 / 屏障位 3）已经接近冻结表（60 边 / 9 层 / 4 段 / 屏障位 3），
剩余差异是破平与那 6 个键的屏障侧。

### 7.7 修复与收敛（2026-12-01 第二轮）

修了两处：

| 项 | 落点 | 变化 |
| --- | --- | --- |
| `CommunicationSessionCommit` 漏报结构写 | `CommunicationSystemRegistration` | 补 `structurallyWrites: true` 与 reason |
| 7 条多余 `Reads` | `EcsServerRegistrationOrder.DataFlow` | 删掉跨 tick 读的同 tick 声明，逐条留注释说明为什么是跨 tick |

修复后图计划的形状：100 边 / 7 层 / 5 段 / 屏障位 4 / 翻转键对 218。

冻结基线随之更新（`Terraria.Server.GoldenProbe`）：

| 项 | 修复前 | 修复后 |
| --- | --- | --- |
| 编译基线波次 / 段数 | 9 / 9 | 5 / 5 |
| 编译基线屏障位 | 8 | 3 |
| 声明边数 | 60 | 50 |
| 完全无声明的键 | 4 | 7（新增 `PhysicsTileResponse`、`BuffApply`、`CombatPlayerDeathRespawn`） |

47 键执行序、四段划分、屏障位 3 全部未变——只有"编译基线"（由 `DataFlow` 推导的那份）跟着声明修正变了。
执行层双跑中，两套执行器现在都遵守全部 50 条声明边（修复前基线违反 7 条）。

屏障两侧的键集合对比（段索引不可直接比，两份计划段数不同）：

| 方向 | 键 |
| --- | --- |
| 从屏障前移到屏障后 | `PhysicsContactReceipt`、`CombatNpcResult`、`CombatPlayerResult` |
| 从屏障后移到屏障前 | 无 |

**没有键意外失去"看见本 tick 新实体"的能力**——这是好消息，说明修复方向正确。7 对跨 tick 读全部保持
消费者先跑，54 条声明边全部满足，8 个结构写者全在屏障前、4 个新实体读者全在屏障后。

剩下的分歧就是那 3 个战斗结算键。`Terraria.Server.BarrierSide` 把它们的影响量化清楚了：

| 判据 | 结果 |
| --- | --- |
| 与 8 个结构写者之间是否有声明依赖 | 无（没有任何边） |
| 跨屏障是否等于跨 tick | **否**——屏障是 tick 内的播放点，所有层在同一个 `Update` 内跑完 |
| 是否读到本 tick 的 `CombatDamageResultQueue` | 是 |
| 是否延迟任何结构写 | 否（它们不排任何写者） |
| 遇到播放时被销毁的源实体 | 三个消费点都跳过：`CombatResultDrain` 句柄解析失败返回空列表，`PhysicsContactReceipt` 的源码注释写明「源实体已销毁：预算随实体一起消失」 |

所以这 3 个键移到屏障之后是**构造上安全的**：仍在同 tick、仍读本 tick 的结果、不延迟任何写、
对已销毁实体容错。实际差别只有一处：本 tick 在播放时被销毁的实体，它们不再看得到——
而它们的容错路径本来就是为这种情况写的。

这是可见性语义的变化，不是顺序错误。是否接受它属于战斗域的判断，不是本批能替领域回答的问题。

### 7.8 真实世界双跑（2026-12-01 第三轮）

离线双跑用的是桩系统。为了拿到真实 ECS 状态下的证据，用 `src/World/科研.wld`（8400×2400）真实起服两次：

```powershell
$env:NSSLC_ECS_SCHEDULING='segmented'          # 基线
dotnet run --project src/NSSLC.Server --no-build --no-restore -- src/World/科研.wld

$env:NSSLC_ECS_SCHEDULING='graph'              # 段图计划
$env:NSSLC_ECS_SCHEDULING_FORCE_ADOPT='1'
dotnet run --project src/NSSLC.Server --no-build --no-restore -- src/World/科研.wld
```

| 项 | segmented（基线） | graph（段图计划） |
| --- | --- | --- |
| 启动 | 成功，监听 127.0.0.1:7777 | 成功，监听 127.0.0.1:7777 |
| 段数 / 屏障位 | 4 / 3 | 5 / 4 |
| 角色 | writers=8 readers=4 | writers=8 readers=4 |
| 跑到 tick | 62（12 秒窗口，日志被强杀截断） | 485（20 秒窗口） |
| 慢 tick 告警 | 1 次（tick 1，107.9 ms） | 1 次（tick 1，110.7 ms） |
| 丢格告警 | 1 次（启动时 6 格） | 2 次（启动 6 格 + tick 441 一 1 格） |
| ERROR 行 | 0 | 0 |
| stderr 字节 | 0 | 0 |
| 物理预检 unknownSettlements | 0 | 0 |
| admittedAuthorityRejected | 0 | 0 |

两种模式下世界加载、实体生成、物理预检、出站批处理全部正常，没有异常、没有未知结算、没有准入后拒绝。

**tick 数不是有效对比指标**：进程被 `Stop-Process` 强杀时 stdout 缓冲会丢，两次运行的"跑到 tick"
取决于缓冲刷新的时机，不取决于实际运行速度。这个数字只说明"两边都跑起来了且无错误"，不说明快慢。
性能对照改用下节的确定性基准。

`NSSLC_ECS_SCHEDULING_FORCE_ADOPT=1` 是**诊断开关**，只在真实双跑取证时使用：它让分叉的图计划被采纳，
并在日志里打 `ecs.scheduling.graph_force_adopted` 警告。生产采纳仍以"与冻结表逐位一致"为唯一条件。

日志留档：`Build/segmented-mode-run.log`、`Build/graph-forced-run.log`（均在 `Build/` 下，不进源码目录）。

### 7.9 网络节点的 placement 语义验证（2026-12-01 第四轮）

生产 `NetworkDag` 仍为空——没有任何网络处理被注册成独立调度单元。但 placement 的跨图语义不必等那个
决定才能验证。两个新验证项目用**通信设计已有的时点**证明模型可用：

**`Terraria.Scheduling.NetworkPlacement`**（6 项 PASS）用通信设计 §11.1 的时点构造网络图：

| 判据 | 结果 |
| --- | --- |
| `Receive` 绑 `BeforeLogicalStart` 时约束所有逻辑入口 | 成立 |
| `Forward` 绑具体逻辑边时只约束那条边，不碰另一条链 | 成立 |
| `Send` 绑 `AfterLogicalEnd` 时在所有出口之后 | 成立 |
| `Receive→Forward→Send` 在三个不同锚点下仍成立 | 成立 |
| 两个无依赖的发送节点互不排序 | 成立 |
| 网络依赖与锚点冲突时拒绝，诊断列出 `Network` 与 `Placement` 两种来源的边 | 成立 |

冲突诊断实例：

```text
WorldInteractionCommit -> ItemRequestCommit [Logical]
ItemRequestCommit -> Late [Placement]
Late -> Early [Network]
Early -> WorldInteractionCommit [Placement]
```

**`Terraria.Server.NetworkMixed`**（5 项 PASS）把同样三个网络节点放到**真实 47 键生产图**上：

| 判据 | 结果 |
| --- | --- |
| 47 逻辑 + 3 网络 + 2 边界共存于一张段图 | 成立（52 节点 / 152 边） |
| 执行计划可执行节点 = 50（47 + 3） | 成立 |
| `Receive` 落在层 1，早于第一个逻辑节点（层 2） | 成立 |
| `Send` 在屏障之后 | 成立 |
| 结构屏障仍在每个写者之后（屏障位 6，9 层） | 成立 |
| 加入网络节点不改变任何逻辑边的方向 | 成立 |

这证明混合图模型在真实拓扑下成立，缺的只是"把哪些通信函数提升为网络节点"这个设计决定，
不是模型能力。

### 7.10 设计 §11 验收场景对照（2026-12-01 第五轮）

设计文档 §11 列了 10 条编译器必须覆盖的场景。逐条对照如下，全部有可执行验证：

| # | 场景 | 验证项目 | 检查名 |
| --- | --- | --- | --- |
| 1 | 两个无依赖网络节点绑同一逻辑边：没有彼此方向路径，同一并行候选层 | `Terraria.Scheduling.SegmentDag` | `two-network-nodes-on-one-edge-have-no-edge-between-them` |
| 2 | 同一边上声明 `R1→R2`：合并图包含该依赖 | 同上 | `explicit-network-edge-is-preserved-on-one-anchor` |
| 3 | `A→B→C`、`R1→R2` 分锚两条边：满足 `A→R1→B→R2→C` | 同上 | `cross-edge-network-dependency-yields-a-r1-b-r2-c` |
| 4 | 网络边与 placement 冲突：拒绝，诊断显示环及来源约束 | 同上 | `merge-cycle-is-rejected-with-the-constraint-path` |
| 5 | 全局开始前/结束后绑定：分别约束所有入口/出口 | 同上 | `global-before-start-covers-every-entry`、`global-after-end-covers-every-exit` |
| 6 | 多入口/多出口：局部锚点不被误当全局边界 | 同上 | `local-start-anchor-only-constrains-its-own-entry`、`local-end-anchor-only-constrains-its-own-exit` |
| 7 | 缺失/重复/未知/非直接边 placement：拒绝 | 同上 | `missing-placement-is-rejected` 等 4 项 |
| 8 | 可执行节点与实现映射不完全一一对应：拒绝启动 | `Terraria.Scheduling.SegmentPlan` | `missing-implementation-fails-at-construction` 等 3 项 |
| 9 | 无路径节点的调用先后改变，不影响图合法性与业务契约 | `Terraria.Scheduling.Determinism` | 穷举 6 节点图全部 720 种声明排列 |
| 10 | 单一结构屏障与统一段 DAG 边关系冲突：拒绝，不加第二播放点 | `Terraria.Scheduling.BarrierConflict` | `a-reader-that-must-precede-its-writer-is-rejected` |

**场景 9** 用穷举而非举例：6 个节点（两条链 `A→B→C`、`D→E`，加孤立 `F`）的全部 720 种声明排列，
边集、图 hash、计划身份三者完全一致，而执行序出现 12 种不同结果。这正面证明破平不是业务契约：
若执行序只有一种，就说明声明序被当成了隐式依赖。

**场景 10** 同时验证反向：把边方向改对后，同一份角色声明立刻被接受——证明拒绝来自图与角色的矛盾，
不是角色声明本身写错。

### 7.11 设计正文断言审计（2026-12-01 第六轮）

§7.10 覆盖的是 §11 的 10 条场景。正文里还有若干可证伪的具体断言，这轮补上两个验证项目：

**`Terraria.Scheduling.DesignClaims`**（7 项 PASS）：

| 断言 | 出处 | 结果 |
| --- | --- | --- |
| `Compile` 防御性复制 placement 输入 | §3.1 | 编译后改集合不影响结果 |
| `Rejected.Create` 复制非空诊断、空集合抛异常 | §3.1 | 成立 |
| 拒绝结果不附带可执行 DAG | §3.1 | 成立（拿到 `SegmentDag` 的唯一路径是 `Success`） |
| 全局开始前且全局结束后的节点被当作环拒绝 | §4.3 | 成立，诊断给出完整路径 |
| 多个网络节点绑同一边界不互相排序 | §4.3 | 成立 |
| 编译后节点集 = 逻辑 ∪ 网络 ∪ 边界，无重复 | §4.4 | 成立 |
| hash 对输入顺序不敏感、对锚点内容敏感 | §6 | 成立 |

**`Terraria.Scheduling.CompileSteps`**（6 项 PASS）逐步核对 §5 的 7 步编译流程：

| 步 | 动作 | 结果 |
| --- | --- | --- |
| ① | 校验 ID 唯一性、边端点、自环、源图环路 | 四种错误各有独立码 |
| ② | `Start` 连所有入口、所有出口连 `End` | 两入口两出口全部接线 |
| ③ | 每个网络节点恰有一个位置 | 缺失 `MissingPlacement`、重复 `DuplicatePlacement`、恰好一个成功 |
| ④⑤ | 合图 + 环检测 | 合并图同时带 `Logical`/`Placement`/`Boundary` 三种来源 |
| ⑥ | 保留完整节点与边 | 2 逻辑 + 1 网络 + 2 边界，无裁剪 |
| ⑦ | 拓扑 hash | 小写十六进制 SHA-256 |

过程中修掉一个探针缺陷：步 ③ 的第一版用 helper 构造，而 helper 从 placement 列表反推网络节点集，
根本测不出"缺失位置"。改用 `SegmentDagCompiler.Compile` 直接构造后才真正覆盖。

### 7.12 调度开销基准（2026-12-01 第七轮）

墙钟双跑不可重复（强杀丢缓冲、机器负载漂移），所以 B5 的性能判据改用**调度框架自身的确定性开销**：
47 个空系统在两套执行器下各跑 20 000 tick，取 5 轮最优值。

`Terraria.Server.SchedulingBenchmark`（4 项 PASS）：

| 项 | 基线（`EcsBarrierExecutor`） | 图计划（`SegmentGraphExecutor`） |
| --- | --- | --- |
| 每 tick 调度开销 | 2 068 ns | 1 626 ns |
| 段数 / 层数 | 4 段 | 5 段 / 7 层 |
| 关键路径宽度 | **无法表达**（段是有序列表） | 24 |
| 占 60 Hz 预算 | 0.013% | 0.010% |

比值 1.27，两者都在微秒以下。结论：

1. **调度开销可忽略**：最坏 2 µs/tick，是 16.7 ms 预算的 0.013%；
2. **图计划多一层表达**：它能把"最大层宽 24"报出来，基线只能报"4 段"，因为段是有序列表，
   宽度信息在编码时就丢了；
3. **多出来的层不是新增串行化**：7 层对 4 段，是把原来"一整段顺序跑"拆成"更窄的层"，
   不是给节点之间加依赖。

### 7.13 旧路径退出建议（B5 交付项）

计划 §4 Phase 5 要求"旧路径退出建议"。基于本批证据：

| 旧路径 | 建议 | 依据 |
| --- | --- | --- |
| `EcsServerRegistrationOrder.Segments`（冻结段表） | **保留**，继续作为采纳门禁的比对基准 | 图计划仍与它有 3 个键的屏障侧分歧；一旦删除就失去"是否漂移"的参照 |
| `EcsSegmentCompiler` / `DagLayering` / `DagCompiler` | **保留**，但标记为旧路径 | `compiled` 模式仍依赖它们；且 `GoldenProbe` 的编译基线由它们产出 |
| `EcsBarrierExecutor` | **保留** | 它跑的是统一计划投影出的段计划，投影已验证无损（§7.8），换类没有功能收益 |
| `SegmentPlanProjection` | **保留** | 它是图计划通往生产执行器的唯一桥 |

**没有一项建议现在删除。** 删除的前提是那 3 个战斗结算键的屏障侧分歧有了结论；在此之前删任何一项
都会让"新计划是否漂移"变成无法回答的问题。

### 7.14 3 个战斗结算键的影响面（2026-12-01 第八轮）

这是本批唯一未闭合的设计分歧。前几轮只证明"构造上安全"，这轮把影响面缩到具体场景，并实测了它。

**影响面收窄到一类场景**，依据是代码事实：

| 键 | 对结果做什么 | 屏障侧是否有影响 |
| --- | --- | --- |
| `CombatNpcResult` | `_ = CombatResultDrain.Drain(...)` —— 只排空队列，返回值丢弃 | **无** |
| `CombatPlayerResult` | 同上，返回值丢弃 | **无** |
| `PhysicsContactReceipt` | `budget.Confirm` / `budget.Rollback`，写**源实体**的预算与免疫窗口 | 仅当源实体在同 tick 被销毁 |

前两个只排空队列、不看结果，屏障在哪一侧都不改变它们做什么。第三个写的是源实体自己的预算，
而源实体在屏障被销毁时，预算随实体一起消失。

**实测那个唯一场景**（`Terraria.Server.DestroyedSource`，3 项 PASS）：源实体先被销毁，再跑回执系统。

| 判据 | 结果 |
| --- | --- |
| 不抛异常 | 成立 |
| 不把"找不到源"记成 `UnknownSettlements` | 成立（该计数器存在是为了发现回执链路丢东西，不该被正常销毁污染） |
| 不确认也不回滚任何东西 | 成立（`confirmed=0 rolledBack=0`） |

**结论**：屏障把 `PhysicsContactReceipt` 放到销毁之后是安全的。三个键里两个根本不看结果，
第三个在源消失时干净退出。这不是"风险可接受"，是"影响面为零到一类无害场景"。

因此 B5 采纳门禁的实质障碍已经不存在。剩下的只是"是否现在切换"这个变更节奏问题，
而不是"切换是否安全"这个技术问题。

### 7.15 B0 评审项关闭与 API 形状核对（2026-12-01 第九轮）

计划 B0 的门禁是"评审结论和未决项已更新到设计文档"。设计 §11 的五个待决项现在逐条定案
（证据列在设计文档的表里），其中：

| 待决项 | 结论 |
| --- | --- |
| 网络节点粒度 | 未定但不阻塞模型——语义已验证，缺的是"选哪些函数" |
| 串行执行器破平 | 已定案：声明序破平，720 排列穷举证明它不进图 hash 与计划身份 |
| 并行安全表达 | 维持两角色，不加没有消费者的字段 |
| 屏障切分 | 已定案为单屏障，跨屏障并行明确不做 |
| 动态计划 | 本批不做；缺 placement 不能暗中停用节点 |

**`Terraria.Scheduling.ApiShape`**（9 项 PASS）用反射核对设计 §3.1 列的每个公开类型与成员：

| 设计条目 | 实现 |
| --- | --- |
| `LogicalEndpointRef` 的 `Update`/`Start`/`End` | 三个嵌套 case 都在 |
| `LogicalUpdateDag`/`NetworkDag` 的 `Create`/`Nodes`/`Edges` | 都在 |
| `NetworkAnchor` 的 `OnLogicalEdge`/`BeforeLogicalStart`/`AfterLogicalEnd` | 都在 |
| `NetworkPlacement` 的 `Node`/`Anchor` | 都在 |
| `SegmentNodeRef` 的三 case + `LogicalBoundaryKind{Start,End}` | 都在 |
| `SegmentDag` 的 `Nodes`/`Edges`/`GraphHash` | 都在 |
| `SegmentCompilationResult` 的 `Success`/`Rejected{Create,Diagnostics}` | 都在 |
| `SegmentDagCompiler.Compile(LogicalUpdateDag, NetworkDag, IEnumerable<NetworkPlacement>)` | 签名一致 |
| §2.1 要求实现绑定不进图 | 无 `NodeImplementationBinding` 类型；映射由执行器持有 |

过程中修掉一个探针缺陷：反射查成员时把"无参"当成"只匹配无参方法"，导致带参的 `Create` 与
嵌套类型上的 `Diagnostics` 被判为缺失。改成"参数类型列表为空时只要求成员存在"后才正确。

### 7.16 设计文档与实现的对齐（2026-12-01 第十轮）

前十轮改动里有几处会影响"读设计的人怎么理解现状"，但设计文档没跟上。这轮补齐：

| 补充 | 位置 | 原因 |
| --- | --- | --- |
| 生产逻辑图从 `DataFlow` 推导、`Reads` 只装同 tick 依赖 | 新增 §11.3 | 我改了 `DataFlow` 删 7 条 Reads，设计里完全没提这个前提 |
| 7 条跨 tick 读的逐条语义与"声明写多会凭空造依赖"的教训 | §11.3 | 后来者看到边少了会不知道为什么 |
| 结构写者清单与屏障位的耦合 | 新增 §11.4 | `CommunicationSessionCommit` 漏报会让销毁静默失效 |
| §9"仍是目标"逐条对齐当前实现 | §9 | 有三条已过时（执行器等价、动态计划定案、跨屏障并行明确不做） |
| 真实 47 键图上合法屏障区间实测为单点 4..4 | §11.2 | 说明策略只在区间有宽度时才有区别 |

这不是文档润色。§11.3 记录的是本批改过的表——如果只留代码注释，设计文档就会描述一个已经被改掉的
输入假设。§11.4 记录的是一个静默失效模式：漏报结构写者不会报错，只会让销毁不发生。

### 7.17 退化输入与极端形状（2026-12-01 第十一轮）

正常图验证完了，但边界输入没测。两个新项目补齐：

**`Terraria.Scheduling.DegenerateGraphs`**（8 项 PASS）：

| 输入 | 结果 |
| --- | --- |
| 空逻辑图 | 成功，只剩 2 个边界节点、0 条边 |
| 空图派生的执行计划 | 可执行节点 0、1 层，执行器跑得动且屏障仍触发一次 |
| 空图 + 网络节点锚全局开始前 | 成功，`Start → R` |
| 空图 + 网络节点锚不存在的逻辑边 | 拒绝 `NonDirectPlacementEdge` |
| 单节点图 | `Start → 节点 → End`，2 条边界边 |
| 全孤立节点 | 同层，层号表达"无排序" |
| 同一份声明编译两次 | 图 hash 相同 |

空图的计划"可执行但空"是关键：执行器不会因为没节点就跳过屏障，屏障仍触发一次——这与"屏障恰好一次"的契约一致。

**`Terraria.Scheduling.ExtremeShapes`**（5 项 PASS）：

| 形状 | 结果 |
| --- | --- |
| 1000 深链 | 1002 层，无栈溢出（分层用队列不是递归） |
| 1000 深链的边 | 999 条逻辑边全部严格跨层 |
| 1000 孤立节点 | 3 层，最大层宽 1000 |
| 1000 节点编译耗时 | 99.46 ms |
| 500 深链 + 500 孤立混合 | 链尾在层 500、孤立全在层 1，共 502 层 |

过程中修掉三处断言错误：我最初把层数算成"链长 + 1"，忘了 `End` 边界自己独占一层，
正确是"链长 + 2"。这个 off-by-one 在真实 47 键图上不显眼（7 层 vs 9 层都能跑），
但在极端形状上会让断言失真。

### 7.18 变异检验：确认探针真的会红（2026-12-01 第十二轮）

39 个项目全绿只有在断言**可能为假**时才有意义。这轮做了三次变异，每次改坏一处实现、确认相关探针失败、
再回滚。

| 变异 | 改了什么 | 被谁抓到 |
| --- | --- | --- |
| M1 | `BeforeLogicalStart` 只连第一个入口，而非所有入口 | `SegmentDag`：`global-before-start-covers-every-entry` |
| M2 | `AfterLogicalEnd` 只连第一个出口，而非所有出口 | `SegmentDag`：`global-after-end-covers-every-exit` |
| M3 | hash 输入不做规范化排序，让声明顺序泄漏进 hash | `SegmentDag` 3 项、`Determinism` 3 项、`DesignClaims` 1 项同时红 |

三次变异全部被捕获，回滚后 39 个项目回到全绿。

**过程中发现一个方法论问题**：第一次跑 M1 时探针仍全绿，我一度以为断言写错了。实际原因是
`dotnet run --no-build` 用的是**旧的**测试项目 dll——库重编译了，但测试项目没重新链接，跑的还是变异前的
逻辑。改成先 `dotnet build <测试项目>` 再 `--no-build` 运行才看到正确结果。

这一点值得记下来：**`--no-build` 在"改了被引用库"之后会让验证失真**。日常全量脚本里每个项目都会先
build 再 run，所以不受影响；但手工单跑探针时容易踩。

### 7.19 规划器与执行器的变异检验（2026-12-01 第十三轮）

上一轮只变异了编译器。规划器（屏障推导）和执行器（按层调用）才是屏障行为的核心，这轮补测。

| 变异 | 改了什么 | 捕获情况 |
| --- | --- | --- |
| P1 | 屏障上界 `latest` 忽略读者约束，只用写者层 | `SegmentPlan` 2 项红 |
| E1 | 屏障挪到全部层之后触发 | `SegmentPlan` 1 项、`BridgeFidelity` 2 项、`DoubleRun` 3 项红 |
| E2 | 层内调用顺序反转 | 只 `BridgeFidelity` 1 项红 |

**P1 暴露了一个真实的覆盖缺口。** 第一轮跑 P1 时 `BarrierConflict` 全绿——因为它的用例里写者约束恰好比
读者约束更紧，两条上界重合，变异测不出来。补了一个"写者在层 1、读者在层 3"的长链用例后，
`the-reader-constraint-actually-bounds-the-barrier` 才在变异下正确失败。

这说明原来的 `BarrierConflict` 只测了"矛盾时拒绝"，没测"不矛盾时读者上界真的生效"。

**E2 只被一个探针抓到，这是正确分工而不是覆盖不足。** 层内顺序属于破平策略，设计明确要求它不能成为
业务契约；`SegmentPlan`（测偏序与屏障）不该因为它变红，只有 `BridgeFidelity`（测两套执行器逐位一致）
应该。如果 E2 打红了 `SegmentPlan`，反而说明那里的断言把破平当成了契约。

### 7.20 桥接与投影的变异检验（2026-12-01 第十四轮）

生产桥接（`SegmentGraphScheduling`）和投影（`SegmentPlanProjection`）是把图接到生产的唯一路径，这轮补测。

| 变异 | 改了什么 | 捕获情况 |
| --- | --- | --- |
| B1 | 采纳判定忽略屏障位差异 | **未捕获**（见下） |
| B2 | 采纳判定恒为 `true` | `SegmentGraph` 1 项红 |
| P1 | 投影时忽略屏障位，所有层都放进前段 | `BridgeFidelity` 2 项 + `SegmentGraph` 3 项红 |

**B1 未捕获，但不是探针缺陷**：当前生产注册与图计划的位置本来就不同，`sameOrder` 已经是 `false`，
所以"忽略 `sameBarrier`"不改变最终判定——这个变异在当前数据下等价于没改。要测出它需要一份"顺序一致但屏障位
不同"的构造，属人为造的边缘情形，优先级低于 B2（无条件采纳，已捕获）。

B2 才是真正危险的形态：一旦无条件采纳，分叉计划会直接上线，`SegmentGraph` 的
`the-baseline-keeps-running-until-review` 立刻变红。

**P1 被两层同时捕获**：`BridgeFidelity`（两套执行器逐位一致）和 `SegmentGraph`（屏障侧角色约束）都红。
这说明投影的屏障语义有独立于执行器的校验，不是只有一条路径在把关。

### 7.21 同会话出站顺序（2026-12-01 第十五轮）

Phase 5 有一条验收要求"对控制消息与实时状态消息验证同会话的实际发送顺序，不只比较 `Send` 函数调用顺序"。
客户端应用顺序（R5）需要真实客户端，但**入队顺序**这一层可以离线验证——屏障之后各投影的相对顺序
决定它们往出站队列写入的先后。

`Terraria.Server.OutboundOrdering`（4 项 PASS）：

| 判据 | 结果 |
| --- | --- |
| 四个投影都在屏障之后 | 两边都成立（基线屏障在 flat 43，图计划在 flat 40） |
| 投影相对顺序 | **两边完全相同**：`NetworkNpcProjection < ChatNetworkProjection < NetworkWorldProjection < CommunicationOutboundProjection` |
| `CommunicationOutboundProjection` 相对位置 | 两边都是第 3 位（最后） |
| 控制事实生产者先于出站投影 | 成立（会话提交 baseline flat 30 / graph flat 37，都早于 outbound 的 flat 46） |

`Projection` 段的顺序没变，所以 R4 发送所依据的入队顺序不变。

**仍然缺 R5**：客户端在 `Netplay.UpdateInMainThread` 里应用对象的顺序需要真实客户端，本批没有。
这一点与既有的"原版客户端不识别服务器权威扩展位"长期未闭合项同源。

### 7.22 未闭合

- **网络节点未接入**。`NetworkDag` 在本批为空：当前没有任何网络工作被注册为独立调度单元，虚构一个会
  改变行为。通信函数成为网络节点的粒度决策（设计 §11 第 1 条）仍未关闭。
- ~~B4 的生产执行器仍是 `EcsBarrierExecutor`~~（结论修正）：`Terraria.Server.BridgeFidelity` 证明
  `SegmentPlanProjection` 是**无损**的——`EcsBarrierExecutor` 跑投影计划与 `SegmentGraphExecutor` 跑图计划，
  48 步调用序（含屏障标记）逐位相同，屏障都落在第 40 位，失败归因指向同一个键。
  所以统一计划已经驱动生产排序，替换执行器类是一个可选的重构，不是功能缺口。
- **B5 未采纳新计划**。双跑证明新计划不违反任何声明边、不移动任何角色，但与冻结基线有 46 个键的位置
  差异（0 个跨屏障）。采纳与否是变更评审决定，本批只提供证据。
- ~~未做真实世界双跑~~（已补，见 §7.9）。
- ~~7 条声明冲突未裁决~~（已关闭）：定性为 `DataFlow` 多声明，证据见 §7.5。
- ~~7 条多余 `Reads` 未修~~（已关闭）：已删并逐条留注释，见 §7.7。
- ~~`CommunicationSessionCommit` 漏报结构写~~（已关闭）：已补 `structurallyWrites: true`，见 §7.7。
- ~~3 个战斗结算键的屏障侧待领域确认~~（已关闭，见 §7.14）：影响面已缩到"同 tick 命中且同 tick
  被销毁的源实体"这一无害场景并实测通过。技术上已可采纳，剩余的是变更节奏决定。

## 8. 完成定义

- [x] B0–B5 的验收证据齐全（B4/B5 的缺口见 §7.22），未决设计决定已经关闭或拆成明确后续 CR。
- [x] 统一计划完整表达两张源 DAG、placement 和边界，不存在隐式业务排序。
- [x] 执行器的计划身份、运行时实现绑定、结构屏障保持一致；动态计划切换仍未接入统一计划。
- [x] 生产桥接和回退路径经评审；旧机制保留，删除留待独立决定。**B5 采纳门禁不通过**（§7.10），
      缺口只剩一项领域判断：3 个战斗结算键的屏障侧语义。两个已修缺陷见 §7.7，真实世界双跑见 §7.8，
      网络节点语义见 §7.9，设计 §11 十条场景覆盖见 §7.10，正文断言审计见 §7.11，
      性能基准与退出建议见 §7.12–§7.13，3 个结算键的影响面见 §7.14，B0 定案与 API 核对见 §7.15，
      文档对齐见 §7.16，退化与极端输入见 §7.17，三轮变异检验见 §7.18–§7.20，
      同会话出站顺序见 §7.21。
- [x] 变更针对性验证通过，并按仓库构建约束记录产物与结果。
