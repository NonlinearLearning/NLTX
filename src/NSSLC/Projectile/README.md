# Projectile 领域

这个目录只剩**内容定义**与它的装配：按内容族切分的不可变 section、把 section 折叠成实体组合的
`ProjectileComposition`，以及内容 id → 实体定义 id 的只读编目。它不保存运行时状态机。

## 边界

| 职责 | 现在归谁 |
| --- | --- |
| 物品使用 → 发射意图 | `Share/Emission` 的 `ItemUseEmissionSystem` |
| 发射意图 → 生成请求 | `Share/Emission` 的 `EmissionDrainSystem` + `EmissionSpawnProcessor`（本域只实现只读 `IEmissionContentResolver`：内容 id → 定义 id） |
| 定义解析、组件装配、deferred ticket、句柄注册 | `World/ComponentSystem/EntitySpawn` 的 `EntitySpawnOwner` |
| 瓦片接触 → 反弹/终止 | `Share/Physics` 的 `PhysicsTileResponseSystem` |
| 实体接触 → 攻击意图 | `Share/Physics` 的 `PhysicsEntityResponseSystem` |
| 回执 → 预算确认/回滚/免疫窗口 | `Share/Physics` 的 `PhysicsContactReceiptSystem` |
| 寿命推进 | `Share/BasicAtom/Lifetime` 的 `EntityLifetimeTickSystem` |
| 终止去重、原因优先级、销毁 | `Share/Entity` 的 `EntityTerminationCommitSystem` + `EntityLifecycleOwner` |
| 位置/速度推进 | `Share/Physics` 的 `SpatialSimulationCoordinatorSystem` |

本域**不再有** `*System.cs`，也没有任何 Projectile 专属的排空处理器：发射到生成的翻译
已经在 `Share/Emission` 的 `EmissionSpawnProcessor` 里，本域只回答"这个内容 id 对应哪个
实体定义"。

## 内容定义与能力装配

内容定义是一组按内容族切分的 section（`IProjectileSection`），装配由 `ProjectileComposition`
先收集参数、再构造组件。section 只持标量与值对象，运行时组件在 `Contribute` 中构造；
内容是默认值，不是当前运行状态。

| 内容族（section） | 装配结果 |
| --- | --- |
| `ProjectileBasicsSection` | 身份、初始速度、碰撞体、碰撞能力、属性集、`LifetimeStateComponent`、`PhysicsInteractionPolicyComponent`、`PhysicsContactImmunityStateComponent`、`EntityLifecycleStateComponent` |
| `ProjectileGravitySection` | `GravityCapabilityComponent` + `GravityConfigurationComponent` + `GravityStateComponent` |
| `ProjectileLiquidSection` | `LiquidInteractionCapabilityComponent`（恒挂）+ `LiquidContactComponent`（仅启用时） |
| `ProjectilePenetrationSection` | 生成时把 `MaximumHits` 快照成 `InteractionBudgetComponent` |
| `ProjectileBounceSection`（可缺省） | `PhysicsBouncePolicyComponent`；运行时次数归共享预算 |
| `BasicsSection.ExtraUpdates` | `SubstepCapabilityComponent(extraUpdates + 1)` |

运动必需的前置能力组由 `ProjectileComposition` 统一添加，折叠结束后逐项校验。缺项会在建服期
抛出带内容 id 和缺失类型名的异常，不把"弹体不动"留成运行时症状。`LiquidInteractionCapabilityComponent`
也在这一组里：空间协调器无条件读取它，缺项同样会让实体被静默跳过，因此不依赖液体族是否在场。

配方的 `Sections` 是只读视图（`ReadOnlyCollection` 包装），调用方无法强转成数组替换元素再让
`TryGetSection()` 与构造期缓存的 `Composition` 脱节。

内容来自 LVCS 的 `projectile` 内容族（`initialVelocity`、寿命、碰撞、攻击、伤害）。
`ProjectileCatalog` 在 `Seal()` 后是不可变目录，并实现 `IEntityDefinitionResolver`，
向 `World/ComponentSystem/EntitySpawn` 的生成 owner 提供只读定义解析。

## 注册键

本域的三个入口已随 B6 改名，注册键不再带 `Projectile` 字样（键值不变，执行序冻结在
`EcsServerRegistrationOrder`）：

| 阶段 | 注册键 | 实现 |
| --- | --- | --- |
| Preparation | `ItemUseEmission` | `ItemUseEmissionSystem` |
| Preparation | `EmissionDrain` | `EmissionDrainSystem` + 共享 `EmissionSpawnProcessor` |
| Preparation | `EntitySpawnRequest` | `EntitySpawnRequestSystem` |
| Simulation | `PhysicsTileResponse` | `PhysicsTileResponseSystem` |
| Simulation | `PhysicsEntityResponse` | `PhysicsEntityResponseSystem` |
| Simulation | `EntityLifetime` | `EntityLifetimeTickSystem` |
| Commit | `PhysicsContactReceipt` | `PhysicsContactReceiptSystem` |
| Commit | `EntityTermination` | `EntityTerminationCommitSystem` |

改名只动枚举成员名与诊断文本，枚举值保持不变，因此 `EcsServerRegistrationOrder` 的 47 键顺序
与 GoldenProbe 基线不受影响。

## 已删除的 Projectile 专属路径

`ProjectileItemUseSpawnSystem`、`ProjectileEmissionDrainProcessor`、`EmissionDrainStatus/Result`（投射物版）、
`ProjectileSpawnRequest(System)`、`ProjectileSpawnQueue(Component)`、
`ProjectileTileResolutionSystem`、`ProjectileDamageRequestSystem`、`ProjectileDamageResultSystem`、
`ProjectileHitResolutionSystem`、`ProjectileLifetimeTickSystem`、`ProjectileTerminationCommitSystem`、
`ProjectileLifecycleSystem`，以及
`ProjectileOwnerComponent`、`ProjectileSourceMetadataComponent`、`ProjectilePenetrationStateComponent`、
`ProjectileBouncePolicyComponent`、`ProjectileCollisionPolicyComponent`、
`ProjectileHitImmunityStateComponent`、`ProjectileAttackDefinitionReferenceComponent`、
`ProjectileDispositionStateComponent`、`ProjectileLifetimeStateComponent`、
`ProjectileTerminationQueue(Component)`、`ProjectileTerminationRequest`、
`ProjectileTerminationJournal`、`ProjectileTerminationReason/Status/Result`、
`ProjectileBounceConsumeOrder`、`ProjectileSpawnResult`、`ProjectileLifecycleStatus`。

批次进度见
[执行计划](../../docs/plans/2026-11-28-projectile-common-ownership-migration-execution-plan.md)。
