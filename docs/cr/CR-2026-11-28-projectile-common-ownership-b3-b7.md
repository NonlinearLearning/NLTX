# CR-2026-11-28 Projectile 通用 owner 接管（B3–B7）

**文档 ID**：CR-2026-11-28-projectile-common-ownership-b3-b7
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-11-28
**上游**：[执行计划](../plans/2026-11-28-projectile-common-ownership-migration-execution-plan.md)、
[B0–B2 CR](CR-2026-11-28-projectile-common-ownership-b0-b2.md)、
[组件协作问题清单](../reviews/audits/2026-11-28-component-collaboration-problem-list.md)

## 1. 一句话

接触响应、回执结算、寿命推进与实体销毁不再由 Projectile 系统解释：它们分别落在
`Share/Physics/Interaction` 的三个共享系统与 `Share/Entity` 的生命周期 owner 上，
Projectile 目录只剩内容定义与一次内容 id 翻译。

## 2. 改了什么

| 批次 | 落点 | 变化 |
| --- | --- | --- |
| B3 | `Share/Physics/Interaction/Component/` | 新增 `PhysicsInteractionPolicyComponent`（是否参与瓦片接触 / owner 排除 / 攻击引用 / 归因）、`PhysicsBouncePolicyComponent`、`PhysicsContactImmunityStateComponent` |
| B3 | `Share/Physics/Interaction/PhysicsTileResponseSystem.cs` | 新增：瓦片接触 → 反弹或终止请求；BeforeBounce / AfterBounce 语义原样保留 |
| B3 | `Share/Physics/Interaction/PhysicsEntityResponseSystem.cs` | 新增：实体接触 → 端点判定、owner 排除、免疫预检 → `CombatAttackIntent` |
| B3 | `Share/Physics/Interaction/System/PhysicsTileReflection.cs` | 新增：反射公式独立入口，验证可直接断言方向 |
| B3 | `src/NSSLC/Projectile/` | 删除 `ProjectileTileResolutionSystem`、`ProjectileDamageRequestSystem` 及其结果/策略/碰撞策略/攻击引用类型 |
| B4 | `Share/Physics/Interaction/Component/InteractionBudgetComponent.cs` | 新增：按 `(target, requestId)` 记账的交互预算账本 |
| B4 | `Share/Physics/Interaction/PhysicsContactReceiptSystem.cs` | 新增：回执结算（确认 / 回滚 / Unknown）、免疫窗口记录、预算耗尽终止请求 |
| B4 | `src/NSSLC/Projectile/` | 删除 `ProjectileHitResolutionSystem`、`ProjectileDamageResultSystem`、`ProjectilePenetrationStateComponent`、`ProjectileHitImmunityStateComponent` |
| B5 | `Share/Entity/` | 新增 `LifetimeStateComponent`、`EntityLifecycleStateComponent`、`EntityTerminationReason(+Priority)`、`EntityTerminationQueue(Component)`、`EntityTerminationJournal`、`EntityLifecycleOwner`、`EntityTerminationCommitSystem`、`EntityLifetimeTickSystem` |
| B5 | `src/NSSLC/Projectile/` | 删除 `ProjectileLifecycleSystem`、`ProjectileLifetimeTickSystem`、`ProjectileTerminationCommitSystem` 及其队列/请求/历史/原因/状态/结果与两个生命周期组件 |
| B3–B5 | `NSSLC.Server/Registration/CombatSystemRegistration.cs`、`Program.cs` | 8 个注册键改为指向共享系统；宿主构造 `EntityLifecycleOwner` 与三个 Physics 系统 |
| B3–B5 | `EcsServerRegistrationOrder.DataFlow`、`SchedulingRuntimeCatalog` | `ProjectileTerminationQueueComponent` → `EntityTerminationQueueComponent`；新增 `LifetimeStateComponent`、`EntityLifecycleStateComponent`、`InteractionBudgetComponent` 目录项 |

注册键一个都没改名：8 个带 `Projectile` 字样的键保留原位，重命名归 B6。

## 3. 判据与证据

| 判据 | 结果 | 证据 |
| --- | --- | --- |
| 瓦片反弹方向与扣费顺序 | 成立 | `tile-bounce-reflects`、`tile-bounce-consumes-bounce-count`、`after-bounce-reflects-then-exhausts`、`tile-reflection-formula` |
| 预算不足即终止、无策略实体旁路 | 成立 | `tile-budget-exhausted-terminates`、`tile-without-policy-is-bypassed` |
| owner 排除与目标筛选 | 成立 | `entity-owner-excluded`、`entity-dead-target-rejected`、`entity-contact-admitted` |
| 命中预扣与自免疫窗口 | 成立 | `entity-contact-prededucts-budget`、`entity-self-immunity-window-blocks` |
| 回执按请求身份结算 | 成立 | `receipt-confirms-prededuction`、`duplicate-receipt-is-unknown`、`preview-then-rollback`、`rollback-of-unknown-is-unknown` |
| 预算耗尽只排队终止 | 成立 | `receipt-exhaustion-queues-termination` |
| 终止去重 + 原因优先级 + 句柄历史 | 成立 | `termination-deduplicated-and-prioritised`、`repeat-termination-is-already-terminated`、`never-registered-handle-is-stale` |
| 寿命到期走同一销毁路径 | 成立 | `lifetime-assembled-from-content`、`lifetime-not-expired-yet`、`lifetime-expiry-queued`、`lifetime-expiry-committed` |
| Projectile 目录无 `*System.cs` | 成立 | 目录文件清单只剩 section、编目、组合与一个 emission processor |
| 全量验证 | 成立 | 21 个验证项目全部 exit=0（新增 `Terraria.Physics.Interaction`，20 项断言；`Terraria.Projectile` 增至 28 项） |

## 4. 副作用登记（高风险项）

- **读取**：瓦片/实体接触事实队列、`CombatDamageResult`（按 source 消费）、`AttributeSetComponent`
  的 `ProjectileHitImmunityTicks`、`LifeComponent`（目标存活判定，只读）。
- **写入**：本域的 `InteractionBudgetComponent`、`PhysicsContactImmunityStateComponent`、
  `PhysicsBouncePolicyComponent`、`VelocityComponent`；发往其它 owner 的 `MovementIntent`、
  `CombatAttackIntent`、`EntityTerminationRequest`。**不写** Life、Shield 或属性集。
- **顺序**：寿命推进 → 瓦片响应 → 实体响应 → （Commit）攻击请求 → 伤害请求 → 回执结算 → 终止提交。
  反射在入队 Movement 意图的同时写当前速度，否则加速度非零的实体会把反弹"逼近"回去。
- **失败**：无策略实体旁路、目标不可用、免疫拒绝、预算耗尽都是逐条结果，不抛异常。
  重复/过期回执记 `Unknown`，既不二次确认也不按拒绝回滚。
- **重复**：终止按句柄去重；预算预扣按 `(target, requestId)` 幂等；同一 tick 重复提交只销毁一次。

## 5. B6：注册键改名

9 个键改为通用名，**枚举值一个没动**（4/5/8/9/10/11/16/21/23），因此冻结执行序与 GoldenProbe
基线不受影响：

| 旧名 | 新名 |
| --- | --- |
| `CombatProjectileSpawn` | `EntitySpawnRequest` |
| `CombatProjectileEmissionDrain` | `EmissionDrain` |
| `CombatPhysicsContactCapture` | `PhysicsContactCapture` |
| `CombatProjectileLifetime` | `EntityLifetime` |
| `CombatProjectileDamageRequest` | `PhysicsEntityResponse` |
| `CombatProjectileTileResolution` | `PhysicsTileResponse` |
| `CombatProjectileDamageResult` | `PhysicsContactReceipt` |
| `CombatProjectileTermination` | `EntityTermination` |
| `ProjectileItemUseSpawn` | `ItemUseEmission` |

同步点：`ComponentSystemType`、`EcsServerRegistrationOrder`（键表 + DataFlow）、
`CombatSystemRegistration`、`Program.cs`、`Terraria.Server.GoldenProbe`、
`Terraria.Scheduling.Layering`、`Terraria.Entity.Scheduling`。改名后 21 个验证项目仍全 PASS。

## 6. 未闭合
- 回执里的反射/吸血/击退副作用仍没有目标 owner 消费（计划 B4 的"副作用分别进入
  Combat/Life/Movement"一项只完成了"不在这里提交"，没有完成"有人提交"）→ 归
  [组件协作问题清单 §2.6](../reviews/audits/2026-11-28-component-collaboration-problem-list.md)。
- Server smoke test（真实起服 + 客户端）未做；已完成的证据是构建、21 个验证项目与 GoldenProbe。
- `AttributeKind.ProjectilePenetrationLimit`、`ProjectileHitImmunityTicks` 两个键名仍带投射物语义，
  值语义已通用；改名属于 Attributes 域，未在本轮改动。
