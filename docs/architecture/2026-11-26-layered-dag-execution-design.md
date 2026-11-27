# 分层 DAG 执行模型设计：层级分组 + 单屏障

- 状态：草案（设计）
- 日期：2026-11-26
- 范围：`src/NSSLC/Share/Entity/System/`（`EcsServer`、`EcsServerSystemRegistration`）、
  `src/NSSLC.Server/`（注册与组合根）、验证项目
- 前置：[CR-2026-11-26-dag-removal](../cr/CR-2026-11-26-dag-removal.md)（图调度已移除，四阶段仍在）
- 相关：[ECS 领域与基础设施架构边界](../../Context/架构约束/ECS领域与基础设施架构边界.md)、
  [CR-2026-11-26-ecs-dag-executor-move](../cr/CR-2026-11-26-ecs-dag-executor-move.md)

## 1. 要解决的问题

当前一个 tick 的执行顺序由两句话决定：四阶段枚举决定大顺序，阶段内按注册声明序执行。
本设计把这两句替换成一句：

> **顺序由依赖边的层级决定；层内并行，层间等齐；整个 tick 只有一次结构变更播放。**

约束前提（必须同时成立）：

- **R-1 不跨 tick**：任何依赖都必须在**同一 tick 内**满足，不允许把未满足的前置推给下一 tick。
- **R-2 层间必等齐**：系统必须等它的**全部**前置完成，而那意味着等它所在层的**全部前置层**完成。
- **R-3 单一播放点**：结构变更（创建/销毁/增删组件）在整个 tick 只有一次落地时刻。

## 2. 术语

| 术语 | 定义 |
| --- | --- |
| Node | 一个已注册系统，身份为 `ComponentSystemType` |
| Edge | 有向约束 `A → B`：A 必须在 B 之前完成 |
| Level | 节点层级，`level(n) = 1 + max(level(pred))`，无前置为 0 |
| Wave | 同一层的全部节点；层内节点之间**没有声明依赖** |
| Barrier | 唯一一次 `EcsServerCommandBuffer.Playback(World)` |

## 3. 分层算法

### 3.1 公式

```
level(n) = 0                                  若 preds(n) 为空
level(n) = 1 + max( level(p) for p in preds(n) )   否则
```

### 3.2 算法（Kahn + 层级传播）

```text
输入：nodes（含声明序索引）、edges
输出：level[]、waves（按 level 升序）、diagnostics

for n in nodes: level[n] = 0; indeg[n] = |preds(n)|
queue = { n : indeg[n] == 0 }
resolved = []

while queue 非空:
    n = queue.pop()
    resolved.add(n)
    for s in succ(n):
        level[s] = max(level[s], level[n] + 1)      // ← 关键：取最深前置
        indeg[s] -= 1
        if indeg[s] == 0: queue.push(s)

if resolved.length != nodes.length:
    emit Cycle(resolved 之外的节点)
```

复杂度 `O(V + E)`，48 个节点、25 条边在启动时跑一遍，可忽略。

### 3.3 用户给出的例子

约束：`A→B`、`B→G`、`G→H`、`G→F`、`B→H`

```text
        A
        │
        B
        │
        G
       ╱ ╲
      H   F
```

| 节点 | 前置 | level | 计算 |
| --- | --- | --- | --- |
| A | — | 0 | 无前置 |
| B | A | 1 | 0 + 1 |
| G | B | 2 | 1 + 1 |
| H | B, G | **3** | 1 + max(1, 2) |
| F | G | 3 | 2 + 1 |

| Wave | 节点 | 并行度 |
| --- | --- | --- |
| L0 | A | 1 |
| L1 | B | 1 |
| L2 | G | 1 |
| L3 | **F, H** | **2** |

**H 在 L3 而不在 L2**：它有 B、G 两个前置，必须等最深的那个（G），这正是 R-2。

若加入分支 `B→J→H`：

| Wave | 节点 | 并行度 |
| --- | --- | --- |
| L0 | A | 1 |
| L1 | B | 1 |
| L2 | **G, J** | **2** |
| L3 | **F, H** | **2** |

关键路径 `A→B→G→H` 长度 4 → **无论多少核，最少 4 波**。

### 3.4 并行上限（先算再决定值不值得并行）

```
波次数 = 关键路径节点数
最大并行度 = max(每层节点数)
理论加速上限 = 节点数 / 波次数
```

上例 6 节点 / 4 波 = 1.5x；只有 H、F 两节点（5 节点 / 4 波 = 1.25x）。

## 4. 执行模型

### 4.1 波前循环

```csharp
foreach (Wave wave in _waves)                 // 按 level 升序
{
    // 层内：声明依赖为空，可并行（前提见 §4.2）
    foreach (ComponentSystemType key in wave.Keys)
    {
        ISystem<EcsServerTickContext> system = _systems[key];
        system.BeforeUpdate(in context);
        system.Update(in context);
        system.AfterUpdate(in context);
    }
    WaitAll(wave);                            // 层间等齐 —— R-2
}
```

**降级路径**：层内串行执行时，本模型与"一条全序"完全等价，行为不变。并行是可选加速，不是模型前提。

### 4.2 层内并行成立的前提

分层只保证**已声明的边**。层内两个节点无声明依赖，不代表它们不冲突：

```text
G 读 Health 写 DamageQueue
J 读 Health 写 DamageQueue      ← 会被分到同一层
```

因此并行前必须满足：

1. **冲突完备性**：任意两个节点的读写集合相交，则两者之间必须存在一条边（否则必须补边或改层）。
2. **队列并发安全**：`*QueueComponent` 现为无锁 `List<T>`，层内并行前必须分区或加锁。
3. **确定性**：层内写入集合不相交时结果可复现；相交时结果依赖线程调度。

## 5. 屏障

### 5.1 定义

Barrier 不是概念、不是阶段、不是枚举值，而是**唯一一次函数调用**：

```csharp
commands.Playback(World);
```

### 5.2 为什么必须有

| 事实 | 证据 |
| --- | --- |
| `Create(...)` 返回 `Id = -1` 的占位实体，真实实体要等播放才分配 | `EcsServerCommandBuffer.cs:111-119` |
| 未播放即 `Dispose`，走 `RunDiscardCallbacks`，登记全部丢弃 | `EcsServerCommandBuffer.cs:239-242` |
| 播放后再写抛 `has already been played back` | `EcsServerCommandBuffer.cs:248-258` |
| Arch 的 `World` 不允许在查询迭代期间改 archetype | Arch 使用约束 |

所以：**没有这次调用，本 tick 的结构变更全部作废。**

### 5.3 位置推导（不是拍脑袋）

屏障必须排在**最后一个结构写者**之后。当前写者：

| 系统 | 写什么 |
| --- | --- |
| `ProjectileLifecycleSystem` | `SpawnDeferred(commands)` |
| `EntitySpawnSystem` | `RegisterAfterPlayback` |
| `BuffApplyRequestSystem` | `commands.Remove<T>` |
| `StatusEffectBehaviorSystem` | `commands.Remove<T>` |
| `NpcNetworkIdentitySystem` | `commands.Add(entity, identity)` |
| `ProjectileTerminationCommitSystem` | `commands.Destroy` |

屏障层 `k` = 写者所在的最大 level。

### 5.4 两条启动断言

```text
A1  每个结构写者的 level  ≤ k
A2  每个新实体读者的 level ≥ k + 1
```

违反任一条 → 启动即失败，不进入第一 tick。

### 5.5 屏障之后仍写结构的后果

现有缓冲已保护：抛 `has already been played back`。A1 的作用是把这个问题从**运行时崩溃**提前到**启动失败**。

## 6. 与现状的差异

| 项 | 现状（四阶段） | 本设计 |
| --- | --- | --- |
| 顺序来源 | 阶段枚举 + 注册声明序 | 依赖边 + 层级 |
| 顺序校验 | 无 | 环、声明序冲突、屏障断言 |
| 并行 | 无 | 层内可并行（可选） |
| 屏障 | 挂在 `Phase == Commit` | 挂在层级 `k` |
| 阶段计时 | `double[4]` + 4 属性 | 按层或按系统（`TimedSystem` 已按系统） |
| 禁止性约束（"Projection 不回写"） | 由阶段身份承载 | **降级为文档 + review** |
| 旧值读取的可见性 | 阶段边界显式声明 | 由层级位置隐含（A 在 C 之前 ⇒ A 读旧值） |

### 6.1 明确的行为变化

1. 执行顺序 = 层级顺序，不再是"阶段序 + 声明序"的拼接。若两者不一致，以层级为准。
2. 层内顺序**仍然是声明序**（2026-11-26 修正，见计划 D-4）。本文原写"层内并行开启后顺序不再固定"，
   与实现矛盾：`DagLayering` 用 `PriorityQueue(index, index)` 破平、按下标填桶，层内顺序恒为声明序。
   只要不开段内并行，层内顺序就必须是可复现的；开了并行才谈"不再固定"，而那需要 §9 P5 的四条判据。
3. 屏障位置从"Commit 之后"变为"最大写者层之后"，若两者不同则可见性时点改变。

## 7. 删除与保留清单

### 7.1 删除

| 项 | 位置 | 规模 |
| --- | --- | --- |
| `EcsServerPhase` | `Share/Entity/System/EcsServerPhase.cs` | 19 行 |
| `PhaseGroup` | `EcsServer.cs:579-605` | 27 行 |
| `_lastPhaseMilliseconds[4]` + 4 个属性 | `EcsServer.cs:224-233` | 10 行 |
| `EcsServerSystemRegistration.Phase` | 构造参数与属性 | 5 行 |
| `EcsCoordinationRule.RequiresPhase` | `EcsCoordinationRule.cs` | 8 行 |
| 注册点的阶段实参 | `Program.cs` 33 处 + 两个 Registration 类 | 33 行 |

### 7.2 保留

| 项 | 理由 |
| --- | --- |
| `ComponentSystemType` | 系统身份，48 个成员 |
| `EcsServerSystemRegistration.Key/Reads/Writes/Reason` | 分层输入 |
| `EcsServerCommandBuffer` | 结构变更的唯一通道 |
| `EcsDagExecutor` | 层内顺序执行（可扩展为并行） |

## 8. 已知阻塞

| 阻塞 | 影响 | 处理 |
| --- | --- | --- |
| `Reads/Writes` 仅覆盖 5/48 | 层级只能靠手写边推，等于没解决 | **必须先补声明** |
| Arch 无系统级并行 | `ParallelQuery` 文档明写 "NOT thread-safe! Do not call from anything but the main thread" | 先按层内串行落地，并行留作后续 |
| `*QueueComponent` 无锁 | 层内并行会损坏 `List<T>` | 并行前加锁或分区 |
| `NpcNetworkIdentitySystem` 依赖"播放晚于创建" | 播放点变化会影响槽位绑定 | 迁移前单独核实 |

## 9. 迁移批次

| 批次 | 内容 | 验证 |
| --- | --- | --- |
| P0 | 静态分层器：读现有 25 条边 + 声明序，输出层级表、关键路径、声明序冲突清单 | 不改变运行时；报告与手算一致 |
| P1 | 补 48 个系统的 `Reads/Writes` | 覆盖率 48/48；分层器输出与 P0 一致或差异可解释 |
| P2 | `EcsServer` 接入层级顺序，与阶段并存（开关切换） | 两模式产出的执行序列逐项相同 |
| P3 | 删除阶段与 `PhaseGroup` | 全量验证项目通过 |
| P4 | 屏障位置改为层级 `k` + 两条断言 | 启动断言通过；`NpcNetworkIdentity` 行为不变 |
| P5 | （可选）层内并行 | 层内冲突为空；确定性重跑一致 |

## 10. 诊断清单

| 码 | 触发 | 严重度 |
| --- | --- | --- |
| `Cycle` | 边含环 | Error |
| `SelfEdge` | `A→A` | Error |
| `UnknownNode` | 边端点未注册 | Error |
| `DuplicateKey` | 同一键注册两次 | Error |
| `DeclaredOrderConflict` | 边的 `From` 在声明序中位于 `To` 之后 | Warning |
| `IsolatedNode` | 无任何边 | Info |
| `BarrierViolation` | 结构写者在屏障后，或新实体读者在屏障前 | Error |
| `LevelWidth` | 每层节点数、关键路径、理论加速比 | Info |

## 11. 未闭合

- 层内并行需要 Arch 的系统级并发支持，当前无；
- 禁止性约束（`Projection` 不回写权威组件）在本模型中无承载；
- 22 个队列组件的并发安全未处理；
- `Reads/Writes` 覆盖率 5/48，P1 完成前不能进入 P2。

## 12. 回滚

各批次独立可回退：P0、P1 是纯增量（分层器 + 声明字段），删除即回到现状；
P2 有开关；P3 之后回滚需恢复 `EcsServerPhase.cs` 与 `PhaseGroup`，本文 §7.1 已列全清单。
