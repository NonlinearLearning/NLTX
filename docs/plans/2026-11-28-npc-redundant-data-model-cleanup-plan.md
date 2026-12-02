# NPC 冗余数据模型清理执行计划

| 项目 | 值 |
| --- | --- |
| 计划 ID | `PLAN-2026-11-28-NPC-REDUNDANT-DATA-MODEL-CLEANUP` |
| 状态 | `done`（B0–B6 已完成；B4 与 B2 合并提交，B5 一并删除无读者的 `tick` 参数） |
| 日期 | 2026-11-28 |
| 策略 | `spec` 批次验收；每批独立构建、独立回滚 |
| 范围 | `src/NSSLC/Npc/**`、`src/NSSLC/Share/AI/System/AiAnchor*.cs`、NPC AI 验证项目与相关 README |
| 目标 | 删除已被 DAG 调度与共享 AI 目录取代的顺序锚点、意图分派表和重复目录，并清掉无读者的行为状态字段 |
| 前置证据 | 生产顺序由 `EcsServerRegistrationOrder.DataFlow` 驱动；`NpcAiOrdering` 已于 `c403e19` 删除 |
| 关联审计 | [组件协作可解决问题清单](../reviews/audits/2026-11-28-resolvable-component-collaboration-problems.md)、[组件协作问题清单](../reviews/audits/2026-11-28-component-collaboration-problem-list.md) |
| 关联设计 | [Scheduling 组件协作子 DAG 与运行时读写端口设计](../architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md) |
| 关联历史 | [CR-2026-11-24 AI 声明接口收口](../cr/CR-2026-11-24-ai-declaration-interface.md)、[移除声明序协作系统计划](2026-11-27-remove-declaration-order-scheduler-keep-segmented-barrier-plan.md) |

## 1. 目标与判断口径

当前生产顺序只有一个来源：

```text
EcsServerRegistrationOrder.DataFlow
  → DagCompiler / DagLayering
  → EcsSegmentCompiler
  → EcsSegmentPlan
  → EcsBarrierExecutor
```

`EcsServerRegistrationOrder.ValidateDataFlow` 在启动时拒绝任何残留的内联 `reads:` / `writes:`，
因此 `DataFlow` 是节点读写集的唯一真源。NPC AI 与 Movement 的关系已经由数据流表达：

```text
NpcAiIntent       Writes  NpcBehaviorStateComponent
NpcMovementIntent Reads   NpcBehaviorStateComponent
```

这条边比旧锚点更强：锚点只说“在某类步骤之前/之后”，数据边说“后者必须读到前者本 tick 新写的值”。

AI 声明仍然保留，但只保留三件事：

1. 有哪些行为实现；
2. 每个行为需要哪些调用内事实；
3. 如何从这些事实构造行为运行时。

它不再承担顺序、提交目标或意图种类这三种职责。

删除判据，四条同时成立才允许删：

1. 生产代码没有消费者，或消费者本身只服务于被删对象；
2. DAG 或共享 AI 目录已经拥有等价或更强的表达；
3. 删除不改变 tick 内行为、网络投影和现有验证断言；
4. 测试、README 与历史文档的引用已同步迁移或标注。

本计划删除的是“AI 声明自己被调度”的那部分模型，不是 AI 行为本身。

## 2. 当前冗余清单

### 2.1 顺序锚点链

| 编号 | 位置 | 现状 | 为什么可删 |
| --- | --- | --- | --- |
| A1 | `src/NSSLC/Share/AI/System/AiAnchor.cs:20` | 两个成员 `InputApply`、`MovementCommit` | 唯一投影者 `NpcAiOrdering` 已删除；枚举本身不再产生边或规则 |
| A2 | `src/NSSLC/Share/AI/System/AiAnchorBindings.cs:18` | 锚点到注册键的绑定表，含 `EnsureResolvable` | 生产零调用；只有 `Terraria.Npc.Ai` 测试在用 |
| A3 | `src/NSSLC/Npc/System/NpcAiCatalog.cs:24-25,56-67,88-92,94-120` | 声明构造的 `after` / `before` 参数、`After` / `Before` 属性、`CopyAnchors`、正反重叠校验 | 校验对象没有消费者；两条锚点不产生任何调度效果 |
| A4 | `src/NSSLC/Npc/System/NpcAiCatalog.cs:165-217` | `EnsureConsistent(bindings, aiRegistrationKey)` | 生产零调用；只有测试构造“同一注册既前又后”的反例 |
| A5 | `src/NSSLC/Npc/System/NpcAiDeclaration.cs:43-44,65-66` | 两条声明重复写 `after: [InputApply]`、`before: [MovementCommit]` | 纯注释性数据；顺序由 `DataFlow` 与段计划决定 |

### 2.2 意图种类与提交表

| 编号 | 位置 | 现状 | 为什么可删 |
| --- | --- | --- | --- |
| B1 | `src/NSSLC/Npc/Command/NpcAiIntentKind.cs:4-7` | 只有一个成员 `SetBehaviorState` | 枚举不可能出现第二个值；构造函数已经拒绝其他值 |
| B2 | `src/NSSLC/Npc/Command/NpcAiIntent.cs:16-19,38` | `Kind` 参数与属性恒为 `SetBehaviorState` | 常量字段无信息量；保留 `NpcAiIntent` 其余字段即可 |
| B3 | `src/NSSLC/Npc/System/NpcAiIntentCommitTable.cs:1-156` | kind 到目标组件再到 handler 的分派表、`NpcAiCommitContext`、`NpcAiCommitHandler`、`NpcAiIntentCommit` | 表只有一行；目标恒为 `NpcBehaviorStateComponent`；handler 只转调 `WithDecision` |
| B4 | `src/NSSLC/Npc/System/NpcAiCatalog.cs:17-92` | `NpcAiBehaviorDeclaration` 的 `Emits` / `Commits`、非空与去重校验 | `Emits` 恒为一个成员，`Commits` 是提交表的恒等投影 |
| B5 | `src/NSSLC/Npc/System/NpcAiCatalog.cs:219-257` | `DeclaredCommits()`、`DeclaredEmits()` 聚合 | 生产零调用；只有测试断言集合等于自己 |
| B6 | `src/NSSLC/Npc/NpcBehaviorStateSystem.cs:27-40,110-119` | 构造期 `EnsureComplete` / `EnsureDispatches` 与 tick 内查表分派 | 1 个 kind、1 个目标、1 个 handler；直接调用 `WithDecision` 等价 |

### 2.3 重复行为目录

| 编号 | 位置 | 现状 | 为什么可删 |
| --- | --- | --- | --- |
| C1 | `src/NSSLC/Npc/System/NpcAiCatalog.cs:127-163` | `NpcAiCatalog` 自己实现 Add、去重、Seal、Declarations | 与 `src/NSSLC/Share/AI/System/AiBehaviorCatalog.cs` 逻辑重复；共享泛型目录当前生产零消费者 |

### 2.4 无消费者的手工计算分支

| 编号 | 位置 | 现状 | 为什么可删 |
| --- | --- | --- | --- |
| D1 | `src/NSSLC/Npc/NpcBehaviorStateSystem.cs:16-22,42-54,69-79,96-103` | `_manualRequirements` 加 `_manualCalculator` 构造路径 | 全仓库 `src/` 与 `Test/` 零调用；生产只有共享 AI 运行时一个入口 |

### 2.5 行为状态死字段与死枚举成员

| 编号 | 位置 | 现状 | 为什么可删 |
| --- | --- | --- | --- |
| E1 | `src/NSSLC/Npc/Component/NpcBehaviorStateComponent.cs:47-51` | `StateEnteredTick`、`LastDecisionTick`、`DecisionCooldown` | 全仓库只写不读；`DecisionCooldown` 永远为 0 且原样回传 |
| E2 | `src/NSSLC/Npc/System/NpcBehaviorPhase.cs:3-13` | `Investigate`、`Flee`、`ReturnHome`、`Stunned` | 四个成员没有任何生产者或消费者；实际只用 `Idle`、`Wander`、`Chase`、`Attack` |

### 2.6 不作为冗余删除的相邻项

以下为 11 月 28 日清理边界及后续复核结果。

- `NpcAiIntent` 类型本身：共享 `AiBehavior<TIntent>` 要求一个 `unmanaged` 输出类型；它是 AI 运行时的请求值，不是第二个行为状态。
- `NpcBehaviorStateComponent`：设计文档已标记为“AI runtime / 行为反馈的候选状态”，但整体删除需要另立计划；本计划只清死字段。
- `NpcAiLifeFact` 已于 2026-12-02 删除，史莱姆直接读取战斗域的 `LifeComponent`。[生命输入与验证](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md#10-史莱姆生命输入复核)
- `NpcAiMovementFact`、贡献器接口、工厂和四个实现均已删除。快照按声明直接复制位置、速度、着地和生命组件。向导仍须具备三个移动组件才能运行。仅目标和世界条件保留专用快照值。目录内 11 个文件的处置、回归与待审项见[逐文件复核](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md#11-npc-系统目录逐文件复核)。
- `AiBehaviorSelectionComponent` 提供查询准入和 NPC 移动分派所读的行为身份。[身份与禁用清理](../cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md)
- `NpcMovementIntentSystem` 的 `stableNodeOrder: 30`：Movement 仲裁输入，不是调度顺序；本计划不动。

## 3. 目标形态

### 3.1 声明

`NpcAiRuntime` 创建并封存共享行为目录。向导与史莱姆的声明共用位置、速度和着地组件要求，史莱姆另读目标、生命组件和世界条件。运行时在绑定实体前检查每项输入能否采集。[现行声明](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiRuntime.cs)

### 3.2 输出与提交

```csharp
public readonly record struct NpcAiIntent
{
  public NpcAiIntent(
      NpcBehaviorPhase phase = NpcBehaviorPhase.Idle,
      int actionPhase = 0,
      float stateSlot0 = 0f,
      float stateSlot1 = 0f)
  {
    // 保留 phase、actionPhase、stateSlot 的取值校验。
  }

  public NpcBehaviorPhase Phase { get; }
  public int ActionPhase { get; }
  public float StateSlot0 { get; }
  public float StateSlot1 { get; }
}
```

`NpcBehaviorStateSystem.Update` 直接提交：

```csharp
foreach (NpcAiIntent intent in intents)
{
  state = state.WithDecision(
      intent.Phase,
      intent.ActionPhase,
      intent.StateSlot0,
      intent.StateSlot1);
}
```

没有 kind、目标组件和 handler 三层间接。

### 3.3 行为状态

```csharp
public readonly record struct NpcBehaviorStateComponent
{
  public NpcBehaviorStateComponent(
      NpcBehaviorPhase phase = NpcBehaviorPhase.Idle,
      int actionPhase = 0,
      float stateSlot0 = 0f,
      float stateSlot1 = 0f);

  public NpcBehaviorPhase Phase { get; }
  public int ActionPhase { get; }
  public float StateSlot0 { get; }
  public float StateSlot1 { get; }

  public NpcBehaviorStateComponent WithDecision(
      NpcBehaviorPhase phase,
      int actionPhase,
      float stateSlot0 = 0f,
      float stateSlot1 = 0f);
}
```

`tick` 一并退出提交签名：它此前只服务于 `LastDecisionTick` 守卫和 `StateEnteredTick` 计算，
两个字段删掉后它没有剩余用途，保留一个没人读的参数正是本计划要清的那类冗余。
如果后续需要“阶段进入 tick”，应作为独立组件新增，不在本计划里预埋。

### 3.4 枚举

```csharp
public enum NpcBehaviorPhase : byte
{
  Idle = 0,
  Wander = 1,
  Chase = 3,
  Attack = 4
}
```

保留原数值，不重排。删除成员留下的数值空洞是有意的：任何未来存档或网络载荷若引用旧值，
不会因为删除而改变含义。

## 4. 批次计划

```text
B0 冻结行为与静态基线
 └─> B1 删除锚点链
      └─> B2 塌缩意图分派
           └─> B3 合并重复目录
                └─> B4 删除手工计算分支
                     └─> B5 收口行为状态字段与枚举
                          └─> B6 文档、测试与验证收口
```

B1 与 B2 都改 `NpcAiBehaviorDeclaration` 的构造函数，B3 直接删除该类型，因此三者严格串行；
并行执行会让同一段签名被两个批次各改一次，回滚时无法只退其中一个。

### B0：冻结行为与静态基线

动作：

1. 记录 `Terraria.Npc.Ai` 当前全部 PASS 行与断言数量；
2. 记录 `Terraria.Entity.Scheduling`、`Terraria.Scheduling.Layering`、`Terraria.Server.GoldenProbe` 的基线；
3. 记录服务器启动日志中的 `ecs.npc.spawned`、`ecs.npc.network_sync`、`ecs.server.ready`；
4. 记录以下符号的当前出现次数，作为删除前证据：
   - `AiAnchor`、`AiAnchorBindings`
   - `NpcAiIntentKind`、`NpcAiIntentCommitTable`
   - `NpcAiCatalog`、`NpcAiBehaviorDeclaration`
   - `StateEnteredTick`、`LastDecisionTick`、`DecisionCooldown`
   - `NpcBehaviorPhase.Investigate`、`Flee`、`ReturnHome`、`Stunned`
5. 记录 Guide 与 Slime 的行为观察：Guide 的 Idle/Wander 切换、Slime 的 Chase 与跳跃节拍、受击后进入 `Attack` 的 tick。

退出条件：

- 有一份可重复执行的基线输出；
- 没有源码改动；
- 每个后续批次都有独立 git 提交点。

### B1：删除顺序锚点链

删除：

- `src/NSSLC/Share/AI/System/AiAnchor.cs`
- `src/NSSLC/Share/AI/System/AiAnchorBindings.cs`

修改：

- `NpcAiCatalog.cs`：构造参数去掉 `after` 与 `before`；删除 `After`、`Before`、`CopyAnchors`、正反重叠校验、`EnsureConsistent`；
- `NpcAiDeclaration.cs`：删除两个锚点数组实参；
- `Test/Terraria.Components/Terraria.Npc.Ai/Program.cs`：删除 `VerifyAnchorOrdering()` 与入口调用；
- `src/NSSLC.Infrastructure/Scheduling/README.md`：删除或改写第 1 节表格中的 `NpcAiOrdering` / `AiAnchor` 行、第 6 节“锚点解析已删除”行；
- `src/NSSLC/Share/AI/README.md`：若仍有锚点描述，改为“顺序由调度 DAG 负责”。

验证：

- `git grep -n "AiAnchor" -- src` 为空；
- `Terraria.Npc.Ai` 其余探针 PASS；
- 声明目录仍为 2 个行为、4 个事实。

退出条件：

- 锚点类型、绑定表和 `EnsureConsistent` 不再存在于生产代码；
- 没有测试继续断言锚点边或规则。

### B2：塌缩意图种类与提交表

删除：

- `src/NSSLC/Npc/Command/NpcAiIntentKind.cs`
- `src/NSSLC/Npc/System/NpcAiIntentCommitTable.cs`

修改：

- `NpcAiIntent.cs`：删除 `Kind` 参数与属性；`phase` 未定义时抛 `ArgumentOutOfRangeException(nameof(phase))`，修正当前误用 `nameof(kind)` 的写法；
- `NpcAiCatalog.cs`：`NpcAiBehaviorDeclaration` 只保留 `Behavior` 一个字段；删除 `Emits`、`Commits`、`DeclaredCommits`、`DeclaredEmits`；
- `NpcAiDeclaration.cs`：删除每条声明的意图种类数组；
- `NpcBehaviorStateSystem.cs`：删除 `catalog` 构造参数、`EnsureComplete`、`EnsureDispatches` 和查表循环；直接 `state.WithDecision(...)`；
- `GuideAiBehavior.cs`、`SlimeAiBehavior.cs`、`SlimeAiRules.cs`：构造 `NpcAiIntent` 时去掉第一个 kind 实参；
- `src/NSSLC.Server/Program.cs`：`NpcBehaviorStateSystem` 构造去掉 `npcAi.Catalog`；
- `Test/Terraria.Components/Terraria.Npc.Ai/Program.cs`：删除 `VerifyCommitTable()` 与入口调用；声明探针不再检查 `Emits`、`EnsureDispatches` 和不可分派 kind 反例。

保留：

- `NpcAiIntent` 类型仍为 `unmanaged` 请求值；
- 行为输出的 `IReadOnlyList<NpcAiIntent>` 形状不变，避免改动共享 AI 契约。

验证：

- `git grep -n "NpcAiIntentKind" -- src` 为空；
- NPC 行为断言（Guide Idle/Wander、Slime Chase 与跳跃、受击 Attack）与 B0 基线一致；
- `NpcBehaviorStateSystem` 只有一个 `WithDecision` 提交点。

退出条件：

- 没有 kind 到目标再到 handler 的第二张表；
- 新行为只实现 `AiBehavior<NpcAiIntent>` 即可，不需要登记任何提交行。

### B3：合并重复行为目录

动作：

- `NpcAiDeclaration.CreateCatalog()` 返回 `AiBehaviorCatalog<NpcAiIntent>`；
- `NpcAiRuntime` 的目录字段、构造参数和 `Catalog` 属性改用 `AiBehaviorCatalog<NpcAiIntent>`；
- 删除 `src/NSSLC/Npc/System/NpcAiCatalog.cs`，`NpcAiBehaviorDeclaration` 一并删除；
- 测试中的 `NpcAiCatalog` 与 `NpcAiBehaviorDeclaration` 改为共享泛型类型。

必须保留的共享目录行为：

- `Add` 拒绝重复行为类型；
- `Seal` 后拒绝新增；
- `Declarations` 保持声明顺序；
- `CreateBehavior()` 仍用声明中的 `Reads` 构造运行时。

验证：

- `git grep -n "NpcAiCatalog" -- src` 为空；
- `AiBehaviorCatalog` 有真实生产消费者；
- 目录的重复注册、封存后注册、未投影读取三种拒绝仍被测试覆盖。

退出条件：

- 只剩一个行为目录实现；
- 行为集合与 B0 完全相同（2 个）。

### B4：删除无消费者的手工计算分支

修改：

- `NpcBehaviorStateSystem.cs`：删除 `_manualRequirements`、`_manualCalculator`、第二个公开构造和私有构造中的双路径分支；只保留 `(world, ai, snapshots)` 一条路径；
- `Update` 只保留共享 AI 运行时分支。

验证：

- `git grep -n "manualCalculator" -- src` 为空；
- `NpcBehaviorStateSystem` 构造调用点在 `src/` 与 `Test/` 全部更新；
- 没有测试依赖第二个构造。

退出条件：

- 类只有一个构造入口；
- 不存在绕过共享 AI 运行时的直接计算路径。

### B5：收口行为状态字段与枚举成员

修改：

- `NpcBehaviorStateComponent`：删除 `StateEnteredTick`、`LastDecisionTick`、`DecisionCooldown` 三个构造参数、属性和校验；`WithDecision` 去掉 `tick` 与 `decisionCooldown` 两个参数以及 `tick < LastDecisionTick` 守卫；
- `NpcBehaviorStateSystem.cs`：`Update` 里的 `long tick = context.Tick;` 随提交签名一起删除（该局部变量失去唯一用途）；
- `NpcCombatResultSystem.cs`：`WithDecision` 调用改为 `state.WithDecision(NpcBehaviorPhase.Attack, state.ActionPhase)`，去掉 `tick` 与 `state.DecisionCooldown` 两个实参；`NpcMovementIntentSystem.cs` 不读写这三个字段，无需改动；
- `NpcBehaviorPhase`：删除四个无引用成员，保留原数值；
- 检查 `src/NSSLC.Network/NpcNetworkProjectionSystem.cs`：确认只读 `StateSlot0`、`StateSlot1`、`ActionPhase`，不读被删字段。

验证：

- `git grep -n "StateEnteredTick" -- src` 为空；
- `git grep -n "DecisionCooldown" -- src` 为空；
- 四个枚举成员在 `src/` 与 `Test/` 均无引用；
- NPC 网络投影的 payload 长度、坐标、AI slot 与 `Terraria.Npc.Ai` 的 `VerifyNpcNetworkProjection` 断言不变；
- Guide 与 Slime 的行为 tick 序列与 B0 对照无差异。

退出条件：

- 行为状态组件只保留有读者的字段；
- 枚举只保留实际生产与消费的成员；
- 没有任何存档、网络或回放路径引用被删字段。

### B6：文档、测试与验证收口

动作：

1. 更新 `src/NSSLC/Share/AI/README.md` 的“声明与目录”一节：删除 `NpcAiCatalog` 与 `Emits` 示例，改为 `AiBehaviorCatalog<NpcAiIntent>`；
2. 更新 `src/NSSLC.Infrastructure/Scheduling/README.md` 的锚点相关行，写明“NPC AI 不再声明顺序锚点，顺序由 DataFlow 与段计划决定”；
3. 在 `docs/cr/CR-2026-11-24-ai-declaration-interface.md` 文首加一行状态说明，标注 P3 锚点与 P4 提交表已被本计划取代；不重写历史正文；
4. 新增 `docs/cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md`，记录实际删除清单、构建与验证证据；
5. 按 [progress 信息保存约束](../../Context/项目约束/progress信息保存约束.md) 更新 `Context/progress.md`：本轮有未闭合项时用 L2，闭环后用 L1；
6. 更新 `Test/Terraria.Components/Terraria.Npc.Ai/Program.cs` 的文件头说明与 PASS 文案，不再把锚点或提交表当作能力。

退出条件：

- 没有 README 继续把 `NpcAiCatalog`、`Emits`、`AiAnchor` 写成现存能力；
- 新 CR 能独立解释删了什么、为什么现在能删、验证了什么；
- progress 行数与字节数在上限内。

## 5. 不变量

### 5.1 行为

- Guide 的 Idle/Wander 周期、转向、跳跃条件不变；
- Slime 的 Chase 判定、跳跃计时、攻击性判定不变；
- 受击后 `NpcCombatResultSystem` 写入 `Attack` 的时机不变；
- `NpcBehaviorStateComponent` 仍是 NPC 行为状态的唯一权威组件；
- AI 仍只提交行为状态，不直接写 Movement、Combat 或 Life。

### 5.2 调度

- 注册键、段计划、屏障位置不变；
- `EcsServerRegistrationOrder.DataFlow` 仍声明 `NpcAiIntent` 写 `NpcBehaviorStateComponent`、`NpcMovementIntent` 读它；
- compiled 模式的节点数、边数与屏障基线不因本计划改变；
- 不新增组件、队列、系统或调度入口。

### 5.3 网络与存档

- NPC 网络投影只读 `StateSlot0`、`StateSlot1`、`ActionPhase` 和既有生命、位置、速度字段；
- 不改变 payload 长度、字段顺序或初始快照标志；
- 不新增存档字段，也不删除任何已进入存档的字段。

## 6. 验证矩阵

### 6.1 静态检查

| 检查 | 预期 |
| --- | --- |
| `AiAnchor` 与 `AiAnchorBindings` 生产引用 | 0 |
| `NpcAiIntentKind` 与 `NpcAiIntentCommitTable` 生产引用 | 0 |
| `NpcAiCatalog` 与 `NpcAiBehaviorDeclaration` 生产引用 | 0 |
| `StateEnteredTick`、`LastDecisionTick`、`DecisionCooldown` 生产引用 | 0 |
| `NpcBehaviorPhase` 的四个未使用成员 | 0 |
| `NpcBehaviorStateSystem` 公开构造数 | 1 |
| `NpcBehaviorStateSystem` 提交点 | 1 |
| `NpcBehaviorStateSystem.Update` 读取 `context.Tick` | 0 |

### 6.2 构建与验证命令

```text
dotnet build src/NSSLC/Terraria.Components.csproj --nologo --verbosity minimal
dotnet build src/NSSLC.Server/NSSLC.Server.csproj --nologo --verbosity minimal
dotnet build Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --nologo --verbosity minimal
dotnet build Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj --nologo --verbosity minimal
dotnet build Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --nologo --verbosity minimal
```

```text
dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-build --no-restore
dotnet run --project Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj --no-build --no-restore
dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --no-build --no-restore
```

每个批次必须记录：命令、项目、退出码、warning 与 error 数、输出路径。产物必须在 `Build/bin/`。

### 6.3 真实启动

```text
$env:NSSLC_ECS_SCHEDULING = 'segmented'
NSSLC.Server.exe src/World/科研.wld
```

预期：

- `ecs.npc.spawned` 正常；
- `ecs.npc.network_sync` 持续产生；
- `ecs.server.ready` 到达；
- stderr 为空；
- 没有 `ecs.server.failed`；
- Guide 与 Slime 行为与 B0 观察一致。

再跑一次 `compiled`：

```text
$env:NSSLC_ECS_SCHEDULING = 'compiled'
NSSLC.Server.exe src/World/科研.wld
```

预期节点数、边数、层数与屏障位与 B0 一致；差异只允许出现在诊断文本，不允许出现在系统顺序。

## 7. 回滚

每个批次独立提交，回滚顺序与执行顺序相反：

1. B6 文档与测试回滚；
2. B5 恢复行为状态字段与四个枚举成员；
3. B4 恢复手工计算分支；
4. B3 恢复 `NpcAiCatalog` 与 `NpcAiBehaviorDeclaration`；
5. B2 恢复 `NpcAiIntentKind` 与提交表；
6. B1 恢复锚点类型、绑定表与声明参数。

B1 到 B4 不改变组件布局、协议或存档格式，回滚只影响编译期 API。B5 会改变
`NpcBehaviorStateComponent` 的构造签名，但当前没有存档或网络字段引用被删属性；若发现隐藏引用，
应停止 B5 并只完成 B1 到 B4。

## 8. 风险与处理

| 风险 | 影响 | 处理 |
| --- | --- | --- |
| 把 `NpcAiIntent` 一起删掉 | 共享 AI 运行时失去 `unmanaged` 输出类型 | B2 明确保留类型，只删 `Kind` 与提交表 |
| 锚点删除后测试仍断言边或规则 | 验证假绿或编译失败 | B1 删除 `VerifyAnchorOrdering`，静态 grep 门禁 |
| `NpcAiCatalog` 合并后丢失重复与封存校验 | 行为集合可漂移 | B3 保留共享目录的 Add 与 Seal 行为，并补重复与封存测试 |
| B5 删除字段命中隐藏反射或序列化 | 存档或网络行为变化 | 先 grep 全部 `src/` 与 `Test/`；发现引用即推迟该字段，只清理无引用项 |
| 受击 `Attack` 写入被误当成可删反馈 | 战斗后移动行为改变 | B5 保留 `NpcCombatResultSystem` 的写入，只改 `WithDecision` 参数 |
| `NpcCombatResultSystem` 的写未出现在 `DataFlow` | DAG 仍有一个未声明的第二写者 | 本计划不静默把它加入 `Writes`（会改变段内顺序）；在 B6 的新 CR 中记录为独立缺口，另立决策 |
| 批次过大导致回滚困难 | 单批失败污染后续 | 每批独立提交，B1 到 B5 各自可单独回滚 |

## 9. 本计划不处理的事项

- `NpcBehaviorStateComponent` 的整体删除：设计文档要求另立计划；本计划只删无读者字段；
- `NpcCombatResultSystem` 的未声明写：保留现状，作为 DAG 覆盖率缺口单独记录，不在本次顺手声明；
- 11 月 28 日保留的快照采集层已于 12 月 2 日收窄为一个适配器与两种专用观察值。[逐文件复核](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md#11-npc-系统目录逐文件复核)
- `AiBehaviorSelectionComponent` 的身份用途见[后续实施记录](../cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md)。
- `NpcMovementIntentSystem` 的 `stableNodeOrder`：属于 Movement 仲裁，不属于 DAG；
- 共享目录与 NPC 目录二选一的另一种方向（删除共享目录、保留 NPC 目录）：若审批倾向该方向，B3 改为反向迁移，其余批次不变；
- 客户端输入驱动 NPC AI 的全链路、真实客户端表现验收：不在本计划范围。

## 10. 完成条件

1. 第 6.1 节静态检查全部为 0；
2. `Terraria.Components`、`NSSLC.Server` 与三个验证项目构建 exit 0，0 error；
3. `Terraria.Npc.Ai` 的 PASS 行覆盖：Guide Idle/Wander、Slime Chase 与跳跃、受击 Attack、NPC 网络投影、声明读取投影；
4. `Terraria.Entity.Scheduling` 与 `Terraria.Server.GoldenProbe` 结果与 B0 基线一致；
5. segmented 与 compiled 两种模式都能真实启动到 `ecs.server.ready`，stderr 为空；
6. README、新 CR、progress 均已更新，且没有文档仍把锚点、提交表或 `NpcAiCatalog` 写成现存能力；
7. 每个批次有独立提交与回滚点；
8. 新 CR 明确记录 `NpcCombatResultSystem` 未声明写这一遗留缺口，以及它的关闭条件（由谁验、怎样算过）。

## 11. 执行记录

2026-11-28 按 `spec` 完成 B0–B6，实际执行与计划有三处偏差：

- B4（手工计算分支）与 B2 合并：两者改同一个 `NpcBehaviorStateSystem.cs`，分开提交会留下
  “旧分支 + 新提交”的中间态；
- B5 同时删除 `WithDecision` 的 `tick` 参数：它只服务于 `LastDecisionTick` 与
  `StateEnteredTick`，字段删掉后没有读者；
- B1 与 B2 严格串行：两者都改 `NpcAiBehaviorDeclaration` 的构造签名。

结果：

| 项 | 证据 |
| --- | --- |
| 代码删除 | 16 files changed，57 insertions，936 deletions |
| 构建 | `Terraria.Components` 0 warning / 0 error；`NSSLC.Server` 0 error；`Terraria.Npc.Ai` 0 warning / 0 error |
| NPC 验证 | `PASS declaration-drives-inputs | declared=2 facts=4 unprojectable-rejected=True` |
| 调度验证 | `Terraria.Entity.Scheduling`、`Terraria.Scheduling.Layering`、`Terraria.Server.GoldenProbe` 全部 PASS |
| 清理前后 A/B | `planVersion`、`graphHash`、`components=34`、`nodes=47`、`edges=46`、`barrierPosition=3` 完全一致 |
| 真实启动 | segmented 与 compiled 均到 `ecs.server.ready`，stderr 0 字节 |

详细证据见 [CR-2026-11-28 NPC 冗余数据模型清理](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md)。
2026-11-29 补记：`NpcCombatResultSystem` 的未声明写已删除（该写没有读者）；`NpcBehaviorStateComponent`
整体删除审查结论为保留；剩余未闭合项只有客户端表现验收。见
[NPC 三项未闭合审查](../reviews/audits/2026-11-29-npc-unclosed-items-review.md)。

2026-12-02，NPC 行为已迁至 `Share/AI/AIBehavior/`。本计划中的原路径用于定位清理前的实现，新路径和行为验证见[迁移记录](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md#12-统一-ai-行为归属)。
