# NPC 三项未闭合审查（CR-2026-11-28 §8）

| 项目 | 值 |
| --- | --- |
| 审查 ID | `AUDIT-2026-11-29-NPC-UNCLOSED-ITEMS` |
| 状态 | 第 1 项已闭环；第 2 项等待客户端；第 3 项结论为保留 |
| 日期 | 2026-11-29 |
| 范围 | `NpcCombatResultSystem` 的写、NPC 网络投影的客户端验收、`NpcBehaviorStateComponent` 的整体删除 |
| 上游 | [CR-2026-11-28 NPC 冗余数据模型清理](../../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md) §8 |
| 证据方式 | 源码检索 + GoldenProbe 复算 + compiled 模式真实启动的逐键位移 + 新增回归探针 |

## 1. 结论摘要

| 项 | 结论 | 依据 |
| --- | --- | --- |
| 1. `NpcCombatResultSystem` 写 `NpcBehaviorStateComponent` 未声明 | **已闭环：删除这个写** | 写发生在 Movement 之后、Projection 之前，且没有任何系统读 `Phase`；下一 tick 的 AI 会全量覆盖 |
| 2. 客户端表现未联调 | **无法在服务端闭环** | 仓库没有客户端项目；服务端协议字段未变，需真实客户端验收 |
| 3. `NpcBehaviorStateComponent` 整体删除 | **不删：它是 AI 域的唯一读模型** | 删除后 Movement 与网络投影都没有替代输入；四个字段全部有读者 |

## 2. 第 1 项：未声明的行为状态写

### 2.1 事实链

旧的 `NpcCombatResultSystem.Update` 对每条 `Result.Applied` 执行：

```csharp
state = state.WithDecision(NpcBehaviorPhase.Attack, state.ActionPhase);
```

它发生在 `Commit` 段（`CombatNpcResult`，段 2）。同一 tick 的顺序是：

```text
Simulation 段：NpcAiIntent(seg1[13]) → NpcMovementIntent(seg1[14])
Commit 段：    ... → CombatNpcResult(seg2[7]) → ...
Projection 段：NetworkNpcProjection(seg3[0]) ...
```

因此：

1. `NpcMovementIntent` 在写发生之前已经跑完，读不到这次 `Attack`；
2. `NetworkNpcProjection` 只读 `StateSlot0`、`StateSlot1`、`ActionPhase`，不读 `Phase`；
3. 下一 tick 的 `NpcBehaviorStateSystem` 对每个已绑定且启用的 NPC 无条件提交 AI 意图，
   Guide 与 Slime 都每 tick 发出一条 `NpcAiIntent`，把 `Phase` 覆盖回 `Chase`/`Idle`/`Wander`。

结论：这个 `Attack` 写从 Commit 段结束到本 tick 结束之间只是一个没人读的值，下一 tick 开始前必然消失。

### 2.2 补声明会怎样（实测）

临时把 `CombatNpcResult` 的 `Writes` 改成 `[NpcBehaviorStateComponent]`，用 GoldenProbe 与
compiled 模式真实启动复算：

| 指标 | 当前 | 补声明后 |
| --- | --- | --- |
| `edges` | 60 | 61 |
| `waves` | 9 | 9 |
| `segments` | 9 | 9 |
| `barrierAfter` | 8 | 8 |
| `shifted` | 42/47 | 41/47 |
| `NpcMovementIntent` 位置 | `wave1[5]`，shift=+4 | `wave7[0]`，shift=+22 |
| `CombatNpcResult` 位置 | `wave6[1]`，shift=+4 | `wave6[1]`，shift=+3 |

关键变化：新的数据边 `CombatNpcResult → NpcMovementIntent` 会把 Movement 从第 1 波推到第 7 波，
即 **NPC 移动从"Combat 结果之前"变成"Combat 结果之后"**。segmented 模式仍按原段序运行，
compiled 模式会采用新顺序，两种模式从此分叉。这不是元数据修正，是行为变化。

### 2.3 选项与判定

| 选项 | 做法 | 判定 |
| --- | --- | --- |
| A. 补 `Writes` 声明 | 接受 Movement 后移 | 拒绝：写没有读者，却要为它改变调度；两种模式分叉 |
| B. 拆成跨 tick 反馈组件 | 新增 `NpcAttackFeedbackComponent`，Combat 写、Movement 下一 tick 读 | 可行但多一个组件；当前没有观测者，先不做 |
| C. 删除这个写 | `NpcCombatResultSystem` 只排空结果 | **采用**：行为无变化，未声明写消失，组件回到单一写者 |
| D. 保持未声明 | 记录为例外 | 拒绝：DAG 的单一真源出现无解释例外 |

### 2.4 已实施

`src/NSSLC/Npc/NpcCombatResultSystem.cs` 改为纯排空：

```csharp
World.Query(
    in _query,
    (ArchEntity entity) =>
    {
      _ = CombatResultDrain.Drain(resultQueue, _handles, entity);
    });
```

- 不再把 `ref NpcBehaviorStateComponent state` 取出，也不写它；
- `NpcBehaviorStateComponent` 现在只有 `NpcBehaviorStateSystem` 一个写者；
- `EcsServerRegistrationOrder.DataFlow[CombatNpcResult]` 保持 `([CombatDamageResultQueueComponent], [])`，
  现在的声明与实际一致；
- 新增回归探针 `combat-result-drains-without-writing`：发布一条 Applied 结果，断言队列被排空且
  `Phase`、`ActionPhase`、`StateSlot0`、`StateSlot1` 全部不变。

## 3. 第 2 项：客户端表现

### 3.1 仓库现状

`src/` 下只有 `NSSLC`、`NSSLC.Infrastructure`、`NSSLC.Network`、`NSSLC.Server`、`World`，
没有客户端项目。服务端能证明的边界到 `NpcNetworkProjectionSystem` 产出 packet 为止。

### 3.2 服务端已固定的协议事实

`Terraria.Npc.Ai` 的 `VerifyNpcNetworkProjection` 断言：

- payload 长度 27；
- X/Y 坐标来自 `LocationComponent`；
- `(flags1 & 0x3c) == 0`，即 ECS 行为状态不泄漏进原生 AI 槽；
- 初始槽快照位、shimmer 位、ECS 权威模拟位正确；
- Slime 的 `StateSlot1` 与 `ActionPhase` 进入原生 `ai[]` 槽。

本轮清理删掉的是 `StateEnteredTick`、`LastDecisionTick`、`DecisionCooldown` 与四个空枚举成员，
这些字段从未进入 payload。因此**服务端协议没有变化**。

新增断言 `phase-is-not-on-the-wire` 把这一点钉死：同一份 `StateSlot0`/`StateSlot1`/`ActionPhase`
在 `Wander` 与 `Attack` 两种相位下编码，逐字节比较 26 个字节（跳过 `flags2` 的首帧标志位），
必须完全相同。它证明**相位不上线**，因此客户端不可能依赖它，也就不存在"删掉 Attack 写导致
客户端卡动画"的路径。真实客户端的观感仍需要外部验收，见 §3.3。

### 3.3 客户端验收清单

关闭条件（需真实客户端）：

1. 进入世界后 Guide 出现在出生点，Slime 在右侧 3 格；
2. Guide 的 Idle ↔ Wander 切换与转向和清理前一致；
3. Slime 朝玩家移动、落地跳跃、攻击性判定与清理前一致；
4. 受击/攻击时客户端动画不出现"卡在 Attack"或"不恢复行走"；
5. 网络同步没有位置抖动、瞬移或方向翻转；
6. 连续运行至少 60 秒，客户端与服务端无 desync 日志。

第 4 条尤其重要：服务端已确认 `Attack` 相位从不跨 tick 存在，客户端不应依赖它。

## 4. 第 3 项：`NpcBehaviorStateComponent` 整体删除

### 4.1 字段与读者

| 字段 | 写者 | 读者 | 是否可删 |
| --- | --- | --- | --- |
| `Phase` | `NpcBehaviorStateSystem` | `NpcMovementIntentSystem` | 否，Movement 用它取已选行为内部的进度（2026-12-01 起身份改读 `BehaviorId`，Phase 不再区分 Guide/Slime） |
| `ActionPhase` | `NpcBehaviorStateSystem` | `NpcMovementIntentSystem`、`NpcNetworkProjectionSystem` | 否，跳跃/攻击节拍与原生 `ai[]` 槽 |
| `StateSlot0` | `NpcBehaviorStateSystem` | `NpcMovementIntentSystem`、`NpcNetworkProjectionSystem` | 否，方向 |
| `StateSlot1` | `NpcBehaviorStateSystem` | `NpcNetworkProjectionSystem` | 否，Slime 跳跃计时器 |

写者数量：**1**（`NpcBehaviorStateSystem`）。第 1 项闭环后，`NpcCombatResultSystem` 不再写它。

2026-12-01 补记：`AI 禁用` 时该组件被 `NpcBehaviorStateSystem` 写成默认值并逐 tick 维持，
因此禁用期间它不再携带禁用前的相位或槽位 → [CR](../../cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md)。

### 4.2 为什么不能整体删除

- `NpcMovementIntentSystem` 在 AI 系统之后、同一 tick 内需要读 AI 的输出；没有这个组件，
  它只能去问 AI 运行时，等于把 Movement 耦合到 AI 内部；
- `NpcNetworkProjectionSystem` 在屏障之后运行，需要同一份输出；它属于 `NSSLC.Network`，
  不应依赖 NPC AI 运行时；
- Guide 与 Slime 的行为内部状态（`_walking`、`_jumpTimer`）不导出，删除组件后没有替代来源；
- 若改成"每 tick 请求组件"，数据形状与现在完全相同，只是换个存储类别，不构成删除。

### 4.3 结论

保留。它是 NPC AI 域的**唯一读模型**，不是冗余状态。设计文档
[Scheduling 组件协作子 DAG 与运行时读写端口设计](../../architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md)
第 363 行把它标为"候选状态"的判断已过时；本审查已把该行更新为"保留"。

如果未来要删除，前置条件是下列之一：

1. `NpcMovementIntentSystem` 并入 `NpcBehaviorStateSystem`，Movement 不再跨系统读；
2. `NpcNetworkProjectionSystem` 拿到一个不依赖 AI 运行时的独立投影源；
3. Guide/Slime 的行为状态改为组件，且网络投影只读那些组件。

三者都不在本轮范围。

## 5. 验证证据

```text
dotnet build src/NSSLC/Terraria.Components.csproj --nologo --verbosity minimal
  0 warning / 0 error

dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai --no-build --no-restore
  PASS declaration-drives-inputs | declared=2 facts=4 unprojectable-rejected=True
  PASS phase-is-not-on-the-wire | bytesCompared=26
  PASS combat-result-drains-without-writing | drained=1 phaseBefore=Chase phaseAfter=Chase
  PASS: Guide idle/wander/stop, Slime targeting/jump, AI intent, spatial movement and NPC wire projection.

dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe --no-build --no-restore
  PASS ordered-keys-are-47-defined-and-distinct | count=47 distinct=47
  PASS compiled-baseline-is-frozen | waves=9 segments=9 barrierAfter=8 edges=60
```

compiled 模式真实启动（删除写之后）：

```text
ecs.scheduling.compiled mode=compiled nodes=47 edges=60 waves=9 segments=9 barrierAfter=8
  shifted=42/47 declaredReadWrite=43/47 coverage=91% unordered=0
ecs.scheduling.adopted mode=compiled coverage=91% unordered=0; compiled plan is active.
ecs.server.ready listen=127.0.0.1:7777 world=8400x2400
stderr=0
```

与删除写之前完全一致，证明第 1 项的修复没有改变调度计划。

## 6. 仍未闭合

- 第 2 项客户端验收：需要真实客户端，服务端无法替代；
- `NpcBehaviorStateComponent` 若未来满足 §4.3 三个前置条件之一，再另立删除计划。
