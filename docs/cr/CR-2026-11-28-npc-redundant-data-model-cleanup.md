# CR-2026-11-28 NPC 冗余数据模型清理（B1–B5）

| 项 | 内容 |
| --- | --- |
| 文档 ID | `CR-2026-11-28-npc-redundant-data-model-cleanup` |
| 逻辑域 | NPC / 共享 AI / Scheduling |
| 产物类型 | 变更记录 |
| 状态 | 已实施（B1–B5；B6 文档收口随本文件完成；2026-11-29 补记第 1 项闭环） |
| 日期 | 2026-11-28 |
| canonical 路径 | docs/cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md |
| 上游依据 | [NPC 冗余数据模型清理执行计划](../plans/2026-11-28-npc-redundant-data-model-cleanup-plan.md) |
| 关联审计 | [组件协作可解决问题清单](../reviews/audits/2026-11-28-resolvable-component-collaboration-problems.md) |
| 关联历史 | [CR-2026-11-24 AI 声明接口收口](CR-2026-11-24-ai-declaration-interface.md) |

## 1. 授权与范围

按执行计划 B0–B6 实施。B0 只冻结基线，不改源码；B1–B5 删除冗余模型；
B6 更新 README、计划状态与本 CR。范围限定在：

- `src/NSSLC/Npc/**`
- `src/NSSLC/Share/AI/System/AiAnchor.cs`
- `src/NSSLC/Share/AI/System/AiAnchorBindings.cs`
- `Test/Terraria.Components/Terraria.Npc.Ai/Program.cs`

未修改调度、Combat、Movement、网络投影或任何其他领域的生产代码。

## 2. 理由

NPC AI 的四层声明在 DAG 接管顺序后只剩一层有生产价值：

1. 行为目录：哪些行为存在、各读什么 —— 保留；
2. 顺序锚点：AI 在 InputApply 之后、MovementCommit 之前 —— DAG 的
   `NpcAiIntent Writes NpcBehaviorStateComponent` 与
   `NpcMovementIntent Reads NpcBehaviorStateComponent` 已经表达得更强；
3. 意图种类：只有一个 `SetBehaviorState` —— 常量；
4. 提交表：kind → `NpcBehaviorStateComponent` → `WithDecision` —— 恒等映射。

锚点投影者 `NpcAiOrdering` 已在 `c403e19` 删除，剩下的 `AiAnchor` 与
`EnsureConsistent` 没有生产调用者；提交表的唯一 kind 与唯一目标由类型本身即可表达。
继续保留它们会让后来者以为顺序、写目标或意图种类还有第二个真源。

## 3. 改动

### 3.1 B1 删除顺序锚点链

删除：

- `src/NSSLC/Share/AI/System/AiAnchor.cs`
- `src/NSSLC/Share/AI/System/AiAnchorBindings.cs`

修改：

- `NpcAiBehaviorDeclaration` 构造去掉 `after` / `before`，删除 `After`、`Before`、
  `CopyAnchors` 与正反重叠校验；
- `NpcAiCatalog.EnsureConsistent` 删除；
- `NpcAiDeclaration` 删除两条 `AiAnchor` 实参；
- 验证项目删除 `VerifyAnchorOrdering`。

### 3.2 B2 塌缩意图种类与提交表

删除：

- `src/NSSLC/Npc/Command/NpcAiIntentKind.cs`
- `src/NSSLC/Npc/System/NpcAiIntentCommitTable.cs`

修改：

- `NpcAiIntent` 删除 `Kind` 参数与属性；保留 `Phase`、`ActionPhase`、`StateSlot0`、
  `StateSlot1` 与既有取值校验；未定义 `phase` 现在抛 `nameof(phase)`；
- `NpcBehaviorStateSystem` 删除 `catalog` 构造参数、`EnsureComplete`、`EnsureDispatches`
  与查表分派，直接调用 `state.WithDecision(...)`；
- `GuideAiBehavior`、`SlimeAiBehavior`、`SlimeAiRules` 去掉 kind 实参；
- `NpcAiDeclaration` 删除每条声明的 `Emits` 数组；
- 验证项目删除 `VerifyCommitTable` 与不可分派 kind 反例。

### 3.3 B3 合并重复行为目录

- `NpcAiDeclaration.CreateCatalog()` 返回 `AiBehaviorCatalog<NpcAiIntent>`；
- `NpcAiRuntime` 的目录字段、构造参数与 `Catalog` 属性改用共享泛型目录；
- 删除 `src/NSSLC/Npc/System/NpcAiCatalog.cs`，`NpcAiBehaviorDeclaration` 一并删除；
- 验证项目改为 `AiBehaviorCatalog<NpcAiIntent>` / `AiBehaviorDeclaration<NpcAiIntent>`。

### 3.4 B4 删除手工计算分支

`NpcBehaviorStateSystem` 删除 `_manualRequirements`、`_manualCalculator`、第二个公开构造
与私有构造的双路径分支；只保留 `(world, ai, snapshots)` 一条构造路径。
该批次与 B2 同一文件，随 B2 一次提交。

### 3.5 B5 收口行为状态字段与枚举

- `NpcBehaviorStateComponent` 删除 `StateEnteredTick`、`LastDecisionTick`、
  `DecisionCooldown`；
- `WithDecision` 去掉 `tick` 与 `decisionCooldown` 参数，以及 `tick < LastDecisionTick` 守卫；
- `NpcBehaviorStateSystem` 与 `NpcCombatResultSystem` 的提交调用同步收窄；
- `NpcBehaviorPhase` 删除 `Investigate`、`Flee`、`ReturnHome`、`Stunned`，
  保留原数值 `Idle=0`、`Wander=1`、`Chase=3`、`Attack=4`。

### 3.6 2026-11-29 补记：删除无读者的 Combat 回执写

`NpcCombatResultSystem` 原先在 `Result.Applied` 时把 `Phase` 改成 `Attack`。该写位于 Commit 段，
晚于 `NpcMovementIntent`（Simulation 段），早于不读 `Phase` 的 `NetworkNpcProjection`，
且下一 tick 的 AI 会全量覆盖，因此没有任何观测者。改为纯排空后，`NpcBehaviorStateComponent`
只剩一个写者。详见[审查](../reviews/audits/2026-11-29-npc-unclosed-items-review.md)。

## 4. 差异统计

```text
17 files changed, 172 insertions(+), 952 deletions(-)（含 2026-11-29 的回归探针与 Combat 回执写删除）
```

其中删除的整文件：

- `src/NSSLC/Npc/System/NpcAiCatalog.cs`（258 行）
- `src/NSSLC/Npc/System/NpcAiIntentCommitTable.cs`（155 行）
- `src/NSSLC/Share/AI/System/AiAnchorBindings.cs`（154 行）
- `src/NSSLC/Share/AI/System/AiAnchor.cs`（27 行）
- `src/NSSLC/Npc/Command/NpcAiIntentKind.cs`（7 行）

## 5. 验证

### 5.1 构建

| 项目 | 结果 |
| --- | --- |
| `src/NSSLC/Terraria.Components.csproj` | exit 0，0 warning / 0 error |
| `src/NSSLC.Server/NSSLC.Server.csproj` | exit 0，0 error（21 个既有 warning 位于未改动文件） |
| `Test/Terraria.Components/Terraria.Npc.Ai` | exit 0，0 warning / 0 error |

### 5.2 验证项目

```text
dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-build --no-restore
PASS declaration-drives-inputs | declared=2 facts=4 unprojectable-rejected=True
PASS phase-is-not-on-the-wire | bytesCompared=26
PASS combat-result-drains-without-writing | drained=1 phaseBefore=Chase phaseAfter=Chase
PASS: Guide idle/wander/stop, Slime targeting/jump, AI intent, spatial movement and NPC wire projection.
```

```text
dotnet run --project Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj --no-build --no-restore
PASS: segments decide the order, the barrier runs once where the plan puts it, plans,
      coordination rules and the barrier role contract reject bad schedules.
```

```text
dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/Terraria.Scheduling.Layering.csproj --no-build --no-restore
PASS: levels follow the longest chain, waves are the parallel unit, conflicts, barrier placement
      and the wave-to-segment compilation are reported.
```

```text
dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --no-build --no-restore
PASS ordered-keys-are-47-defined-and-distinct | count=47 distinct=47
PASS compiled-baseline-is-frozen | waves=9 segments=9 barrierAfter=8 edges=60
PASS declaration-coverage-is-frozen | undeclared=WorldTick,NetworkNpcProjection,NetworkWorldProjection,CommunicationOutboundProjection entries=47
```

### 5.3 清理前后 A/B

同一工作区、同一 world、同一 segmented 模式，仅切换 `src/NSSLC/Npc` 与
`Share/AI/System/AiAnchor*` 的 HEAD 版本和清理后版本，其余文件保持不动：

| 指标 | 清理前（HEAD 版 NPC） | 清理后 |
| --- | --- | --- |
| `planVersion` | `plan:2739083728042944389` | `plan:2739083728042944389` |
| `graphHash` | `85670D6C...53ED9` | `85670D6C...53ED9` |
| `components` | 34 | 34 |
| `nodes` | 47 | 47 |
| `edges` | 46 | 46 |
| `barrierPosition` | 3 | 3 |
| `ecs.npc.spawned` | guide=4195,541 slime=4198,541 | 相同 |
| stderr | 0 字节 | 0 字节 |

结论：清理没有改变生产调度计划、组件目录、节点/边数量或 NPC 生成结果。

A/B 期间另一进程同时在改 Projectile 域（注册键重命名）。A/B 用的是同一份外部状态，
因此差值仍然只反映 NPC 侧改动；但这也意味着 `planVersion` / `graphHash` 在 A/B 之后
会随外部改动再次变化，见 §5.4 的最终启动数字。

### 5.4 真实启动（最终，A/B 之后）

segmented：

```text
ecs.npc.spawned guide=world-spawn:4195,541 slime=world-spawn+3tiles:4198,541
ecs.scheduling.roles mode=segmented writers=7 readers=4 barrierAfter=3 segments=4
ecs.scheduling.runtime_plan planVersion=plan:1059185819258966941
  ... barrierPosition=3 components=34 nodes=47 edges=46
ecs.server.ready listen=127.0.0.1:7777 world=8400x2400
stderr=0
```

compiled：

```text
ecs.scheduling.compiled mode=compiled nodes=47 edges=60 waves=9 segments=9 barrierAfter=8
  shifted=42/47 declaredReadWrite=43/47 coverage=91% unordered=0 control=28 orderConflicts=0 diagErrors=no
ecs.scheduling.adopted mode=compiled coverage=91% unordered=0; compiled plan is active.
ecs.scheduling.roles mode=compiled writers=7 readers=4 barrierAfter=8 segments=9
ecs.server.ready listen=127.0.0.1:7777 world=8400x2400
stderr=0
```

两种模式 stderr 均为 0 字节，均到达 `ecs.server.ready`，均产生 `ecs.npc.spawned`，
没有 `ecs.server.failed`。

## 6. 不变量

- Guide 的 Idle/Wander 周期、转向、跳跃条件与 Slime 的 Chase、跳跃计时、攻击性判定不变；
- 受击后 `NpcCombatResultSystem` 写入 `Attack` 的时机不变；
- `NpcBehaviorStateComponent` 仍是 NPC 行为状态的唯一权威组件；
- NPC 网络投影仍只读 `StateSlot0`、`StateSlot1`、`ActionPhase`，payload 长度与字段顺序不变；
- 注册键、段计划与屏障位置不变；
- 不新增组件、队列、系统或调度入口。

## 7. 与计划的偏差

| 计划 | 实际 | 原因 |
| --- | --- | --- |
| B4 单独提交 | 与 B2 合并 | 两个批次改同一个文件；分开提交会留下一个中间态 `NpcBehaviorStateSystem` 同时含旧分支与新提交 |
| B5 保留 `tick` 参数 | 一并删除 | `tick` 只服务于 `LastDecisionTick` 与 `StateEnteredTick`；字段删掉后参数没有读者 |
| B1 与 B2 串行 | 串行执行 | 两者都改 `NpcAiBehaviorDeclaration` 构造签名 |

## 8. 未闭合

2026-11-29 对三项逐项审查，结论见
[NPC 三项未闭合审查](../reviews/audits/2026-11-29-npc-unclosed-items-review.md)。

1. ~~**`NpcCombatResultSystem` 的写没有出现在 `DataFlow`**~~ → **已闭环（删除该写）**。
   实测表明补声明会把 `NpcMovementIntent` 从 `wave1[5]` 推到 `wave7[0]`，让 segmented 与
   compiled 两种模式分叉；而这个写在 Commit 段之后没有任何读者，下一 tick 的 AI 必然覆盖它。
   因此把 `NpcCombatResultSystem` 改为纯排空，组件回到单一写者，声明与实际一致。
2. **客户端表现未验收**：仓库没有客户端项目，服务端只能证明到 packet 产出为止。清理未改动
   payload 字段。关闭条件：真实客户端进入世界后 Guide/Slime 移动与动画与清理前一致，且不出现
   "卡在 Attack 相位"。
3. ~~**`NpcBehaviorStateComponent` 整体删除**~~ → **结论为保留**。四个字段全部有读者，
   写者只有一个；它是 AI 域的唯一读模型，不是冗余状态。设计文档对应行已同步更新。

## 9. 回滚

| 批次 | 回滚方式 | 数据影响 |
| --- | --- | --- |
| B1 | 恢复 `AiAnchor`、`AiAnchorBindings`、`After`/`Before` 与 `EnsureConsistent` | 无（锚点不落盘） |
| B2 | 恢复 `NpcAiIntentKind`、提交表与查表分派 | 无 |
| B3 | 恢复 `NpcAiCatalog` 与 `NpcAiBehaviorDeclaration` | 无 |
| B4 | 恢复手工计算构造与分支 | 无 |
| B5 | 恢复三个字段与四个枚举成员 | 无存档/网络字段引用 |

B5 是唯一改变组件构造签名的批次；若发现隐藏反射或序列化引用，只回滚 B5。

## 10. 史莱姆生命输入复核

2026-12-02 删除 `src/NSSLC/Npc/System/NpcAiLifeFact.cs`。从输入声明、实体快照到史莱姆跳跃规则，生命值都使用战斗域的只读 `LifeComponent`。合法组件的生命上限为正数。缺少组件时，采集器提供零上限的默认值，使绑定继续运行。实体上若挂有未初始化的生命组件，采集仍会抛出 `ArgumentOutOfRangeException`。

同一组逐 tick 行为断言在删除前后均通过。白天地表满血每帧累计 1，受伤或当前生命为 0 时累计 2，回满血恢复为 1。夜间满血累计 2，移除生命组件后累计 1。世界条件未知时，即使受伤也累计 1。替换后另验证了实体生命变化时，先前捕获的组件值仍包含原有的当前值、上限和下限。

```powershell
dotnet build Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-restore --nologo --verbosity minimal
dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-build --no-restore
```

替换后两条命令均退出 0。构建为 0 错误、5 个警告，警告均来自 `NSSLC.Network`。验证产物位于 `Build/bin/Terraria.Npc.Ai/Debug/net10.0/Terraria.Npc.Ai.dll`。回滚此项可以一起恢复被删类型及其在声明、采集、规则和验证中的用法。

## 11. NPC 系统目录逐文件复核

2026-12-02。删除生命模型后，`src/NSSLC/Npc/System` 有 11 个 C# 文件。本节的清理将其减至 7 个，其中 1 个按既有公开类型更名。第 12 节将余下的 7 个全部迁入共享 AI，并移除空目录。`NpcAiLifeFact.cs` 已计入第 10 节。

| 复核时的文件 | 处理 | 承接位置或保留依据 |
| --- | --- | --- |
| `NpcAiMovementFact.cs` | 删除 | 快照按值复制 `LocationComponent`、`VelocityComponent`、`GroundingComponent`。两个行为继续要求三项齐全。[输入声明](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiRuntime.cs) |
| `NpcAiSnapshotContributors.cs` | 删除 | 按维护者选择移除 `INpcAiSnapshotContributor`、工厂、四个内置实现及接收自定义贡献器列表的构造。按需采集和可投影类型清单共用一组固定读取操作。[快照采集](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiSnapshotProvider.cs) |
| `NpcAiDeclaration.cs` | 合并后删除 | 向导和史莱姆的声明移入 `NpcAiRuntime.CreateCatalog()`。运行时使用共享目录的注册与封存，建服期间仍拒绝无法采集的输入。[运行时](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiRuntime.cs) |
| `SlimeAiRules.cs` | 合并后删除 | 唯一生产调用方直接更新方向和三段跳跃计时，每次正常计算发出一条意图。初次绑定和停止后的方向均为 `1`，之后只有 `±1` 两个取值，已删初始化标志和零方向回退。[史莱姆行为](../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs) |
| `NpcAiRegistration.cs` | 更名为 `NpcAiRuntime.cs` | 保留行为注册、输入校验和实体绑定生命周期。删除重复持有的系统引用、默认快照转发、`AttachGuide` 和 `AttachSlime`，开服时的两只 NPC 直接以各自的 `AiComponent` 绑定。[运行时](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiRuntime.cs) · [开服绑定](../../src/NSSLC.Server/Program.cs#L157) |
| `GuideAiBehavior.cs` | 保留并简化 | 向导拥有四秒站立与行走切换、受阻转向与起跳状态。它直接读取速度和着地组件。缺位置也会触发绑定停止，恢复后从初始周期开始。[向导行为](../../src/NSSLC/Share/AI/AIBehavior/System/GuideAiBehavior.cs) |
| `SlimeAiBehavior.cs` | 保留并接收规则 | 每只史莱姆独立持有方向、跳跃计时并在停止时复位。实际位移由移动系统提交。[行为](../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs) · [移动分派](../../src/NSSLC/Share/AI/AIBehavior/NpcMovementIntentSystem.cs) |
| `NpcAiSnapshotProvider.cs` | 保留并接收采集 | 实现共享 `IAiSnapshotProvider`，按绑定声明采样。缺移动组件会停算。缺生命组件则给出默认生命值，史莱姆按普通节拍运行。[快照采集](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiSnapshotProvider.cs) |
| `NpcAiTargetFact.cs` | 保留观察值 | 共享最近实体查询先选中范围内存活、友方、带库存的目标，再判定隐身。快照区分无目标、选中隐身目标和选中可见目标。同一时刻快照还须保存 NPC 自己的位置。[目标值](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiTargetFact.cs) · [查询](../../src/NSSLC/Share/Entity/Query/NearestEntityQuery.cs) |
| `NpcAiWorldFact.cs` | 保留观察值 | 服务器组合当前昼夜与存档地表的像素高度。缺世界输入时，即使史莱姆已受伤也按普通节拍跳。雨标志的去留单列审核。[世界条件](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiWorldFact.cs) · [服务端取值](../../src/NSSLC.Server/Program.cs#L123) |
| `NpcBehaviorPhase.cs` | 保留枚举 | 向导站立、游走与史莱姆追击有实际生产者，移动分派读取 `Wander` 和 `Chase`。`Attack = 4` 的兼容性单列审核。[枚举](../../src/NSSLC/Share/AI/AIBehavior/System/NpcBehaviorPhase.cs) · [移动分派](../../src/NSSLC/Share/AI/AIBehavior/NpcMovementIntentSystem.cs) |

当前六种输入由四个现有组件和两个调用内观察值组成。`AiEntitySystem.Calculate` 把绑定要求的类型交给采集器。行为输出 `NpcAiIntent`，`NpcBehaviorStateSystem` 写回行为状态，再由移动系统读取。直接使用三个移动组件时，每次完整采集会调用三次 `AiSnapshot.With`，旧移动包装只需一次。每次 `With` 都复制快照字典，本轮未测量分配开销。[共享快照](../../src/NSSLC/Share/AI/System/AiSnapshot.cs) · [绑定计算](../../src/NSSLC/Share/AI/AiEntitySystem.cs) · [状态提交](../../src/NSSLC/Share/AI/AIBehavior/NpcBehaviorStateSystem.cs)

### 待维护者审核

| 项目 | 当前证据 | 裁决后的改法 |
| --- | --- | --- |
| `NpcAiWorldFact.SlimeRain` | 服务器固定传 `false`。测试传 `true` 时，白天地表满血史莱姆的跳跃计时每帧从加 1 变为加 2。 | 若放弃史莱姆雨规则，可同时删除字段、构造参数和行为条件。若要支持这项玩法，需要世界事件提供当前值。[服务端取值](../../src/NSSLC.Server/Program.cs#L127) · [计时规则](../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs) |
| `NpcBehaviorPhase.Attack = 4` | 仓内只剩网络投影测试显式构造该阶段。阶段不写入 NPC 网络包，但意图和行为状态构造器均用 `Enum.IsDefined` 校验。 | 若允许拒绝外部传入的数值 4，可删此成员，保留其他显式数值，并改用两个现存阶段验证网络包。史莱姆第三跳的 `ActionPhase = 4` 是独立字段。[意图校验](../../src/NSSLC/Share/AI/AIBehavior/Command/NpcAiIntent.cs) · [状态校验](../../src/NSSLC/Share/AI/AIBehavior/Component/NpcBehaviorStateComponent.cs) · [投影验证](../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs) |
| 邻接调用 `EntitySpawnCandidate.Ai` | 史莱姆原型通过 `WithAi<SlimeAiBehavior>()` 指定行为，刷怪表又指定一次。普通生成和延迟生成回放后都按刷怪表绑定，下一次行为计算会与实体组件核对类型。 | 建议确定原型为唯一来源后，删候选的 `Ai` 字段，两条路径都从已生成实体读取 `AiComponent`。若允许刷怪表覆盖原型，需明确不一致时实体上的行为类型如何更新。[实体定义](../../src/NSSLC.Server/Registration/NpcEntityDefinition.cs#L141) · [刷怪表](../../src/NSSLC.Server/Program.cs#L255) · [两条绑定路径](../../src/NSSLC/World/ComponentSystem/EntitySpawn/EntitySpawnSystem.cs#L182) |

### 验证与启动修复

- 在删除移动模型、贡献器和规则类前后，均以真实绑定验证了史莱姆夜间着地第 50、110、170 tick 三次起跳及对应的计时复位。向导分别缺少位置、速度或着地组件时停算，连续缺失只发一次停止意图，恢复后重新计时。向导运行全过程没有调用世界条件采集。[NPC AI 验证](../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs)
- 重构后还验证了按值采集、只取声明输入、重复要求同一世界输入只采一次，以及建服时拒绝声明 `ColliderComponent` 的行为。隐身与可见友方同时在场时，最近的隐身者仍被选中且不可追，效果过期后同一目标恢复可追。刷怪程序生成的 3 个 NPC 全部获得 AI 绑定和唯一网络槽位。[AI 验证](../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs) · [隐身验证](../../Test/Terraria.Components/Terraria.Attributes/Program.cs) · [刷怪验证](../../Test/Terraria.Components/Terraria.EntitySpawn/Program.cs)
- 首次实启在创建生产调度计划时抛出 `AiBehaviorSelectionComponent is not catalogued`。移动读集已经声明此组件，运行时目录缺项。将现有组件追加为目录 ID 41，`MovementIntent` 仍为 ID 18。`GoldenProbe` 对照全部声明读写类型与实际目录，修复前只报这一项并退出 1，修复后 `missing=[]` 并退出 0。[目录登记](../../src/NSSLC.Server/Registration/SchedulingRuntimeCatalog.cs) · [调度探针](../../Test/NSSLC.Server/Terraria.Server.GoldenProbe/Program.cs)

在仓库根目录，对下表各项目执行 `dotnet build <项目> --no-restore --nologo --verbosity minimal`。四个验证项目各执行 `dotnet run --project <项目> --no-build --no-restore`。产物均为 `Build/bin/<项目名>/Debug/net10.0/<项目名>.dll`。

| 项目路径 | 构建退出码 | 警告 / 错误 | 运行退出码 |
| --- | ---: | ---: | ---: |
| `Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj` | 0 | 5 / 0 | 0 |
| `Test/Terraria.Components/Terraria.Attributes/Terraria.Attributes.csproj` | 0 | 0 / 0 | 0 |
| `Test/Terraria.Components/Terraria.EntitySpawn/Terraria.EntitySpawn.csproj` | 0 | 0 / 0 | 0 |
| `Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj` | 0 | 0 / 0 | 0 |
| `src/NSSLC.Server/NSSLC.Server.csproj` | 0 | 0 / 0（最后一次增量） | 见实启记录 |

NPC AI 构建的 5 项警告来自 `NSSLC.Network`。首次编译服务器依赖时另有 19 项警告来自 `NSSLC.WorldGeneration`。

用 `src/World/科研.wld` 的临时副本运行 `Build/bin/NSSLC.Server/Debug/net10.0/NSSLC.Server.exe <副本>`，分别设置 `NSSLC_ECS_SCHEDULING=segmented` 和 `compiled`。两次都记录了 `ecs.npc.spawned`、`ecs.server.ready`，受控停止时 `lastTick` 分别为 86、87，进程均退出 0，stderr 均为 0 字节。请求 `compiled` 时生产代码算出读写声明覆盖率 43/50（86%），低于采纳门槛 90%，实际执行 `segmented`。本轮网络验证覆盖编码后的载荷，真实客户端画面仍待验收。本地日志在 `Build/Verification/npc-system-k7_2demf/`。[调度采纳条件](../../src/NSSLC.Server/Program.cs#L785)

## 12. 统一 AI 行为归属

2026-12-02。NPC 的 11 个行为源文件全部迁入 `src/NSSLC/Share/AI/AIBehavior/`，其中包括第 11 节余下的 7 个文件、意图、状态组件和两个提交系统。`src/NSSLC/Npc/` 只剩按实体句柄排空战斗回执的系统。[NPC 战斗回执](../../src/NSSLC/Npc/NpcCombatResultSystem.cs)

| 原位置 | 在 `Share/AI/AIBehavior/` 下的位置 | 文件数 |
| --- | --- | ---: |
| `Npc/System/`、`Npc/Command/`、`Npc/Component/` 及两个 NPC 主系统 | 同名职责目录，两个主系统放在根目录 | 11 |
| `Share/AI/System/` 与 `Share/AI/Component/` 中的行为基类、声明、选择键及适配器 | `System/`、`Component/` | 10 |
| `Share/AI/BasicFramework/Examples/` | `Examples/` | 17 |

向导和史莱姆各自在 `CreateMovementIntent` 中计算自己的速度与跳跃请求。两个方法直接返回已有的 `MovementIntent`。移动系统用原有 `BehaviorId` 选择方法，并在原调度节点提交请求。服务器原型和移动分派共用行为类上的身份常量。快照、状态和网络投影沿用现有类型，公开类型保留原命名空间，类型绑定与调度均沿用原程序集身份。[向导](../../src/NSSLC/Share/AI/AIBehavior/System/GuideAiBehavior.cs) · [史莱姆](../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs) · [移动提交](../../src/NSSLC/Share/AI/AIBehavior/NpcMovementIntentSystem.cs)

**验证。** 在仓库根目录执行 `dotnet msbuild src/NSSLC/Terraria.Components.csproj -nologo -getItem:Compile`。对照编译项和磁盘路径，38 个迁入文件各参与编译一次。4 个具体行为均在该目录中，含 2 个生产实现和 2 个示例。

13 个逐项移动断言在提取规则前后均通过，检查了速度方向回退、向导受阻跳速、史莱姆地面减速、三种跳跃动作，以及空中加速、反向减速和速度上限。现有验证另覆盖禁用归零与重启、夜间第 50/110/170 tick 起跳、最近目标隐身及网络包。示例通过共享绑定实际产生了 HTN 跳跃和 GOAP 攻击，停止 GOAP 绑定后返回同一请求的取消意图。[生产行为验证](../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs) · [示例验证](../../Test/Terraria.Components/Terraria.Npc.Ai/SharedApiUsage.cs)

构建、运行命令和项目路径同第 11 节。每个验证均先构建再运行，五个项目的 DLL 均在 `Build/bin/<项目名>/Debug/net10.0/`。

| 项目 | 构建退出码 | 警告 / 错误 | 运行退出码 |
| --- | ---: | ---: | ---: |
| `Terraria.Npc.Ai` | 0 | 5 / 0，来自 Network | 0 |
| `Terraria.Attributes` | 0 | 0 / 0 | 0 |
| `Terraria.EntitySpawn` | 0 | 0 / 0 | 0，刷出的 3 个 NPC 均取得绑定 |
| `Terraria.Server.GoldenProbe` | 0 | 19 / 0，来自 WorldGeneration | 0，调度目录无缺项 |
| `NSSLC.Server` | 0 | 0 / 0，最后一次增量 | 0，两次实启 |

使用临时世界副本按第 11 节命令启动服务器。两次均生成向导和史莱姆、进入就绪态，停止于 tick 90、91，stderr 均为 0 字节。指定 `compiled` 时覆盖率仍为 43/50（86%），低于 90% 采纳门槛，两次实际均运行 `segmented`。对照迁移前日志，生效计划的 `planVersion` 和 `graphHash` 完全相同。本次日志在 `Build/Verification/npc-ai-behavior-jzbrk2hl/`。客户端画面仍待实机验收。

回退本次归属调整时，按表将文件移回原位，把两个移动计算方法放回原移动系统，并将服务器原型和路由恢复为原身份字符串。回退范围从第 11 节结束时的工作树起算。
