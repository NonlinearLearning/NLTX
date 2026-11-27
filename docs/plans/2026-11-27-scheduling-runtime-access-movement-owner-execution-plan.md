# Scheduling 组件协作子 DAG、运行时读写端口与 Movement 单一 owner 执行计划

| 项目 | 值 |
| --- | --- |
| 文档 ID | `PLAN-2026-11-27-SCHEDULING-COLLABORATION-DAG-RUNTIME-ACCESS` |
| 状态 | `completed` |
| 日期 | 2026-11-27 |
| 策略 | `graph` 外层依赖 + `spec` 批次验收 |
| 关联架构 | [组件协作子 DAG 与运行时读写端口设计](../architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md) |
| 关联变更 | [CR-2026-11-27 组件复合数据与意图融合](../cr/CR-2026-11-27-component-data-transfer-boundary.md) |
| 适用范围 | Scheduling、组件目录、协作组、静态/动态 DAG、RuntimeAccess、Movement owner、Player/NPC/Projectile 生产者 |

本计划合并原“运行时读写端口与 Movement 单一 owner”计划中的有效批次，并加入组件身份、协作子 DAG、
StaticDAG、DynamicDAG 和 RuntimeAccessFrame 的实现顺序。架构模型是本计划的唯一概念来源；本文件只规定
落地步骤、依赖和验收。

## 1. 目标与完成状态

最终运行时链路：

```text
ComponentCatalog
  → CollaborationGroupCatalog
  → StaticDAG
  → DynamicDAG + dependency closure
  → EcsSegmentPlan
  → RuntimeAccessFrame
  → IEcsRuntimeAccess / IMovementAccess
  → Movement arbitration
  → SpatialSimulation
```

完成后应满足：

- 组件拥有稳定 `ComponentId`，身份 append-only，删除保留 tombstone；
- 节点、组件、协作组和计划版本身份分离；
- 一个组件可以被多个协作组引用，但只在组件目录登记一次；
- StaticDAG 是所有已注册协作组的合并结果；
- DynamicDAG 只能由完整协作组和依赖闭包形成；
- 动态计划只能在 tick 边界切换；
- `Reads/Writes` 继续表达 DAG 的 FreshReads/ProducedWrites；
- `RuntimeReads/RuntimeWrites` 单独表达运行时访问授权；
- Scheduling 每个 tick 提供绑定 `World/Tick/PlanVersion/NodeId/GroupId` 的访问帧；
- Movement 只有一个逻辑写 owner；
- Player/NPC/Projectile/Combat 的 Movement 写入按明确优先级稳定裁决；
- 旧 Movement 请求队列和安装系统最终删除；
- 生产代码不能绕过访问端口直接写 `MovementIntent`。

## 2. 依赖图与批次

```text
B0 ComponentCatalog + identity rules
 ├─> B1 CollaborationGroupManifest + StaticDAG compiler
 │    └─> B2 DynamicDAG selector + plan versioning
 │         └─> B3 RuntimeAccessFrame + Read/Write authorization
 │              ├─> B4 MovementAccess + priority arbitration
 │              │    └─> B5 Player/NPC/Projectile/Combat migration
 │              └─> B6 Dynamic plan switching and lifecycle verification
 └──────────────────────────────────────────────────────────────┐
                                                                ↓
                                      B7 old queue deletion + final verification
```

### B0：组件目录与稳定身份

实现：

- `ComponentId`、`ComponentDescriptor`、ComponentCatalog；
- append-only 分配；
- tombstone 和 schema version；
- ComponentId 与 Arch `ComponentType`、EntityId、NodeId 的分离；
- 组件 owner、存储类型和 RuntimeAccess 能力标记。

验收：

- 重复 ComponentId、重复语义、版本冲突和未知 runtime type 在构建期拒绝；
- 删除组件保留 tombstone，不复用旧身份；
- 同一组件被多个组引用时只有一个 ComponentId；
- ComponentCatalog 不负责实体装配，结构变更仍由 EntityDefinition/CommandBuffer 完成；
- 新增验证覆盖分配、重复、tombstone、版本和未知值。

### B1：协作组 Manifest 与 StaticDAG

实现：

- `NodeId`、`CollaborationGroupId`；
- `CollaborationGroupManifest`；
- 组内 Components/Nodes/Edges/Dependencies；
- `FreshReads/ProducedWrites`；
- `RuntimeReads/RuntimeWrites`；
- StaticDAG 合并器和 GraphHash。

校验：

- 所有组件和节点已注册；
- 组内节点唯一；
- 边端点存在；
- 依赖可以闭包；
- 无环；
- 读写组件属于组；
- 每个写组件有唯一 owner 或明确 owner 内裁决策略；
- 合并组时重复节点、重复边和互相冲突的 owner 被拒绝；
- GraphHash 覆盖组件版本、组版本、节点、边、读写和 owner 策略。

验收：

- 用 A → B → C 协作组验证节点、组件、FreshReads、ProducedWrites 和 RuntimeReads/Writes 的关联；
- 静态图缺节点、缺组件、成环、重复边和 owner 冲突均得到稳定诊断；
- 现有 49 键调度仍可由 StaticDAG 映射到现有 `EcsSegmentPlan`，未改变生产顺序；删除 Movement 请求队列后，FreshReads/ProducedWrites 编译基线冻结为 9 层、65 条边。

### B2：DynamicDAG 与完整协作组激活

实现：

- `DynamicPlan`；
- SelectedGroups 选择；
- 依赖闭包；
- DynamicDAG 合并；
- PlanVersion/GraphHash 绑定；
- tick 边界切换入口。

规则：

- DynamicDAG 只能是 StaticDAG 的组闭合子集；
- 不能只激活组内部分节点或边；
- 组依赖缺失时整组拒绝激活；
- 激活边的两个端点必须都激活；
- 动态计划不能在 Update 中途修改；
- 旧计划的访问帧在切换边界失效。

验收：

- 完整组激活通过；
- 缺依赖、半组、孤立边、静态图外节点/边和 tick 中途切换全部拒绝；
- 相同组集合得到相同 PlanVersion/GraphHash；
- 不同组集合不会共享旧访问帧。

### B3：RuntimeAccessFrame 与通用 Read/Write

实现：

- `EcsRuntimeAccessFrame`；
- `IEcsRuntimeAccess.Read/TryRead/Write`；
- RuntimeAccess 租约绑定当前 NodeId/GroupId/PlanVersion；
- `RuntimeAccessDeclaration`；
- `EcsServerTickContext` 提供当前系统访问端口；
- Scheduling 访问异常和稳定诊断载荷。

运行时检查：

- RuntimeRead/RuntimeWrite 权限；
- World 所属；
- 实体存活；
- 组件存在；
- 当前 tick；
- 当前 PlanVersion；
- 值写入与结构变更分离；
- 访问帧不可跨 tick 或跨系统复用。

验收：

- 权限允许路径读取和写入已有值组件；
- 未声明读、未声明写、死实体、缺组件、错误 World、过期 tick、旧计划端口均拒绝；
- 现有 DAG `Reads/Writes` 结果不因 RuntimeReads/Writes 增加而改变；
- 访问异常包含 NodeId、GroupId、ComponentId、Entity 和 Tick。

### B4：MovementAccess 与单一 owner 裁决

实现：

- `IMovementAccess`；
- `MovementAccess` owner；
- `MovementWriteStatus/MovementWriteResult`；
- SourceRank 表；
- 稳定 NodeOrder 和 AccessSequence；
- 对 `MovementIntent` 的唯一写入入口。

裁决键：

```text
(Intent.Priority,
 SourceRank(Intent.Source),
 StableNodeOrder,
 AccessSequence)
```

SourceRank：Input=10、Ai=20、Mount=30、ExternalForce=40、Teleport=50。

验收：

- 高 Priority 胜出；
- 同 Priority 按 SourceRank 胜出；
- 同 Priority/Source 按稳定 NodeOrder 和 AccessSequence 破平；
- 结果不依赖 Arch 查询、Dictionary 枚举或系统偶然调用顺序；
- stale tick、无效实体、缺 `MovementIntent` 返回类型化结果；
- 访问权限失败抛 Scheduling 诊断异常；
- SpatialSimulation 读取到当前 tick 的最终裁决值。

### B5：Movement 生产者迁移

迁移：

- PlayerInputApply → `IMovementAccess.Write`；
- `NpcMovementIntentSystem` → `IMovementAccess.Write`；
- `ProjectileAiMovementSystem` → `IMovementAccess.Write`；
- ExternalForce/Combat Movement 生产者 → `IMovementAccess.Write`。

删除目标：

- `MovementIntentRequest`；
- `MovementIntentRequestQueueComponent`；
- `MovementIntentRequestQueue`；
- `MovementIntentRequestSystem`。

验收：

- 生产代码不再构造旧 Movement 请求；
- Player/NPC/Projectile/Combat 的同 tick 移动、跳跃、追踪和优先级结果保持；
- `MovementIntent` 没有绕过 `IMovementAccess` 的写入；
- Movement 写 owner 只有一个。

### B6：动态计划切换与生命周期

实现：

- Tick N 使用 DynamicPlan v1 和 RuntimeAccessFrame v1；
- 边界编译并校验 DynamicPlan v2；
- Tick N+1 使用 v2；
- 旧访问租约失效；
- 结构 CommandBuffer 仍在唯一屏障播放。

验收：

- tick 中途切换被拒绝；
- v1 访问帧不能操作 v2 计划；
- 组件 Add/Remove 仍只能通过结构命令；
- 计划切换后实体访问、系统顺序、屏障和错误诊断稳定。

### B7：删除旧链路与最终验证

删除：

- 旧队列、请求值和安装系统；
- 旧注册键、DataFlow 条目、段计划节点和测试；
- 旧 README/CR/审计描述。

最终验证：

- RuntimeAccess contract verification；
- Movement arbitration verification；
- Projectile verification；
- NPC AI verification；
- Entity Scheduling verification；
- DAG/Layering verification；
- GoldenProbe；
- Server build；
- 真实启动 smoke test。

完成条件：生产源码没有旧 Movement 请求链，没有绕过 `IMovementAccess` 的 `MovementIntent` 写入，
Static/Dynamic DAG、RuntimeAccessFrame、单一 owner 和优先级裁决均有验证证据。

## 3. 与现有代码的迁移映射

| 当前实现 | 目标实现 | 批次 |
| --- | --- | --- |
| `EcsServerRegistration.Reads/Writes` | DAG FreshReads/ProducedWrites | B1/B3 |
| 无稳定组件目录 | `ComponentCatalog` + `ComponentId` | B0 |
| `EcsSegmentPlan` | Static/Dynamic DAG 编译输出 | B1/B2 |
| 无运行时访问租约 | `RuntimeAccessFrame` | B3 |
| `MovementIntentRequestQueueComponent` | MovementAccess owner 内部裁决状态 | B4/B5 |
| `MovementIntentRequest` | `IMovementAccess.Write` 参数 | B5 |
| `MovementIntentRequestSystem` | MovementAccess owner | B4/B5 |
| `MovementIntent` | Movement owner 当前 tick 值 | B4/B5；是否内化到 Spatial 另立决定 |
| `ProjectileBehaviorStateComponent` | 已删除的无消费者状态 | 不恢复 |
| `NpcBehaviorStateComponent` | NPC AI/反馈候选状态 | 不由本计划自动删除 |

## 4. 回滚

每批保留上一批可运行组合。RuntimeAccess 或 Movement 裁决行为出现差异时，恢复生产者到旧请求队列，
但禁止旧队列和新 MovementAccess 同时写入同一实体。DynamicPlan 回滚使用上一份已验证的 PlanVersion；
不能回退到未校验的半组图。

## 5. 最终 DoD

- [x] ComponentCatalog 身份和版本规则通过；
- [x] 所有生产协作组 Manifest 通过静态合并校验；
- [x] DynamicDAG 只能由完整协作组闭包形成；
- [x] RuntimeReads/RuntimeWrites 与 FreshReads/ProducedWrites 语义分离并有测试；
- [x] `EcsServerTickContext` 提供当前访问帧；
- [x] `IMovementAccess.Read/Write` 权限和实体/tick/计划检查有效；
- [x] Movement 单一 owner 和优先级裁决稳定；
- [x] Player/NPC/Projectile/Combat 全部迁移；
- [x] 旧 Movement 请求链已删除；
- [x] 49 键调度、DAG、段计划和屏障基线按实际结果冻结；
- [x] 服务器构建、GoldenProbe 和真实启动通过；
- [x] 架构设计、执行计划、CR、审计和 progress 状态一致。
