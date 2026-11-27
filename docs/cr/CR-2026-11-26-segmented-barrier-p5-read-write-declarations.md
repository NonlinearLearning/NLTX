# CR-2026-11-26 读写声明补全（P5-2）

**文档 ID**：CR-2026-11-26-segmented-barrier-p5-read-write-declarations
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-11-26
**上游**：[计划 §10 P5](../plans/2026-11-26-segmented-barrier-and-layering-execution-plan.md)、
[CR-2026-11-26-segmented-barrier-p1-p7](CR-2026-11-26-segmented-barrier-p1-p7.md)

## 1. 为什么需要这一批

分层调度要「边」，边要「数据」。补全之前 48 个注册里只有 5 个声明过读写，推导出的边只有 4 条，
分层把 46 个系统压进同一层——屏障位随之失去意义，compiled 模式只能校验不能执行。
补全的目标不是把覆盖率刷到 90%，而是让每条边都对应一处真实的同 tick 数据流。

## 2. 语义口径（填表前先定，否则填出来的是一张假表）

| 字段 | 含义 | 不算 |
| --- | --- | --- |
| Reads | 本 tick 内由更早系统刚写、且本系统必须读到新值的组件 | 跨 tick 读旧值、只读但不依赖顺序 |
| Writes | 本 tick 内产出、供更晚系统消费的组件 | 只写给自己看的内部状态、每 tick 自增的计时器 |

这两条沿用 `EcsServerSystemRegistration` 的既有注释，本批没有改动语义，只把声明从调用点搬到一张表。

## 3. 单一真源

声明搬进 `EcsServerRegistrationOrder.DataFlow` 之后，注册调用点上原有的 7 处内联 `reads:` / `writes:`
全部删除，`ValidateDataFlow` 在启动时拒绝任何残留的内联声明。

**为什么不留两处**：两处并存时，一旦不一致，「哪个生效」只能靠记忆回答。实测中已经出现三处不一致
（`PlayerInputApply`、`NpcAiIntent`、`SpatialSimulation`），其中两处是表错、一处是内联错。两处都写，
就必然有一处是错的。

## 4. 主要数据链

队列是这一层最主要的数据流，生产者与消费者必须成对出现：

```text
收包 Preparation ──> PlayerInputRequestQueue ──> PlayerInputApply
                                                      │
                                                      v
                                            MovementIntentRequestQueue
                                                      ^
                                              NpcAiIntent
                                                      │
                                                      v
                                            MovementIntentApply ──> MovementIntent
                                                                          │
GravityTick ──> GravityState ─────────────────────────────────────────────┤
                                                                          v
                                                          SpatialSimulation
                                                          ├─> Location / Velocity
                                                          └─> TileContactQueue
                                                                    │
                                                                    v
                                                    CombatProjectileTileResolution
```

战斗链：

```text
CombatPhysicsContactCapture ──> PhysicsContactQueue ──> CombatProjectileDamageRequest
                                                              │
                                                              v
                                                   CombatAttackIntentQueue
                                                              │
                                                              v
                                              CombatAttackRequest ──> CombatDamageRequestQueue
                                                                              │
                                                                              v
                                                            CombatDamageRequest ──> CombatDamageResultQueue
                                                                                          │
                          ┌───────────────────────────────────────────────────────────────┤
                          v                        v                                      v
              CombatProjectileDamageResult  CombatNpcResult                   CombatPlayerResult
```

## 5. 实测

```text
mode=compiled nodes=48 edges=66 waves=11 segments=11 barrierAfter=10
shifted=42/48 declaredReadWrite=44/48 coverage=92%
unordered=0 control=32 orderConflicts=0 sameLayer=0 diagErrors=no
undeclared=[WorldTick NetworkNpcProjection NetworkWorldProjection CommunicationOutboundProjection]
```

| 指标 | 值 | 含义 |
| --- | --- | --- |
| edges | 66 | 30 条数据边 + 32 条屏障控制边 + 4 条既有边 |
| unordered | 0 | 没有「有人写、有人读、却没有边」的缺口 |
| orderConflicts | 0 | 没有边与注册书写序反向 |
| sameLayer | 0 | 没有「同层却读写相交」的并行冲突 |
| coverage | 92% | 44/48；剩下 4 个确实没有组件级读写 |
| shifted | 42/48 | D-7 判定：位移不为 0，不触发止损 |

## 6. 4 个未声明的键

| 键 | 为什么没有声明 |
| --- | --- |
| WorldTick | 世界时钟与液体推进不读写任何 ECS 组件 |
| NetworkNpcProjection | 只写 outbound 意图，不写组件 |
| NetworkWorldProjection | 同上 |
| CommunicationOutboundProjection | 同上 |

它们不是漏写。把它们硬塞一个组件类型只会造出一条假边，而假边会让层序失真——比留空更糟。

## 7. 未闭合

- 声明仍是手工维护：系统改了读写集，表不会自动跟着改。关闭条件：由系统自己声明 Reads/Writes
  （`ISystem` 上的元数据），组合根只做汇总。
- 三个投影的 outbound 意图没有组件级表达，只能靠屏障控制边约束位置。
