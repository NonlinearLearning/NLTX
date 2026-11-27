# CR-2026-11-27：禁止组件间复合数据与意图融合

| 项目 | 值 |
| --- | --- |
| 文档 ID | `CR-2026-11-27-COMPONENT-DATA-TRANSFER-BOUNDARY` |
| 状态 | `closed`（组件边界 B0–B4 与 Scheduling RuntimeAccess/Movement owner B0–B7 均完成；未来 Combat AI 扩展需遵守独立请求边界） |
| 日期 | 2026-11-27 |
| 提出人 | 用户 |
| 渠道 | 对话 |
| 影响级别 | `major` |
| 相关领域 | ECS 组件边界、AI、Projectile、NPC、Movement、系统调度 |
| 后续执行计划 | [Scheduling 运行时读写端口与 Movement 单一 owner](../plans/2026-11-27-scheduling-runtime-access-movement-owner-execution-plan.md) |

## 1. 需求原文

> 现在组件间传递数据是禁止的例如这种将多个组件意图融合在一起ProjectileAiAdapter

提出时间：2026-11-27（Asia/Shanghai；具体时刻以会话记录为准）。

用户随后确认：

- 按重大变更处理；
- 禁止范围是禁止把多个组件字段融合成新的复合状态/意图，系统仍可读取多个组件作为查询输入，
  但结果必须交给明确 owner 的请求/命令边界。

## 2. 已确认的规则口径

本 CR 将“组件间传递数据”解释为以下禁止项：

1. 不得把多个权威组件字段重新打包成一个复合组件、复合意图或跨域聚合状态，并以此作为
   另一个组件的输入模型。
2. 不得让一个适配器同时承担多个组件意图的解释、合并和提交，使其成为隐藏的跨组件协调 owner。
3. AI 行为只产生自身域声明的单一意图值；目标域请求由目标域定义并负责安装/提交。
4. 系统仍可以在查询边界读取多个组件，也可以构造计算所需的不可变事实快照；读取本身不等于
   组件传递。快照不得成为权威组件的替代副本，也不得跨 tick 保存为隐藏状态。
5. 跨域状态变化继续遵循《ECS 系统输入边界约束》：通过目标域的请求组件、意图组件或受控队列
   进入目标 owner；目标域系统负责最终写入。

允许的最小形态是：

```text
多个权威组件 --只读查询--> 计算/行为（不可变事实）
                                  └──> 一个明确目标 owner 的请求/意图
目标域系统 --安装/提交--> 目标域权威组件
```

不允许的形态是：

```text
组件 A + 组件 B + 组件 C --> 一个跨域复合意图/复合组件 --> 多个 owner
```

## 3. 触发证据

原 `src/NSSLC/Projectile/ProjectileAiAdapter.cs` 同时完成以下不同职责；现在由
`ProjectileAiMovementSystem` 直接提交 Movement 请求，并删除了没有生产消费者的 Projectile AI 心跳组件：

- `ProjectileAiMovementSystem` 查询 `AiBehaviorSelectionComponent`、
  `ProjectileDispositionStateComponent`；
- 读取 `AiComponent` 并驱动共享 AI 绑定；
- 通过 `IAiSnapshotProvider` 从位置、速度、追踪和目标组件投影 AI 事实；
- 解释 `ProjectileMovementIntent`；
- `ProjectileAiMovementSystem` 生成 `MovementIntentRequest` 并写入 Movement 域队列。

旧适配器同时连接 AI 运行时、Projectile 行为状态和 Movement 请求，成为多组件意图融合点；当前
实现已将两个 owner 拆开，最终 Movement 写入仍由 `MovementIntentRequestSystem` 执行。

同类风险还存在于以下相邻路径，需在审计中判定是否属于同一规则：

- `src/NSSLC/Npc/NpcBehaviorStateSystem.cs`、`NpcMovementIntentSystem.cs` 与 `NpcAiIntentCommitTable`；
- `src/NSSLC/Projectile/System/ProjectileAiSnapshotProvider.cs` 及其 contributors；
- `src/NSSLC/Share/AI/AiSnapshot.cs`、`IAiSnapshotProvider<T>` 和共享 AI 输出模型；
- `src/NSSLC/Share/Physics/Movement/Command/MovementIntentRequest.cs`；
- `src/NSSLC.Server/Program.cs` 中 AI、目标获取、移动安装和空间协调的注册顺序。

## 4. 影响评估

### 4.1 架构影响

- 需要为每个复合入口划分唯一 owner，区分“事实查询”“AI 计算”“状态推进”“目标域请求提交”。
- 需要重新核对系统读写集、段计划和屏障，防止拆分后引入一 tick 延迟或第二个权威写者。
- 需要明确 AI 结果是否仍可作为领域命令值；若保留，必须保证它只属于一个 owner，不能同时驱动
  Projectile 状态和 Movement 状态。
- 需要把跨域请求的载荷限制为目标域语义；`ProjectileMovementIntent` 只保留目标速度，不能回带
  Projectile 状态或生命周期字段。

### 4.2 生产代码影响

首批影响范围：

- `src/NSSLC/Projectile/ProjectileAiMovementSystem.cs`；删除无消费者的 Projectile AI 心跳组件；
- `src/NSSLC/Projectile/Command/ProjectileMovementIntent.cs`；
- `src/NSSLC/Projectile/System/ProjectileAiSnapshotProvider.cs` 与 contributors；
- `src/NSSLC/Npc/NpcBehaviorStateSystem.cs`、`NpcMovementIntentSystem.cs` 与 `NpcAiIntentCommitTable`；
- `src/NSSLC/Share/AI/**`、`src/NSSLC/Share/Physics/Movement/**`；
- `src/NSSLC.Server/Program.cs`、系统注册键与协调规则；
- Projectile、NPC AI、Movement/Spatial、实体调度验证项目。

### 4.3 行为风险

- AI 首帧绑定或首帧速度意图丢失；
- AI 输出到 Movement 请求的可见性从同 tick 变为下一 tick；
- Projectile AI 心跳状态被删除；不再有 revision 推进或额外状态顺序风险；
- Movement、Combat 或 Projectile 出现重复提交；
- 目标 revision、句柄 generation、tick 或失败分类在拆分中丢失；
- 快照成为隐藏的第二份权威状态。

## 5. 实施边界与非目标

本 CR 不要求把所有“一个系统读取多个组件”的查询机械拆开，也不要求为每个字段创建一个系统。
拆分依据是状态所有权、读写集、跨域副作用和调度可见性。

本 CR 不改变：

- 位置、速度仍由空间协调系统提交；
- Movement 请求仍由 Movement 域安装；
- Combat、Attributes、Buff 和生命周期的既有 owner；
- 网络协议、存档格式和参考客户端，除非审计证明它们直接依赖被移除的复合模型。

## 6. 已实施批次

本轮采用已确认的 `graph` 策略，以下批次均已实施：

| 批次 | 内容 | 验收重点 |
| --- | --- | --- |
| B0 | 全仓审计复合意图、复合组件和跨组件聚合入口，建立 owner/读写/phase 表 | 规则边界与违规清单可定位 |
| B1 | Projectile AI：将行为计算、Projectile 自有状态推进、Movement 请求提交拆为明确 owner 的组合 | AI 行为输出不携带 Movement/Projectile 双重语义；同 tick 行为保持 |
| B2 | Projectile 快照与 AI 输出模型收窄 | 快照只作计算输入；无跨 tick 权威副本；缺失输入/失败语义保持 |
| B3 | NPC AI 对齐同一规则 | AI 只提交行为状态；Movement owner 从状态与事实提交移动请求；Combat 保持独立 |
| B4 | 调度与验证收口 | 读写声明、协调规则、README、审计和验证项目全部同步 |

## 7. 已完成与未完成验收

- [x] 复合入口均有唯一状态 owner 和明确目标域请求边界；未来 NPC Combat 只能新增独立请求契约。
- [x] `ProjectileAiMovementSystem` 只提交 Movement 请求，不推进或保存 Projectile AI 心跳状态。
- [x] `ProjectileMovementIntent` 只承载 Movement 目标速度，不携带 Projectile 状态或生命周期语义。
- [x] AI 快照是一次计算输入，不保存权威状态，不跨 tick 作为隐藏队列。
- [x] Movement、Projectile、Combat 等本次触及的权威组件各自只有约束允许的写者。
- [x] 系统注册顺序和读写声明覆盖 Projectile/NPC 拆分后的真实读写集，错位时启动失败。
- [x] Projectile、NPC AI、Movement/Spatial、实体调度和服务器烟测通过；NPC 行为状态与 Movement owner 拆分已覆盖。
- [x] 变更后的 Projectile 错误、结果未知、失败载荷和请求丢弃语义符合《错误处理约束》。

## 8. 回滚与未决项

回滚以批次为单位：保留原文件和注册键的可恢复提交点，先恢复最近一个通过行为验证的组合，
再撤销对应的读写声明和文档变更。不得通过同时保留旧适配器和新 owner 让两个路径并行写同一状态。

未决项留给未来能力扩展：

1. Movement 请求是否由 Movement 域定义专属 AI 输入，还是保留通用 `MovementIntentRequest`；
2. AI 快照是否继续使用通用 `AiSnapshot`，以及如何证明它不构成复合权威组件；
3. NPC 若新增 Combat AI，必须新增 Combat 请求生产者和独立输出契约；
4. 当前阶段计划中各系统的读写声明、屏障和同 tick 保证如何随后续扩展更新。

## 9. 流程状态

- 需求原文已记录；
- 用户已确认 `major` 分级；
- 用户已确认“禁止复合意图/跨组件聚合，保留系统查询多个组件”的规则口径；
- 正式 CR 已归档；
- formal iteration 策略已确认为 `graph`；
- Projectile B1/B2、NPC B3 和 B4 已实施并通过定向与回归验证；Scheduling RuntimeAccess/Movement owner B0–B7 已实施，最终验证见 §10。

## 10. 本轮验证记录

| 命令 | 结果 | 产物/证据 |
| --- | --- | --- |
| `dotnet build src/NSSLC/Terraria.Components.csproj --nologo --verbosity minimal` | 退出码 0；0 警告；0 错误 | `Build/bin/Terraria.Components/Debug/net10.0/` |
| `dotnet run --project Test/Terraria.Components/Terraria.Projectile/Terraria.Projectile.csproj --no-build --no-restore` | 退出码 0；全部 PASS | Projectile 生成、AI、Movement 请求、快照、穿透、终止链路通过；无 AI 心跳组件装配 |
| `dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-build --no-restore` | 退出码 0；PASS | Guide/Slime 状态与 Movement owner 拆分、跳跃、追踪和网络投影通过 |
| `dotnet run --project Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj --no-build --no-restore` | 退出码 0；全部 PASS | 段顺序、屏障和读写契约通过 |
| `dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/Terraria.Scheduling.Layering.csproj --no-build --no-restore` | 退出码 0；全部 PASS | DAG、层级、屏障位置和冲突诊断通过 |
| `dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.RuntimeAccess/Terraria.Scheduling.RuntimeAccess.csproj --no-build --no-restore` | 退出码 0；全部 PASS | ComponentCatalog、RuntimeAccess 权限/租约、DynamicPlan 依赖闭包和 Movement 裁决通过 |
| `dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --no-build --no-restore` | 退出码 0；49 键、9 层、65 条边、覆盖率探针全部 PASS | `Build/bin/Terraria.Server.GoldenProbe/Debug/net10.0/` |
| `dotnet build src/NSSLC.Server/NSSLC.Server.csproj --nologo --verbosity minimal` | 退出码 0；0 警告；0 错误 | `Build/bin/NSSLC.Server/Debug/net10.0/` |
| 真实启动（`NSSLC_WORLD_FILE=src/World/科研.wld`，约 120 秒） | 出现 `ecs.server.ready`；`ecs.scheduling.roles mode=segmented writers=8 readers=4 barrierAfter=3 segments=4`；`ecs.server.stopped` 正常出现 | 运行期间 `ecs.projectile.precheck admittedAuthorityRejected=0`；未见本次拆分引发的故障 |
| 真实启动（2026-11-28，`NSSLC_WORLD_FILE=src/World/科研.wld`，约 54 秒） | `ecs.server.ready`、`ecs.scheduling.runtime_plan`（49 nodes / 34 components / 48 graph edges）、tick 0–2774、`ecs.server.stopped` 均出现 | RuntimeAccess 首 tick 无授权异常；`ecs.projectile.precheck admittedAuthorityRejected=0`；仅有既有慢 tick / tick skipped 告警 |
| 真实启动（2026-11-28 最终接线，约 39 秒） | `ecs.server.ready`、同一 `runtime_plan`、tick 0–1850、`ecs.server.stopped` 均出现 | 生产 manifest 从注册声明投影 RuntimeReads/RuntimeWrites；无 RuntimeAccess 异常，`ecs.projectile.precheck admittedAuthorityRejected=0`；仅有既有慢 tick / tick skipped 告警 |

真实启动期间有既有的 `ecs.server.tick_skipped` 慢 tick 告警；它不改变本次启动成功、调度注册和
Projectile 预检为 0 的结果，也未在本轮扩大处理范围。

## 11. Scheduling RuntimeAccess 收口（B0–B7）

本 CR 后续关联的 Scheduling 计划已完成以下边界收口：组件身份由 append-only `ComponentCatalog`
管理，49 个系统注册组成完整 `CollaborationGroupManifest`，静态图和动态计划在启动时编译并绑定
`GraphHash`/`PlanVersion`。每个系统 tick 通过 `EcsRuntimeAccessFrame` 获得绑定 World、Tick、Node、
Group 和计划版本的声明式端口；权限、实体生存期、组件存在性和租约失效均有稳定拒绝路径。

`MovementIntentRequest`、`MovementIntentRequestQueueComponent`、`MovementIntentRequestQueue` 和
`MovementIntentRequestSystem` 已从生产代码与验证项目删除。Player、NPC、Projectile 和外力生产者
直接调用 `IMovementAccess.Write`，Movement owner 按优先级、来源等级、稳定节点序和访问序列裁决，
SpatialSimulation 通过 RuntimeRead 读取当前 tick 的最终值。删除队列后，FreshReads/ProducedWrites
编译基线由原 11 层/68 条边变为 9 层/65 条边；49 键、四段和屏障位置保持不变。
