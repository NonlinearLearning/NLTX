# CR-2026-12-01 双 DAG 段图编译（B1–B5）

**文档 ID**：CR-2026-12-01-two-dag-segment-compilation
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-12-01
**上游**：[设计](../architecture/2026-12-01-two-dag-segment-compilation-design.md)、
[执行计划](../plans/2026-12-01-two-dag-segment-compilation-execution-plan.md)

## 1. 一句话

逻辑更新 DAG、网络 DAG 与逐节点位置绑定现在真的会被编译成一张保留偏序的 `SegmentDag`，
再由执行契约派生出层、唯一屏障位和计划身份；生产 47 个注册已经能走这条路径，双跑证明它不违反
任何声明依赖边、不移动任何角色，但因为 46 个键的位置与冻结基线不同，本批**没有采纳**它。

## 2. 改了什么

| 批次 | 落点 | 变化 |
| --- | --- | --- |
| B1 | `Scheduling/Dag/` 11 个新文件 | 两类节点身份、带类型端点、两张源 DAG、placement、`SegmentDag`、封闭编译结果 |
| B2 | `SegmentDagCompiler.cs` | 校验两张源图、维护 Start/End、校验 placement、合图、环诊断（含来源路径）、拓扑 hash |
| B3 | `SegmentExecutionContract` / `SegmentBarrierPolicy` / `SegmentExecutionPlanner` / `SegmentExecutionPlan` / `SegmentGraphExecutor` / `SegmentPlanProjection` | 层派生、唯一屏障、计划身份、按层执行器、投影到 `EcsSegmentPlan` |
| B4 | `NSSLC.Server/Registration/SegmentGraphScheduling.cs`、`Program.SelectScheduling` | `graph` 模式：编译真实 47 个注册、派生计划、与冻结基线逐位对照，只有完全一致才采纳 |
| B5 | `SegmentDoubleRun.cs` | 逐键位移、屏障跨越、相对次序翻转键对的双跑报告 |
| B5 | `Test/NSSLC.Server/Terraria.Server.DeclarationConflicts` | 7 条声明冲突的定性与修正后的收敛度测量 |

## 3. 判据与证据

| 判据 | 结果 | 证据 |
| --- | --- | --- |
| 两张源图可编译成一张保留偏序的图 | 成立 | `Terraria.Scheduling.SegmentDag` 28 PASS |
| 同一条逻辑边上两个无依赖网络节点之间没有编译边 | 成立 | `two-network-nodes-on-one-edge-have-no-edge-between-them`、`placement-list-order-creates-no-edge-and-no-new-hash` |
| 显式网络边原样保留，跨边依赖产生 `A→R1→B→R2→C` | 成立 | `cross-edge-network-dependency-yields-a-r1-b-r2-c` |
| 全局前置/后置覆盖多入口/多出口，局部锚点不升级为全局 | 成立 | `local-start-anchor-only-constrains-its-own-entry`、`local-end-anchor-only-constrains-its-own-exit` |
| 缺失/重复/未知/非直接边 placement 与合图环均拒绝 | 成立 | `missing-placement-is-rejected` 等 5 项 |
| 环诊断列出依赖边、placement 边和冲突路径 | 成立 | `merge-cycle-is-rejected-with-the-constraint-path`：`R2→R1 [Network], R1→B [Placement], B→R2 [Placement]` |
| hash 随源边/锚点/语义版本变化，随输入重排不变 | 成立 | `hash-ignores-input-ordering`、`hash-changes-with-the-anchor` |
| 层内节点互不可达；每条边严格跨层 | 成立 | `every-edge-goes-strictly-forward-in-layers`、`one-layer-contains-only-mutually-unreachable-nodes` |
| 破平顺序不改写图边集与图 hash | 成立 | `tie-break-order-does-not-rewrite-the-graph` |
| 图 hash 与计划身份分工 | 成立 | `contract-changes-the-plan-identity-not-the-graph-hash` |
| 角色矛盾即拒绝，不新增播放点 | 成立 | `role-contradiction-is-rejected-instead-of-picking-a-side` |
| 实现映射必须一一对应，边界无实现 | 成立 | `missing-implementation-fails-at-construction` 等 3 项 |
| 执行器按层调用、屏障恰好一次、失败可归因 | 成立 | `barrier-runs-exactly-once-at-the-derived-position`、`failure-is-attributed-to-the-node-that-threw` |
| 生产 47 个注册可编译且计划覆盖每个键一次 | 成立 | `Terraria.Server.SegmentGraph` 10 PASS |
| 新计划遵守全部 60 条声明边 | 成立 | `the-graph-plan-obeys-every-declared-dependency-edge` |
| 无回归 | 成立 | `Test/` 24 个项目全 exit 0 |

## 4. 双跑结论（B5）

| 分类 | 数量 |
| --- | --- |
| 位置完全不变 | 1 |
| 同段内位移 | 7 |
| 跨段但同侧屏障 | 39 |
| 跨屏障（时机变化） | 0 |
| 相对次序翻转的键对 | 295 |
| 违反声明依赖边 | 0（基线自身 7 条） |
| 结构写者落到屏障后 | 0（7 个写者全部在屏障前） |
| 新实体读者落到屏障前 | 0（4 个读者全部在屏障后） |

新计划 11 层、最大层宽 18、96 条边、9 段、屏障在第 8 段之后；基线 4 段、屏障在第 3 段之后。

## 4.1 执行层双跑（补充）

计划层比较只回答"两张表形状差在哪"。`Terraria.Scheduling.DoubleRun` 让两套执行器各自真正跑一遍同一批
47 个节点，拿到 tick 级证据：

| 判据 | 结果 |
| --- | --- |
| 每 tick 各调用 47 个节点、各一次 | 成立 |
| 两边是同一个键集合 | 成立 |
| 屏障各触发一次（都在第 43 位） | 成立 |
| 新执行器满足 60 条声明边 | 成立 |
| 旧基线违反声明边 | 7 / 60 |
| 结构写者在屏障前 / 新实体读者在屏障后 | 两边都成立 |
| 连续 5 tick 轨迹稳定 | 成立 |
| 异常归因到具体节点 | 两边都成立 |

调用轨迹位置变化 42 / 47。

## 4.2 本批唯一的实质行为变化

旧基线违反的 7 条边，方向都是"读者排在写者之前"——读者读到的是上一 tick 的值。而
`EcsServerRegistrationOrder.DataFlow` 的文档写明 `Reads` 是本 tick 内必须读到新值的组件。两者不能同时成立。

新计划让这 7 对全部读到本 tick 的值。所以这不是"顺序洗牌"，是这 7 对节点的同 tick 可见性真的变了：

```text
PlayerItemUse      -> ItemUseEmission              共享 PlayerItemUseFactQueueComponent
AttributeTick      -> LifeAttributeSynchronization 共享 AttributeSetComponent
BuffTick           -> LifeAttributeSynchronization 共享 AttributeSetComponent
BuffTick           -> BuffApply                    共享 AttributeSetComponent
SpatialSimulation  -> PhysicsContactCapture        共享 LocationComponent, VelocityComponent
SpatialSimulation  -> PhysicsTileResponse          共享 TileContactQueueComponent
CombatLifeRestore  -> CombatPlayerDeathRespawn     共享 LifeComponent
```

逐条核对代码后可以定性：**这 7 条是 `DataFlow` 把同 tick 读写声明多了，不是段表顺序写错。**
判定证据见 `Terraria.Server.DeclarationConflicts`，每条都有具体的消费语义：

| 对 | 共享组件 | 为什么消费方必须先跑 |
| --- | --- | --- |
| `PlayerItemUse` → `ItemUseEmission` | `PlayerItemUseFactQueueComponent` | 排空在 Preparation，入队在 Simulation；队列无 tick 过滤，排空的是上一 tick 的队 |
| `AttributeTick` → `LifeAttributeSynchronization` | `AttributeSetComponent` | 容量同步在段首，修饰器时限推进在其后 |
| `BuffTick` → `LifeAttributeSynchronization` | `AttributeSetComponent` | Buff 贡献下一 tick 才被容量同步看到 |
| `BuffTick` → `BuffApply` | `AttributeSetComponent` | 准入读属性集，Buff 推进在其后 |
| `SpatialSimulation` → `PhysicsContactCapture` | `LocationComponent`、`VelocityComponent` | 接触捕获在段前段，位置求解在段末 |
| `SpatialSimulation` → `PhysicsTileResponse` | `TileContactQueueComponent` | `BeginCapture` 清空队列，排空的是上一 tick 的接触 |
| `CombatLifeRestore` → `CombatPlayerDeathRespawn` | `LifeComponent` | 复活回血必须在死亡结算之后 |

把 7 条多余的 `Reads` 去掉后重新编译：翻转键对 295 → 230、层数 11 → 7、屏障位 8 → 3（与冻结表一致），
7 对全部恢复"消费者先跑"。这证明段表顺序正确、声明多余。

所以采纳新计划的正确前置动作不是改段表，而是先修 `DataFlow` 里这 7 条 `Reads`。

修正后重新编译的收敛结果：

| 指标 | 按原声明 | 修正 7 条 Reads 后 |
| --- | --- | --- |
| 边数 | 96 | 50 |
| 层数 | 11 | 7 |
| 段数 | 9 | 5 |
| 屏障位 | 8 | 3（与冻结表一致） |
| 翻转键对 | 295 | 230 |
| 跨屏障键 | 0 | 6 |
| 违反声明边 | 0 | 0 |

残留的 6 个跨屏障键全部是 Commit 段的战斗结算链：`CommunicationSessionCommit`、`CombatDamageRequest`、
`PhysicsContactReceipt`、`CombatNpcResult`、`CombatPlayerResult`、`CombatLifeRestore`。它们在冻结表里
排在结构播放之前，修正后的图计划把它们放到播放之后，于是伤害结算与死亡复活会看到本 tick 新建的实体。

再查这 6 个键的语义，挖出一个真缺陷。

### 4.3 一个真缺陷：`CommunicationSessionCommit` 漏报结构写

`CommunicationSessionCommitSystem.Update` 调用
`_preparation.CommitPendingClosures(context.CommandBuffer)`，该路径执行
`commands.Destroy(entity)` 与 `_playerLifecycle.DestroyPlayer(...)`。命令缓冲只在屏障播放，所以它是
结构写者——但注册上没有 `structurallyWrites: true`。

冻结表里它侥幸正确：Commit 段整体排在屏障之前。换成图计划后它落到层 4、屏障在层 4 之后，
**它录进缓冲的销毁永远不会播放**——会话关闭后实体泄漏，而且不会抛任何异常。

补上申报后屏障位移到层 5，它也回到屏障之前。这个缺陷与本批无关，是既有代码的问题：
结构写者清单一直是手写的，漏一个是静默的。

### 4.4 剩下的 3 个是设计问题，不是缺陷

补上 `CommunicationSessionCommit` 后仍跨屏障的只有 `PhysicsContactReceipt`、`CombatNpcResult`、
`CombatPlayerResult`。它们不写结构，只写组件值与域队列，位置由"读 `CombatDamageResultQueue`"
这一条依赖决定。把生产者 `CombatDamageRequest` 也申报成写者，屏障位不动、它们仍在屏障后。

量化后可以确认这 3 个键移到屏障之后是**构造上安全的**：

| 判据 | 结果 |
| --- | --- |
| 与 8 个结构写者之间是否有声明依赖 | 无 |
| 跨屏障是否等于跨 tick | 否——屏障是 tick 内播放点，所有层在同一个 `Update` 内跑完 |
| 是否读到本 tick 的伤害结果队列 | 是 |
| 是否延迟任何结构写 | 否 |
| 遇到播放时被销毁的源实体 | 三个消费点都跳过，不抛异常 |

实际差别只有一处：本 tick 在播放时被销毁的实体，它们不再看得到——而它们的容错路径本来就是为这种情况
写的。所以这是可见性语义的变化，不是顺序错误；是否接受属于战斗域判断。

**B5 的采纳门禁因此不通过**。前两项已在同日第二轮修复（§4.5），缺口只剩一项：
3 个战斗结算键的屏障侧语义——纯设计问题，需要领域判断。

## 4.5 修复（同日第二轮）

| 项 | 落点 | 变化 |
| --- | --- | --- |
| `CommunicationSessionCommit` 漏报结构写 | `CommunicationSystemRegistration` | 补 `structurallyWrites: true` 与 reason |
| 7 条多余 `Reads` | `EcsServerRegistrationOrder.DataFlow` | 删除跨 tick 读的同 tick 声明，逐条留注释 |

修复后：100 边 / 7 层 / 5 段 / 屏障位 4 / 翻转键对 218。屏障两侧对比——从屏障前移到屏障后的只有
`PhysicsContactReceipt`、`CombatNpcResult`、`CombatPlayerResult` 三个，**没有任何键从屏障后移到屏障前**。
7 对跨 tick 读保持消费者先跑，54 条声明边全部满足，8 个结构写者全在屏障前、4 个新实体读者全在屏障后。

冻结基线的变化（`Terraria.Server.GoldenProbe` 8/8 PASS）：

| 项 | 修复前 | 修复后 |
| --- | --- | --- |
| 47 键执行序 | — | 不变 |
| 四段划分 / 屏障位 | 5/24/14/4，位 3 | 不变 |
| 编译基线波次 / 段数 | 9 / 9 | 5 / 5 |
| 编译基线屏障位 | 8 | 3 |
| 声明边数 | 60 | 50 |
| 完全无声明的键 | 4 | 7（新增 `PhysicsTileResponse`、`BuffApply`、`CombatPlayerDeathRespawn`） |

只有"编译基线"（由 `DataFlow` 推导的那份）跟着声明修正变了。执行层双跑中，两套执行器现在都遵守
全部 50 条声明边（修复前基线违反 7 条）。

## 4.6 真实世界双跑

用 `src/World/科研.wld`（8400×2400）真实起服两次：

| 项 | segmented（基线） | graph（段图计划） |
| --- | --- | --- |
| 启动 | 成功，127.0.0.1:7777 | 成功，127.0.0.1:7777 |
| 段数 / 屏障位 | 4 / 3 | 5 / 4 |
| ERROR 行 / stderr | 0 / 0 字节 | 0 / 0 字节 |
| unknownSettlements / admittedAuthorityRejected | 0 / 0 | 0 / 0 |
| 慢 tick 告警 | 1 次（107.9 ms） | 1 次（110.7 ms） |

tick 数不是有效对比指标：进程被强杀时 stdout 缓冲会丢，两次运行的 tick 数取决于缓冲刷新时机，
不取决于实际速度。性能对照见 §4.10。

两种模式下世界加载、实体生成、物理预检、出站批处理全部正常。`NSSLC_ECS_SCHEDULING_FORCE_ADOPT=1`
是诊断开关（会打 `graph_force_adopted` 警告），生产采纳仍以"与冻结表逐位一致"为唯一条件。
日志在 `Build/segmented-mode-run.log` 与 `Build/graph-forced-run.log`。

## 4.7 网络节点的 placement 语义

生产 `NetworkDag` 为空，但 placement 的跨图语义已用通信设计的真实时点验证：

`Terraria.Scheduling.NetworkPlacement`（6 PASS）：`Receive` 绑全局开始前约束所有入口；`Forward` 绑具体
逻辑边时只约束那条边；`Send` 绑全局结束后在所有出口之后；三者跨不同锚点时显式依赖仍成立；两个无依赖
发送节点互不排序；网络依赖与锚点冲突时拒绝并列出 `Network` 与 `Placement` 两种来源的边。

`Terraria.Server.NetworkMixed`（5 PASS）：把同样三个节点放到真实 47 键图上——52 节点 / 152 边 / 9 层 /
屏障位 6，可执行节点 50，`Receive` 在层 1 早于第一个逻辑节点，`Send` 在屏障后，加入网络节点不改变任何
逻辑边方向。

所以混合图模型在真实拓扑下成立；缺的是"把哪些通信函数提升为网络节点"这个设计决定，不是模型能力。

## 4.8 设计 §11 的 10 条验收场景全部有可执行验证

| # | 场景 | 验证 |
| --- | --- | --- |
| 1 | 同边两个无依赖网络节点无彼此路径 | `SegmentDag`：`two-network-nodes-on-one-edge-have-no-edge-between-them` |
| 2 | 同边显式 `R1→R2` 被保留 | `explicit-network-edge-is-preserved-on-one-anchor` |
| 3 | 跨边依赖产生 `A→R1→B→R2→C` | `cross-edge-network-dependency-yields-a-r1-b-r2-c` |
| 4 | 网络边与 placement 冲突被拒绝 | `merge-cycle-is-rejected-with-the-constraint-path` |
| 5 | 全局前/后绑定覆盖所有入口/出口 | `global-before-start-covers-every-entry` 等 2 项 |
| 6 | 局部锚点不升级为全局 | `local-start-anchor-only-constrains-its-own-entry` 等 2 项 |
| 7 | 四种 placement 错误被拒绝 | `missing-placement-is-rejected` 等 4 项 |
| 8 | 实现映射不一一对应被拒绝 | `missing-implementation-fails-at-construction` 等 3 项 |
| 9 | 无路径节点调用序改变不影响契约 | `Terraria.Scheduling.Determinism`：720 种排列穷举 |
| 10 | 屏障与图约束冲突被拒绝 | `Terraria.Scheduling.BarrierConflict` |

场景 9 用穷举：6 节点图全部 720 种声明排列下，边集、图 hash、计划身份三者完全一致，执行序出现 12 种
不同结果——正面证明破平不是业务契约。场景 10 同时验证反向：边方向改对后同一角色声明立即被接受，
证明拒绝来自图与角色的矛盾。

## 4.9 设计正文断言审计

除 §11 的 10 条场景，正文的可证伪断言也逐条验证了：

`Terraria.Scheduling.DesignClaims`（7 PASS）：`Compile` 防御性复制 placement 输入；`Rejected.Create`
复制非空诊断且空集合抛异常；拒绝结果不附带 DAG；全局开始前且全局结束后的节点被当环拒绝；多个网络节点
绑同一边界不互相排序；节点集是逻辑∪网络∪边界且无重复；hash 对输入顺序不敏感、对锚点内容敏感。

`Terraria.Scheduling.CompileSteps`（6 PASS）逐步核对 §5 的 7 步编译流程：源图四类错误各有独立码；
两入口两出口全部接线；缺失/重复/恰好一个位置三种情形；合并图同时带三种边来源；节点无裁剪；拓扑 hash
为小写十六进制 SHA-256。

过程中修掉一个探针缺陷：步 ③ 的第一版用 helper 构造，而 helper 从 placement 列表反推网络节点集，
测不出"缺失位置"。改用 `Compile` 直接构造后才真正覆盖。

## 4.10 调度开销基准

墙钟双跑不可重复，性能判据改用确定性基准：47 个空系统各跑 20 000 tick，取 5 轮最优。

`Terraria.Server.SchedulingBenchmark`（4 PASS）：

| 项 | 基线 | 图计划 |
| --- | --- | --- |
| 每 tick 调度开销 | 2 068 ns | 1 626 ns |
| 关键路径宽度 | 无法表达 | 24 |
| 占 60 Hz 预算 | 0.013% | 0.010% |

比值 1.27。图计划多出的价值不是更快，而是**能报出关键路径宽度**——基线只能报"4 段"，
因为段是有序列表，宽度信息在编码时就丢了。7 层对 4 段不是新增串行化，是把"一整段顺序跑"拆成更窄的层。

## 4.11 旧路径退出建议

没有一项建议现在删除：

| 旧路径 | 建议 | 依据 |
| --- | --- | --- |
| 冻结段表 `EcsServerRegistrationOrder.Segments` | 保留 | 图计划仍有 3 个键的屏障侧分歧；删了就失去漂移参照 |
| `EcsSegmentCompiler` / `DagLayering` / `DagCompiler` | 保留，标为旧路径 | `compiled` 模式与 `GoldenProbe` 编译基线仍依赖 |
| `EcsBarrierExecutor` | 保留 | 它跑的就是统一计划投影出的段计划，投影无损（§4.6） |
| `SegmentPlanProjection` | 保留 | 图计划通往生产执行器的唯一桥 |

## 4.12 3 个战斗结算键的影响面

本批唯一的设计分歧。按代码事实把影响面收窄：

| 键 | 对结果做什么 | 屏障侧影响 |
| --- | --- | --- |
| `CombatNpcResult` | 只排空队列，返回值丢弃 | 无 |
| `CombatPlayerResult` | 同上 | 无 |
| `PhysicsContactReceipt` | 写**源实体**的预算与免疫窗口 | 仅当源实体同 tick 被销毁 |

前两个根本不看结果；第三个写的是源实体自己的预算，源被销毁时预算随之消失。

实测那个唯一场景（`Terraria.Server.DestroyedSource`，3 PASS）：源实体先销毁、再跑回执系统——
不抛异常、不记 `UnknownSettlements`、不确认也不回滚。

所以屏障把该键放到销毁之后是安全的：影响面为零到一类无害场景，不是"风险可接受"。
B5 采纳门禁的实质障碍已不存在，剩下的是变更节奏问题。

## 4.13 B0 定案与 API 形状核对

设计 §11 的五个待决项逐条定案并写回设计文档：网络节点粒度未定但不阻塞模型；破平用声明序（720 排列
穷举证明不进图 hash 与计划身份）；并行安全维持两角色；屏障明确为单屏障、跨屏障并行不做；动态计划本批
不做且缺 placement 不能暗中停用节点。

`Terraria.Scheduling.ApiShape`（9 PASS）用反射核对设计 §3.1 的每个公开类型与成员，包括
`SegmentDagCompiler.Compile` 的完整签名，以及 §2.1"实现绑定不进图"——确认没有
`NodeImplementationBinding` 类型，映射由执行器持有。

过程中修掉一个探针缺陷：反射查成员时把"无参"当成"只匹配无参方法"，导致带参的 `Create` 与嵌套类型上
的 `Diagnostics` 被判为缺失。

## 4.14 设计文档与实现对齐

前十轮的改动有几处影响"读设计的人怎么理解现状"，设计文档没跟上，这轮补齐：

- **§11.3 新增**：生产逻辑图由 `EcsServerRegistrationOrder.DataFlow` 推导；`Reads` 只装"本 tick 内由
  更早节点刚写、必须读到新值"的组件。附 7 条跨 tick 读的逐条语义。这条必须写进设计——本批真的删了
  7 条声明，如果只留代码注释，设计就会描述一个已被改掉的输入假设。
- **§11.4 新增**：结构写者清单与屏障位是耦合声明。`CommunicationSessionCommit` 漏报 `structurallyWrites`
  时，冻结表靠"Commit 段在屏障前"侥幸正确；任何把它放到屏障后的计划都会让销毁永不播放且不抛异常。
- **§9 逐条对齐**：执行器等价（投影无损已验证）、动态计划定案为不在范围、跨屏障并行明确不做。
- **§11.1 补充**：真实 47 键图上合法屏障区间实测为单点 4..4，策略只在区间有宽度时才有区别。

## 4.15 退化输入与极端形状

`Terraria.Scheduling.DegenerateGraphs`（8 PASS）：空逻辑图编译成 2 个边界节点 0 条边；空图派生的计划
可执行节点 0、1 层，执行器跑得动且**屏障仍触发一次**；空图下全局边界锚点仍可用、逻辑边锚点被拒绝；
单节点图得到 `Start → 节点 → End`；全孤立节点同层；同一份声明编译两次 hash 相同。

`Terraria.Scheduling.ExtremeShapes`（5 PASS）：1000 深链得 1002 层且无栈溢出（分层用队列不是递归），
999 条逻辑边全部严格跨层；1000 孤立节点 3 层、最大层宽 1000；1000 节点编译 99.46 ms；
500 深链 + 500 孤立混合共 502 层。

过程中修掉三处 off-by-one：我最初把层数算成"链长 + 1"，忘了 `End` 边界自己独占一层，正确是"链长 + 2"。

## 4.16 变异检验

39 个项目全绿只有在断言可能为假时才有意义。做了三次变异，每次改坏一处、确认探针失败、再回滚：

| 变异 | 内容 | 捕获者 |
| --- | --- | --- |
| M1 | `BeforeLogicalStart` 只连第一个入口 | `SegmentDag`：`global-before-start-covers-every-entry` |
| M2 | `AfterLogicalEnd` 只连第一个出口 | `SegmentDag`：`global-after-end-covers-every-exit` |
| M3 | hash 不规范化排序，声明顺序泄漏进 hash | `SegmentDag` 3 项 + `Determinism` 3 项 + `DesignClaims` 1 项 |

三次全部被捕获，回滚后回到全绿。

**顺带发现一个方法论陷阱**：M1 第一次跑时探针仍全绿，原因是 `dotnet run --no-build` 用的是旧的测试项目
dll——库重编译了但测试项目没重新链接。必须先 `dotnet build <测试项目>` 再 `--no-build` 运行。
全量脚本里每个项目都先 build 再 run，所以不受影响；手工单跑时容易踩。

### 规划器与执行器的变异

| 变异 | 内容 | 捕获 |
| --- | --- | --- |
| P1 | 屏障上界 `latest` 忽略读者约束 | `SegmentPlan` 2 项 |
| E1 | 屏障挪到全部层之后 | `SegmentPlan` 1 + `BridgeFidelity` 2 + `DoubleRun` 3 |
| E2 | 层内顺序反转 | 只 `BridgeFidelity` 1 项 |

**P1 暴露了真实覆盖缺口**：第一轮 P1 时 `BarrierConflict` 全绿——它的用例里两条上界恰好重合，测不出
变异。补了"写者层 1、读者层 3"的长链用例后，`the-reader-constraint-actually-bounds-the-barrier` 才在
变异下失败。原断言只覆盖了"矛盾时拒绝"，没覆盖"不矛盾时读者上界生效"。

**E2 只被一个探针抓到是正确分工**：层内顺序属破平策略，设计要求它不能成为业务契约。`SegmentPlan`
不该因此变红，只有测两套执行器逐位一致的 `BridgeFidelity` 应该。若 E2 打红了 `SegmentPlan`，反而说明
那里的断言把破平当成了契约。

### 桥接与投影的变异

| 变异 | 内容 | 捕获 |
| --- | --- | --- |
| B1 | 采纳判定忽略屏障位差异 | 未捕获（当前数据下等价于没改：`sameOrder` 本就 false） |
| B2 | 采纳判定恒为 `true` | `SegmentGraph` 1 项 |
| P1 | 投影忽略屏障位，所有层进前段 | `BridgeFidelity` 2 项 + `SegmentGraph` 3 项 |

B2 才是危险形态：无条件采纳会让分叉计划直接上线，`the-baseline-keeps-running-until-review` 立刻变红。

P1 被两层同时捕获，说明投影的屏障语义有独立于执行器的校验——不是只有一条路径在把关。

## 4.17 同会话出站顺序

Phase 5 要求验证控制消息与实时消息的同会话顺序。客户端应用顺序（R5）需要真实客户端，但入队顺序可以
离线验证——屏障之后各投影的相对顺序决定出站队列写入先后。

`Terraria.Server.OutboundOrdering`（4 PASS）：四个投影两边都在屏障之后；投影相对顺序**两边完全相同**
（`NetworkNpcProjection < ChatNetworkProjection < NetworkWorldProjection < CommunicationOutboundProjection`）；
`CommunicationsOutboundProjection` 在两套计划里都是第 3 位；控制事实生产者先于出站投影。
所以 R4 发送所依据的入队顺序不变，`"Projection` 段顺序没变"是这一点的直接原因。

仍然缺 R5：客户端在 `Netplay.UpdateInMainThread` 里应用对象的顺序需要真实客户端，与既有的"原版客户端
不识别服务器权威扩展位"长期未闭合项同源。

## 5. 过程中被纠正的三件事

1. **屏障策略原先写死为最早合法位**。第一版取 `min(max(写者层)+1, min(读者层))`，在角色声明不全时把
   15 个 Commit 键推到播放之后。改成显式 `SegmentBarrierPolicy`，默认 `Latest`，策略进入计划身份。
2. **破平顺序原先是字典序**。字典序让 47 个键全部位移，且与串行执行器原本的段内声明序不一致。改成按
   `SegmentDag.Nodes` 的编译顺序破平后，位移降到 46 个键，翻转键对从 406 降到 295。
3. **双跑探针一开始漏了角色声明**。探针只声明了 3 个结构写者、0 个新实体读者，于是屏障被推到最前、
   四个投影跑到屏障之前，报告成了"15 个跨屏障"。补全为生产的 7 写者 / 4 读者后，跨屏障归零——
   差异来自探针漏报，不是图的问题。

## 6. 一个被这批挖出来的既有缺陷

基线 `EcsServerRegistrationOrder.Segments` 自身违反 7 条由 `DataFlow` 推导出的声明边：
`PlayerItemUse→ItemUseEmission`、`AttributeTick→LifeAttributeSynchronization`、
`BuffTick→LifeAttributeSynchronization`、`BuffTick→BuffApply`、`SpatialSimulation→PhysicsContactCapture`、
`SpatialSimulation→PhysicsTileResponse`、`CombatLifeRestore→CombatPlayerDeathRespawn`。

这些边的两端在基线里顺序相反，说明"段内按声明序"这条规则从来没有被声明边校验过。新计划 0 条违反，
但这不构成直接替换的理由：其中几条可能是有意的跨 tick 读，需要逐条确认是声明写错还是顺序写错。

## 7. 未闭合

- 网络 DAG 为空：生产里没有网络处理节点。placement 的跨图语义已用通信设计的真实时点验证（§4.7），
  缺的是"把哪些通信函数提升为网络节点"的设计决定。
- 生产执行器仍是 `EcsBarrierExecutor`，但它跑的是统一计划投影出的段计划，投影已验证无损
  （`Terraria.Server.BridgeFidelity`：48 步调用序、屏障位、失败归因逐项相同）。
- 新计划未采纳：技术障碍已消除（§4.12 影响面实测为零风险），剩余是变更节奏决定。
- ~~未做真实世界双跑~~（已补，见 §4.6）。
- ~~7 条 `DataFlow` 多余 `Reads` 未修~~（已关闭，见 §4.5）。
- ~~`CommunicationSessionCommit` 漏报结构写~~（已关闭，见 §4.5）。
- `EcsSegmentCompiler` / `DagLayering` 与新的规划器并存，旧路径未删。
- ~~动态计划未与统一图对齐~~（已定案为不在本设计范围，见设计 §11）：`Compile` 的网络节点集合就是本次
  编译的确切集合，动态选择若要做必须形成节点闭合的执行子计划。
- 探针尚未做系统变异检验，只抽了三处（§4.16）。