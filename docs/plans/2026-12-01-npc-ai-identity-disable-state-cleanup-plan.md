# NPC AI 身份路由与禁用状态清理计划

| 项目 | 值 |
| --- | --- |
| 计划 ID | `PLAN-2026-12-01-NPC-AI-IDENTITY-DISABLE-CLEANUP` |
| 状态 | `implemented`（B1–B3 已实施 → [CR](../cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md)；§7 三项仍待维护者裁决） |
| 日期 | 2026-12-01 |
| 策略 | 分批修改、逐批验收、保留独立回退点 |
| 范围 | NPC 移动意图路由、AI 禁用停止与状态写回、NPC AI 验证和调度读写声明 |
| 目标 | 删除基于瞬时 Phase 猜测行为身份的分支，并清除禁用 AI 后残留的组件状态与行为运行时状态 |
| 关联计划 | [NPC 冗余数据模型清理计划](2026-11-28-npc-redundant-data-model-cleanup-plan.md) |
| 关联记录 | [NPC 冗余数据模型清理记录](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md) |

本计划重开既有计划 §2.6 中“`AiBehaviorSelectionComponent` 只作为查询准入闸门”的决策，范围仅覆盖身份路由与 AI 禁用后的状态清理。旧计划已完成的其它批次继续按原记录维护。

## 1. 现状证据

1. [NpcEntityDefinition.cs](../../src/NSSLC.Server/Registration/NpcEntityDefinition.cs) 已为 NPC 写入 `AiBehaviorSelectionComponent`，Guide 使用 `BehaviorId = "Guide"`，Slime 使用 `BehaviorId = "Slime"`。
2. [NpcMovementIntentSystem.cs](../../src/NSSLC/Share/AI/AIBehavior/NpcMovementIntentSystem.cs) 的查询未读取 `AiBehaviorSelectionComponent`，并用 `Phase` 为 `Idle` 或 `Wander` 推断 Guide。行为状态是运行结果，身份键已经存在于实体组件中。
3. [EcsServerRegistrationOrder.cs](../../src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs) 的 `NpcMovementIntent` 读集合当前只声明 `NpcBehaviorStateComponent`。改读身份组件时必须同步更新数据流声明。
4. [NpcBehaviorStateSystem.cs](../../src/NSSLC/Share/AI/AIBehavior/NpcBehaviorStateSystem.cs) 在 `AiComponent.Enabled == false` 时直接返回，因此没有调用共享绑定的停止入口，也没有清空 `NpcBehaviorStateComponent`。
5. 共享 [AiEntitySystem.cs](../../src/NSSLC/Share/AI/AiEntitySystem.cs) 已提供 `Stop`，`AiBinding` 会在行为活动时调用 `StopCore` 并返回清理意图。`AiResult` 要求调用方按序消费这些意图。
6. [SlimeAiBehavior.cs](../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs) 的 `StopCore` 会清除计时器、方向和初始化标记并写出默认意图。[GuideAiBehavior.cs](../../src/NSSLC/Share/AI/AIBehavior/System/GuideAiBehavior.cs) 目前只写出默认意图，没有清除 `_modeTime`、`_direction`、`_walking`、`_blockedLastTick`。

## 2. 删除与收敛范围

| 编号 | 位置 | 清理内容 | 保留的现有能力 |
| --- | --- | --- | --- |
| A1 | `NpcMovementIntentSystem` | 删除 `Phase is Idle or Wander` 作为 Guide 身份判断的逻辑，改读现有 `BehaviorId` | `Phase` 继续表达已选行为内部的当前进度 |
| A2 | `NpcBehaviorStateSystem` | 删除禁用分支的提前返回，改为消费绑定停止结果并清空完整行为状态 | 继续使用共享 AI 的绑定、停止和意图写回 API |
| A3 | `GuideAiBehavior.StopCore` | 补齐停止时私有运行时字段复位，消除禁用后恢复旧周期状态的路径 | Guide 现有 Idle/Wander 计算和正常 tick 节奏 |
| A4 | NPC 读写声明与验证 | 补充移动系统对身份组件的读取声明，并在既有验证项目覆盖身份错配阶段与禁用恢复 | 现有 `Terraria.Npc.Ai` 验证项目和调度节点 |

本轮不新增组件、行为类型枚举、目录、状态缓存或通用框架。行为选择继续使用已有 `AiBehaviorSelectionComponent.BehaviorId`。

## 3. 目标行为

### 3.1 身份路由

- `BehaviorId.Value == "Guide"` 时进入 Guide 移动规则。
- `BehaviorId.Value == "Slime"` 时进入 Slime 移动规则。
- 识别行为身份只读 `BehaviorId`。不得从 `Idle`、`Wander`、`Chase` 或其它行为状态反推身份。
- 未识别的 `BehaviorId` 采用暂定的关闭策略，写入零速度、无跳跃的 AI 移动意图，不套用 Guide 或 Slime 规则。
- Guide 和 Slime 已有状态到移动值的映射保持原有数值与计算顺序。

精确 ID 值沿用 NPC 定义当前使用的大小写。新增统一常量的必要性列入第 7 节审核项。

### 3.2 禁用状态清理

对 `AiComponent.Enabled == false` 的 NPC：

1. 若实体仍有 AI 绑定，通过 `_ai.Stop(entity)` 停止活动行为，并按返回顺序将所有 `NpcAiIntent` 写回行为状态。
2. 完成停止意图消费后，将 `NpcBehaviorStateComponent` 写为默认值，确保 `Phase`、`ActionPhase`、`StateSlot0` 和 `StateSlot1` 全部清零。禁用持续期间每 tick 均维持默认值。
3. 若实体没有绑定，仍清空 `NpcBehaviorStateComponent`，不调用要求绑定存在的停止 API。
4. Guide 的 `StopCore` 将 `_modeTime` 设为 `0`、`_direction` 设为 `1`、`_walking` 设为 `false`、`_blockedLastTick` 设为 `false`，再写出默认 `NpcAiIntent`。Slime 的既有停止复位保持。
5. AI 重新启用后，Guide 和 Slime 从各自初始运行时状态重新开始，不恢复禁用前的周期、跳跃计时、方向或状态槽值。

停止结果仍须消费，即使随后组件被强制归零。该顺序保留绑定清理回调的现有语义，也覆盖未来 Stop 回调发出的其它清理意图。

## 4. 实施批次

### B1：按现有身份键路由移动

修改：

1. 将 `AiBehaviorSelectionComponent` 加入 `NpcMovementIntentSystem` 查询和查询回调。
2. 根据 `BehaviorId` 分派 Guide 与 Slime 规则，删除 Phase 推断身份的局部判断。
3. 对未知 ID 写入零速度、无跳跃的 AI 移动意图，避免旧状态将实体误路由到某个已知行为。
4. 在 `EcsServerRegistrationOrder.DataFlow` 的 `NpcMovementIntent` 读集合加入 `AiBehaviorSelectionComponent`。
5. 在 `Test/Terraria.Components/Terraria.Npc.Ai/Program.cs` 扩展既有测试，不新建验证项目。

验收：

- Slime 的 `Idle` 或 `Wander` 状态不会触发 Guide 的步行和跳跃分支。
- Guide 的非 Guide 阶段值不会触发 Slime 的追逐加速分支。
- 未知 ID 不会根据 `Phase` 被识别为 Guide 或 Slime，移动意图为零速度且不跳跃。
- 当前 Guide Idle/Wander 和 Slime Chase/跳跃场景与既有预期一致。
- `NpcMovementIntent` 的系统查询组件与 `DataFlow` 读集合一致。

**实施核对**：前四条由 `VerifyIdentityRoutesMovement` 与既有 Guide/Slime 轨迹断言覆盖。
最后一条按 `DataFlow` 自身语义收窄——读集合只声明「本 tick 由更早系统刚写、必须读到新值」的组件，
因此新增了身份组件，而 `GroundingComponent`/`VelocityComponent` 由更晚的
`SpatialSimulation` 写入，属于跨 tick 读旧值，不进声明。GoldenProbe 里新增
`npc-movement-declares-behavior-identity` 把这条要求钉住。

退出条件：生产移动系统不再用 Phase 判断身份，既有验证通过，调度声明完整。

### B2：禁用时停止并清空所有旧状态

修改：

1. 将 `NpcBehaviorStateSystem` 的禁用分支调整为绑定存在时调用 `_ai.Stop(entity)`，并消费返回的所有意图。
2. 禁用分支最终将完整 `NpcBehaviorStateComponent` 重置为默认值；无绑定时同样清空。
3. 补齐 `GuideAiBehavior.StopCore` 的四个私有运行时字段复位。
4. 在既有验证程序覆盖 Guide 与 Slime 活动后禁用、连续禁用、无绑定禁用和重新启用。
5. 验证禁用后的移动意图为零速度且不跳跃，NPC 网络投影不再带有禁用前的行为槽值。

验收：

- 活动 Guide 禁用后状态四字段均为默认值，Guide 私有周期从初始值开始。
- 活动 Slime 禁用后状态四字段均为默认值，Slime 跳跃计时、方向和初始化标记复位。
- 重复禁用不产生旧行为状态或重复有效停止动作。
- 禁用时缺少 AI 绑定不会留下非默认行为状态，也不会抛出“实体没有 AI 绑定”的异常。
- 重新启用后行为从初始状态运行，正常运行轨迹仍满足既有断言。

退出条件：组件状态与两个现有行为运行时的禁用残留均清零，停止意图被完整消费。

### B3：调度与文档验收

1. 核对 `NpcMovementIntent` 的查询签名和 `DataFlow` 声明。
2. 更新现行 NPC AI 文档和验证 PASS 文案，记录身份键驱动移动分派的规则。已完成计划保留为历史记录，新决策由本计划承接。
3. 执行受影响项目构建，再运行 NPC AI 验证和服务器调度探针。
4. 记录实际改动、验证命令、退出码和回退点到对应 CR。实施完成后按 progress 保存约束更新当前轮次。

退出条件：组件项目、服务器项目、NPC AI 验证和调度探针均通过，文档中的身份与禁用行为描述一致。

## 5. 回归场景

| 场景 | 可判定结果 |
| --- | --- |
| Guide 为 Idle、Wander，Slime 为 Chase | 当前行为和移动结果与基线一致 |
| Slime 的 Phase 被设为 Wander | 不运行 Guide 的移动与跳跃规则 |
| Guide 的 Phase 被设为 Chase | 不运行 Slime 的追逐加速规则 |
| 未知 BehaviorId 且 Phase 为 Wander 或 Chase | 身份不从 Phase 推断，AI 移动意图为零速度、无跳跃 |
| Guide 正在 Wander 时禁用 AI | Stop 输出被消费，四个组件状态字段归零，私有行走状态复位，移动停止 |
| Slime 正在 Chase 或跳跃计时中时禁用 AI | Stop 输出被消费，四个组件状态字段归零，私有跳跃状态复位，移动停止 |
| 禁用期间连续更新后重新启用 | 状态保持默认，行为以初始运行时状态重启 |
| 禁用 AI 且没有绑定 | 状态归零，不调用无绑定停止 API |

## 6. 验证入口

从仓库根目录使用项目选定的 .NET SDK。每个受影响项目先构建，再运行对应验证器；测试运行使用新构建的程序集，不使用旧 DLL。

```powershell
dotnet build src/NSSLC/Terraria.Components.csproj
dotnet build src/NSSLC.Server/NSSLC.Server.csproj
dotnet build Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj
dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-build --no-restore
dotnet build Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj
dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --no-build --no-restore
```

如 GoldenProbe 的数据流快照覆盖组件读集合，更新对应基线并确认差异仅包含本轮新增的身份读取。构建产物应位于 `Build/bin/`。

## 7. 待审核事项

1. 未知 `BehaviorId` 暂按零速度、无跳跃处理。请确认此关闭策略适用于未来新增 NPC 行为。
   **实施口径**：按暂定策略落地，验证程序钉住「未知 ID + Wander/Chase 仍是零速度、不跳跃」。
2. `BehaviorId` 当前是普通字符串键，计划沿用 `"Guide"` 与 `"Slime"` 精确值。请确认是否保持现状，或在实施时只抽取共享常量，不新增身份组件或目录。
   **实施口径**：只在 `NpcMovementIntentSystem` 内抽两个私有 `const string`，未新增组件、枚举或目录；
   若将来出现第三个读取方，再考虑共享常量。
3. NPC 定义同时装配 `AiComponent` 的运行时行为类型和 `AiBehaviorSelectionComponent.BehaviorId`。实施时将核对已存在的 Guide/Slime 定义一致性；若要求动态装配也强制校验类型与 ID 对应关系，应另行审定边界，避免本计划引入新的注册框架。
   **实施核对**：`NpcEntityDefinition` 的 Guide 为 `GuideAiBehavior` + `"Guide"`、Slime 为
   `SlimeAiBehavior` + `"Slime"`，两处一致；刷怪表也复用 Slime 定义。注册期强制校验仍未引入。

## 8. 回退边界

- B1 回退只恢复移动系统身份分支、对应查询组件和 `DataFlow` 读集合，以及该批验证断言。
- B2 回退只恢复禁用分支和 Guide 停止复位逻辑，以及该批验证断言。
- B3 回退文档与探针基线时保留前两批源码回退点，不覆盖同一工作树的其它未提交修改。

## 9. 完成条件

1. Guide/Slime 分类只由现有 `BehaviorId` 驱动，Phase 不再承担身份推断。
2. 禁用 AI 后，组件行为状态和行为实例私有运行时状态均回到初始值。
3. 已有身份值、未知身份、无绑定、重复禁用和重新启用的回归场景全部通过。
4. NPC AI 验证项目与服务器调度探针使用本轮构建结果通过，数据流声明与系统查询一致。
5. 实施记录包含改动清单、验证命令和退出码，且没有新增行为身份数据模型。
