# Projectile 通用 owner 接管与专属适配删除执行计划

| 项目 | 值 |
| --- | --- |
| 计划 ID | `PLAN-2026-11-28-PROJECTILE-COMMON-OWNERSHIP-MIGRATION` |
| 状态 | `completed`（B0–B7 于 2026-11-28 完成；2026-11-29 补做 B2 通用 processor 与 B6 最后一项删除） |
| 日期 | 2026-11-28 |
| 策略 | `graph` 外层依赖 + `spec` 批次验收 |
| 范围 | Projectile 发射、生成、几何命中、穿透、反弹、Combat 回执与终止接缝 |
| 目标 | 让 Emission、Entity/生成、Physics、Combat/Attributes 承担通用职责，删除只承担转发和解释的 Projectile 专属适配器 |
| 前置变更 | Projectile AI 链已删除；`LiquidComponent` 已删除；Projectile 当前以 `initialVelocity` 进入共享 Spatial |
| 关联计划 | [Projectile AI 删除执行计划](2026-11-28-projectile-ai-removal-execution-plan.md) |
| 关联审计 | [组件协作问题清单](../reviews/audits/2026-11-28-component-collaboration-problem-list.md) |

## 1. 目标和判断口径

本计划接受以下职责划分：

```text
ItemUse / 其他来源
  → EmissionRequest
  → Emission owner
  → 通用 EntitySpawnRequest / EntityDefinition
  → Entity lifecycle owner

SpatialSimulation / PhysicsContactCapture
  → 几何接触事实
  → Physics interaction owner
  → 反弹、穿透和碰撞响应

Physics contact + attack reference
  → CombatAttackIntent
  → Combat owner
  → DamageRequest / Life / Shield / Combat receipt
```

删除条件不是“文件名里有 Projectile”，而是：

1. 该文件只做跨域转发、队列排空或重复的 owner 解释；
2. 通用 owner 已经拥有等价输入、状态和失败结果；
3. 旧文件的生产引用、注册键和验证断言已经迁走；
4. 真实行为验证证明数量、来源、tick、重复和终止语义保持；
5. 删除后没有第二个 Projectile 专属路径继续偷偷承担同一职责。

Projectile 内容定义仍可以保留 Projectile 领域归属。`ProjectileBasicsSection`、穿透/反弹内容参数、
攻击定义引用和生命周期状态只有在通用 owner 能表达同等语义后才迁移；本计划不把内容定义和运行时
owner 混成一个大模块。

## 2. 当前代码到目标 owner 的映射

| 当前代码 | 当前职责 | 目标 owner | 删除条件 |
| --- | --- | --- | --- |
| `ProjectileItemUseSpawnSystem` | `PlayerItemUseFact → EmissionRequest` | `Share/Emission` 的通用 ItemUse emission 系统 | 通用系统能读取 `ItemUseCatalog`、验证 shoot 配置、解析 owner/location，并逐请求返回结果 |
| `ProjectileEmissionDrainProcessor` | Emission 内容解析、owner/faction 校验、生成请求 | Emission + EntitySpawn 接缝 | Emission processor 输出通用生成意图，不再要求 Projectile 专属 processor |
| `ProjectileSpawnRequestSystem` | 排空 Projectile spawn queue 并调用生命周期 | Entity/生成 owner | 通用生成队列能处理定义查找、deferred ticket、句柄注册和失败清理 |
| `ProjectileDamageRequestSystem` | Physics contact → owner/target 判定 → CombatAttackIntent | Physics/Combat 接触桥 | 通用碰撞响应能表达 source、target、owner 排除、关系和 attack reference |
| `ProjectileDamageResultSystem` | 消费 Combat result，确认/回滚穿透 | Combat receipt consumer + Physics budget owner | 回执包含稳定 request identity，预算确认/回滚不再需要 Projectile 专属系统 |
| `ProjectileHitResolutionSystem` | 命中预检、免疫、穿透预扣/确认/回滚、命中后终止 | Combat/Physics interaction owner | 免疫查询、budget ledger、receipt 和终止请求由通用 owner 共同闭合 |
| `ProjectileTileResolutionSystem` | Tile contact → 反弹/终止/穿透消耗/速度反射 | Physics collision response owner | 通用 Physics 能按能力组件执行 bounce policy、budget 和终止结果 |
| `ProjectileLifetimeTickSystem` | Projectile lifetime 递减并产生终止请求 | Entity lifecycle / lifetime owner | 寿命成为通用 `LifetimeState` 或通用生命周期输入，终止请求不再以 Projectile 专属系统消费 |
| `ProjectileTerminationCommitSystem` | 终止请求去重、原因排序、Destroy | Entity lifecycle owner | 通用 termination queue 能保留原因优先级、句柄历史和 CommandBuffer 提交语义 |
| `ProjectileLifecycleSystem` | 内容定义生成、句柄绑定、终止提交 | EntitySpawn/EntityLifecycle | 通用 EntityDefinition host 能接收内容组合并保留 owner/source/faction 语义 |

以下类型在本计划早期保留：

- `ProjectileCatalog`、`ProjectileRecipe` 和内容 section；
- `ProjectileOwnerComponent`、`ProjectileSourceMetadataComponent`；
- `ProjectileAttackDefinitionReferenceComponent`；
- `ProjectilePenetrationStateComponent`、`ProjectileBouncePolicyComponent`；
- `ProjectileDispositionStateComponent`、`ProjectileLifetimeStateComponent`、`ProjectileHitImmunityStateComponent`。

它们是运行时迁移的输入/状态，不能因为系统要迁移就先删掉。

## 3. 批次和依赖图

```text
B0 记录行为基线与 owner 不变量
 ├─> B1 ItemUse → Emission 通用化
 │    └─> B2 Emission → EntitySpawn 通用化
 ├─> B3 Physics contact response 通用化
 │    └─> B4 Combat receipt + penetration 通用化
 │         └─> B5 lifetime / termination 通用化
 └──────────────────────────────────────────────┐
                                                ↓
                                  B6 删除 Projectile 适配器与旧注册键
                                                ↓
                                  B7 全链路验证与文档收口
```

### B0：冻结行为基线和 owner 不变量

记录并锁定以下行为：

- ItemUse 成功时只生成一个 EmissionRequest；拒绝时不生成；
- Emission 请求严格按 tick 排空；内容不存在、owner 无效和位置缺失都有结果；
- 生成后实体句柄、owner、faction、source metadata 和初始速度一致；
- Physics contact 只产生几何事实，不直接写 Life 或 Combat payload；
- 同一 contact 不重复入队；
- Combat request 带 source、target、attack definition、tick、request id 和 expected Life；
- 穿透预扣、Applied 确认、Rejected 回滚和预算耗尽终止；
- Tile bounce 的 BeforeBounce/AfterBounce 顺序；
- lifetime 到期、命中耗尽、瓦片碰撞终止的原因优先级；
- deferred spawn 被 discard 后 registry、队列、句柄和事实全部清理。

验收：

- 现有 Projectile、LVCS、Combat、Entity Scheduling 和 Server 验证基线可重复运行；
- 每条行为有明确的当前 owner 和目标 owner；
- 没有把 Projectile 的内容配置、Physics 响应和 Combat 回执合成一个跨域复合组件。

### B1：把 ItemUse → Emission 迁到通用 Emission owner

新增或调整：

- `Share/Emission` 下的通用 ItemUse emission 系统；
- 通用的 ItemUse emission result/status；
- 读取 `PlayerItemUseFactQueueComponent`，使用 `ItemUseCatalog`，验证 `ItemShootProfile`；
- 只生成 `EmissionRequest`，不解析 ProjectileCatalog，不创建 ProjectileSpawnRequest。

迁移：

- `ProjectileItemUseSpawnSystem` 的输入判断和 origin 计算迁到通用 Emission 系统；
- `ProjectileItemUseSpawnResult/Status` 改为 Emission 领域结果；
- 保持 `ComponentSystemType.ProjectileItemUseSpawn` 的执行位置，后续再决定是否重命名注册键；
- 保留 Player 只发布 `PlayerItemUseFact` 的边界。

删除门槛：

- `ProjectileItemUseSpawnSystem` 无生产引用；
- ItemUse 验证覆盖 Applied、NoShootProfile、UseUnknown、OwnerUnavailable；
- Emission 队列内容和 tick 语义不变；
- Projectile 目录不再有 PlayerItemUseFact 的消费者。

### B2：把 Emission → EntitySpawn 迁到通用生成 owner

新增或调整：

- 通用 emission processor 输出 `EntitySpawnRequest`，至少包含：定义身份、owner handle、
  source metadata、faction、origin、tick；
- 通用 EntitySpawn queue 和 owner；
- 通用生成 owner 负责定义查找、实体组合装配、deferred ticket、registry 注册和失败清理；
- Projectile content catalog 通过只读 resolver 提供定义，但生成 owner 不再依赖 ProjectileLifecycleSystem。

迁移：

- `ProjectileEmissionDrainProcessor` 的通用部分迁到 Emission/EntitySpawn；
- `ProjectileSpawnRequest` 的通用字段迁到 EntitySpawn request；
- `ProjectileSpawnRequestSystem` 删除后由通用 EntitySpawn owner 排空；
- `ProjectileLifecycleSystem.TrySpawn` 的定义解析和实体创建逻辑迁到通用 owner。

删除门槛：

- 同一 EmissionRequest 的生成结果与原链路一致；
- deferred/playback/discard/registry failure 具备验证；
- `ProjectileSpawnQueueComponent`、`ProjectileSpawnRequests`、`ProjectileSpawnRequestSystem` 只有在通用队列接管后才能删除。

### B3：把 contact → response 迁到 Physics owner

新增或调整：

- 通用 `PhysicsInteractionPolicy` 或等价能力组合，表达：是否参与 Tile contact、是否参与 entity contact、
  owner 排除、response kind、bounce policy、budget cost；
- 通用 Physics response 系统消费 `PhysicsContactQueueComponent` 和 `TileContactQueueComponent`；
- 反弹计算保留在 Physics，输出 MovementAccess 写入或统一 Spatial velocity commit；
- 穿透 budget 的预扣/立即消耗动作由 Physics interaction owner 记录，不由 Projectile 系统直接解释。

迁移：

- `ProjectileTileResolutionSystem` 的反射公式、BeforeBounce/AfterBounce 和预算扣减迁到 Physics；
- `ProjectileDamageRequestSystem` 的“识别接触端点、owner 排除、有效目标筛选”迁到 Physics interaction；
- Physics 只发布 `CombatAttackIntent`，不直接写 Life、Shield 或 AttributeSetComponent；
- `EntityCollisionSystem` 保持纯几何，不把玩法规则塞回几何计算。

删除门槛：

- Tile bounce 和 entity contact 的行为测试通过；
- Physics response 不依赖 Projectile 命名空间类型；
- 通用 response 对无 Projectile 的实体也能安全拒绝或旁路；
- ProjectileTileResolutionSystem、ProjectileDamageRequestSystem 不再是注册表中的唯一响应路径。

### B4：把命中回执和穿透预算迁到 Combat/Physics 协作 owner

新增或调整：

- Combat receipt 带稳定 `(Source, Target, Tick, RequestId, Cause)` 关联；
- Physics budget ledger 接受 Applied/Rejected/Unknown receipt；
- 免疫预检和权威裁决继续共用 `DamageImmunityQuery`；
- 反射、吸血、击退等副作用分别进入 Combat/Life/Movement 目标 owner；
- 结果未知不按普通 Rejected 回滚，至少要有可诊断状态。

迁移：

- `ProjectileHitResolutionSystem` 的 `CanHit`、预扣、确认、回滚和终止判断拆到 Physics budget 与 Combat receipt；
- `ProjectileDamageResultSystem` 删除，改由通用 Combat receipt dispatch/Physics budget consumer 消费结果；
- `ProjectileHitImmunityStateComponent` 若仍只服务 Projectile，迁为通用 source-target immunity state；
- 命中耗尽产生通用 termination request。

删除门槛：

- 同 tick 多次命中、重复回执、过期回执和拒绝回执验证通过；
- 穿透预算守恒；
- 终止与 Applied receipt 同时到达时有稳定优先级；
- `ProjectileHitResolutionSystem` 和 `ProjectileDamageResultSystem` 没有剩余生产引用。

### B5：把寿命和终止迁到 Entity lifecycle owner

新增或调整：

- 通用 lifetime state/expiry input；
- 通用 termination queue、原因优先级、去重和历史 journal；
- 通用 owner 通过 CommandBuffer 执行 Destroy，保留 world/generation 失效语义；
- Projectile content 只提供寿命和终止原因映射。

迁移：

- `ProjectileLifetimeTickSystem` 迁到通用 lifetime owner；
- `ProjectileTerminationCommitSystem`、`ProjectileTerminationJournal` 迁到 Entity lifecycle；
- `ProjectileLifecycleSystem.TryTerminate/CommitTermination` 迁到通用 owner；
- ProjectileDispositionState 的通用部分迁为实体 lifecycle 状态，Projectile 特有状态单独保留。

删除门槛：

- expiry、hit limit、tile collision、owner cleanup 和管理员终止的结果一致；
- 旧句柄、重复终止、discard 和 deferred destroy 均有验证；
- Projectile 目录不再拥有实体 Destroy 的唯一入口。

### B6：删除旧 Projectile 适配器和旧注册依赖

只有前置批次全部通过后才删除：

- `ProjectileItemUseSpawnSystem`；
- `ProjectileEmissionDrainProcessor`；
- `ProjectileSpawnRequestSystem`、`ProjectileSpawnQueueComponent`、`ProjectileSpawnRequests`；
- `ProjectileDamageRequestSystem`；
- `ProjectileDamageResultSystem`；
- `ProjectileHitResolutionSystem`；
- `ProjectileTileResolutionSystem`；
- `ProjectileLifetimeTickSystem`；
- `ProjectileTerminationCommitSystem`、`ProjectileTerminationJournal`；
- 已被通用 owner 替代的 Projectile 专属 request/result/status 类型；
- 对应注册键、DataFlow、RuntimeAccess 声明和旧验证夹具。

不能在 B6 之前删除 `ProjectileOwnerComponent`、攻击定义引用、穿透/反弹配置或生命周期输入；
它们要么迁成通用组件，要么明确保留为内容能力组件。

### B7：最终验证和文档收口

验收项目：

- Emission/EntitySpawn 验证；
- Physics contact/bounce/penetration 验证；
- Combat request/receipt/immunity 验证；
- Projectile content/LVCS 验证；
- Entity lifecycle/deferred destroy 验证；
- GoldenProbe 和 Server 构建；
- 全仓扫描确认旧 Projectile adapter、旧注册键和旧 owner 没有生产引用；
- 更新 Projectile README、Physics、Combat、Emission、Entity README 和本计划状态。

## 4. 当前不直接删除的文件

在 B1–B5 完成前，以下文件保留为当前行为 owner 或迁移载体：

- `ProjectileLifecycleSystem.cs`；
- `ProjectileItemUseSpawnSystem.cs`；
- `ProjectileEmissionDrainProcessor.cs`；
- `ProjectileDamageRequestSystem.cs`；
- `ProjectileDamageResultSystem.cs`；
- `ProjectileHitResolutionSystem.cs`；
- `ProjectileTileResolutionSystem.cs`；
- `ProjectileLifetimeTickSystem.cs`；
- `ProjectileTerminationCommitSystem.cs`；
- `ProjectilePenetrationStateComponent.cs`；
- `ProjectileBouncePolicyComponent.cs`；
- `ProjectileOwnerComponent.cs`；
- `ProjectileAttackDefinitionReferenceComponent.cs`。

它们可以在迁移后删除，但当前仍有真实注册、生产者、消费者或业务规则，直接删除会丢行为。

## 5. 完成标准

- [x] Emission 能独立接收 ItemUse/其他来源并产生通用生成请求；
- [x] EntitySpawn owner 能完成定义解析、deferred 创建、registry 绑定、discard 清理和 Destroy；
- [x] Physics owner 能完成几何接触后的 owner 排除、反弹、穿透和响应提交；
- [x] Combat owner 能消费通用攻击意图、完成免疫/属性/Life/Shield 结算并发布可关联回执；
- [x] 结果重复、过期、未知和终止并发有明确语义；
- [x] Projectile 专属适配器和旧注册键已删除（`ProjectileEmissionDrainProcessor` 于 2026-11-29 由共享
      `EmissionSpawnProcessor` 替代后删除；交付顺序缺陷同批修正，见 §6 补做）；
- [x] Projectile 仍由内容定义生成，并保持生成、运动、接触、命中、穿透、反弹和终止行为；
- [x] 相关构建、验证和 GoldenProbe 通过（Server smoke 依赖原版客户端联调环境，见 §6 未闭合）；
- [x] 文档、调度表、progress 与实现一致。

## 6. 执行进度

### B0：已完成（2026-11-28）

基线在迁移前冻结：`dotnet build src/NSSLC.Server/NSSLC.Server.csproj` 退出码 0，
16 个验证项目全部 exit=0（迁移后其中 15 个行为断言未改动、1 个按新生成契约更新）。
每条待迁移行为都在下文批次条目里写明迁移前 owner 与迁移后 owner。

### B1：已完成（2026-11-28）

| 项 | 结果 |
| --- | --- |
| 新增 | `Share/Emission/ItemUseEmissionSystem.cs`、`Share/Emission/System/ItemUseEmissionStatus.cs`、`Share/Emission/System/ItemUseEmissionResult.cs` |
| 删除 | `Projectile/ProjectileItemUseSpawnSystem.cs`、`Projectile/System/ProjectileItemUseSpawnStatus.cs`、`Projectile/System/ProjectileItemUseSpawnResult.cs` |
| 注册键 | `ProjectileItemUseSpawn` 保留且位置不变（重命名归 B6）；`structurallyWrites` 撤掉，因为它只入队发射意图、从不创建实体 |
| 删除门槛 | 生产引用已清零；`Projectile` 目录不再有 `PlayerItemUseFact` 消费者 |
| 验证 | 新项目 `Test/Terraria.Components/Terraria.Emission`，17 项断言覆盖 Applied / NoShootProfile / UseUnknown / OwnerUnavailable、被拒事实零发射、origin = 位置 + 偏移、tick 语义 |

### B2：已完成（2026-11-28）

| 项 | 结果 |
| --- | --- |
| 新增 | `Share/Entity/Command/EntitySpawnRequest.cs`、`Component/EntitySpawnQueueComponent.cs`、`Command/EntitySpawnQueue.cs`、`Query/IEntityDefinitionResolver.cs`、`System/EntitySpawnOwner.cs`、`System/EntitySpawnStatus.cs`、`System/EntitySpawnResult.cs`、`EntitySpawnRequestSystem.cs` |
| 新增（共享替代品） | `Share/Entity/Component/EntityOwnerComponent.cs`、`Share/Entity/Component/EntitySourceMetadataComponent.cs` |
| 删除 | `ProjectileSpawnRequestSystem`、`ProjectileSpawnRequest`、`ProjectileSpawnQueueComponent`、`ProjectileSpawnQueue`、`ProjectileSpawnRequests`、`ProjectileSpawnResult`、`ProjectileLifecycleStatus`、`ProjectileOwnerComponent`、`ProjectileSourceMetadataComponent` |
| 改写 | `ProjectileEmissionDrainProcessor` 输出 `EntitySpawnRequest`；`ProjectileLifecycleSystem` 只保留终止；`ProjectileSpawnResult` 由 `EntitySpawnResult` 取代，终止状态独立成 `ProjectileTerminationStatus` |
| 定义解析 | `ProjectileCatalog` 实现 `IEntityDefinitionResolver`，生成 owner 不依赖 `ProjectileLifecycleSystem`，也不需要可写注册表 |
| 调度声明 | `EcsServerRegistrationOrder.DataFlow` 与 `SchedulingRuntimeCatalog` 的 `ProjectileSpawnQueueComponent` 换成 `EntitySpawnQueueComponent` |
| 删除门槛 | deferred / playback / discard / registry failure 均有验证；队列与请求类型只剩通用一套 |
| 验证 | `Terraria.Projectile` 增至 21 项断言，新增 DefinitionUnknown、OwnerUnavailable、deferred 句柄未登记、discard 回滚、playback 后实例级输入落地 |

### B3：已完成（2026-11-28）

| 项 | 结果 |
| --- | --- |
| 新增（Physics） | `Share/Physics/Interaction/Component/PhysicsInteractionPolicyComponent.cs`、`PhysicsBouncePolicyComponent.cs`、`InteractionBudgetComponent.cs`、`PhysicsContactImmunityStateComponent.cs` |
| 新增（Physics 系统） | `Physics/Interaction/PhysicsTileResponseSystem.cs`、`PhysicsEntityResponseSystem.cs`、`System/PhysicsTileReflection.cs`、`System/TileContactResponseResult.cs`、`System/EntityContactResponseResult.cs`、`System/PhysicsBounceConsumeOrder.cs` |
| 删除 | `ProjectileTileResolutionSystem`、`ProjectileDamageRequestSystem`、`ProjectileTileResolutionResult`、`ProjectileBouncePolicyComponent`、`ProjectileCollisionPolicyComponent`、`ProjectileAttackReferenceComponent`、`ProjectileBounceConsumeOrder` |
| 删除门槛 | Physics response 不依赖任何 Projectile 命名空间类型；无策略实体被安全旁路（`Bypassed`） |
| 反射公式 | 抽成 `PhysicsTileReflection.Reflect`，验证可直接断言方向而不必跑一帧 |

### B4：已完成（2026-11-28）

| 项 | 结果 |
| --- | --- |
| 新增 | `PhysicsContactReceiptSystem`：按 `(target, requestId)` 结算，Applied 确认、Rejected 回滚、找不到预扣记 `Unknown` |
| 改写 | `InteractionBudgetComponent` 由值类型改为账本类：`TryPreview`/`Confirm`/`Rollback`/`ConsumeImmediate`/`PrunePendingBefore` |
| 删除 | `ProjectileHitResolutionSystem`、`ProjectileDamageResultSystem`、`ProjectilePenetrationStateComponent`、`ProjectileHitImmunityStateComponent` |
| 删除门槛 | 同 tick 多次命中、重复回执、过期回执、拒绝回执全部有断言；预算守恒由账本计数闭合 |
| 诊断 | `PrecheckAdmittedAuthorityRejected` 从 Projectile 系统移到回执结算；宿主每秒日志增加 `unknownSettlements` |

### B5：已完成（2026-11-28）

| 项 | 结果 |
| --- | --- |
| 新增 | `Share/Entity`：`LifetimeStateComponent`、`EntityLifecycleStateComponent`、`EntityTerminationReason`、`EntityTerminationReasonPriority`、`EntityTerminationRequest`、`EntityTerminationQueue(Component)`、`EntityTerminationStatus/Result`、`EntityTerminationJournal`、`EntityLifecycleOwner`、`EntityTerminationCommitSystem`、`EntityLifetimeTickSystem` |
| 删除 | `ProjectileLifetimeTickSystem`、`ProjectileTerminationCommitSystem`、`ProjectileLifecycleSystem`、`ProjectileTerminationQueue(Component)`、`ProjectileTerminationRequest/Journal/Reason/Status/Result`、`ProjectileDispositionStateComponent`、`ProjectileLifetimeStateComponent` |
| 删除门槛 | Projectile 目录不再拥有实体 Destroy 的唯一入口；`Projectile` 下已无 `*System.cs` |
| 验证 | expiry / hit limit / tile collision / owner cleanup 全部走同一提交路径，原因优先级有断言 |

### B6：已完成（2026-11-28）

| 项 | 结果 |
| --- | --- |
| 改名 | `CombatProjectileSpawn` → `EntitySpawnRequest`、`CombatProjectileEmissionDrain` → `EmissionDrain`、`CombatPhysicsContactCapture` → `PhysicsContactCapture`、`CombatProjectileLifetime` → `EntityLifetime`、`CombatProjectileDamageRequest` → `PhysicsEntityResponse`、`CombatProjectileTileResolution` → `PhysicsTileResponse`、`CombatProjectileDamageResult` → `PhysicsContactReceipt`、`CombatProjectileTermination` → `EntityTermination`、`ProjectileItemUseSpawn` → `ItemUseEmission` |
| 枚举值 | 一个都没改（4/5/8/9/10/11/16/21/23），因此执行序与 GoldenProbe 基线不受影响 |
| 同步点 | `ComponentSystemType`、`EcsServerRegistrationOrder`（键表 + DataFlow）、`CombatSystemRegistration`、`Program.cs`、`Terraria.Server.GoldenProbe`、`Terraria.Scheduling.Layering`、`Terraria.Entity.Scheduling` |
| 删除门槛 | 生产代码与验证项目里都不再有旧键名；`Projectile` 目录已无 `*System.cs` |

### B7：已完成（2026-11-28）

| 验收项 | 结果 |
| --- | --- |
| Emission / EntitySpawn 验证 | `Terraria.Emission` 24 项、`Terraria.Projectile` 34 项全 PASS（2026-11-29 复跑口径） |
| Physics contact/bounce/penetration 验证 | `Terraria.Physics.Interaction` 21 项全 PASS |
| Combat request/receipt/immunity 验证 | 同上（回执结算、重复/未知回执、免疫预检）+ `Terraria.Combat.ProtectionWindow` PASS |
| Projectile content/LVCS 验证 | `Terraria.Server.Lvcs` PASS（含 bounce/penetration section 读取） |
| Entity lifecycle/deferred destroy 验证 | `Terraria.Projectile` + `Terraria.Physics.Interaction` + `Terraria.Entity.Definition` PASS |
| GoldenProbe 与 Server 构建 | GoldenProbe 9/9 PASS；`NSSLC.Server` 构建 0 error（21 条 warning 全在未改动的 `NSSLC.WorldGeneration` 历史移植代码） |
| 全仓扫描 | `Projectile` 目录已无系统文件；无旧适配器引用；无旧注册键引用 |
| 文档 | 本计划、`CR-2026-11-28-projectile-common-ownership-b0-b2`、`CR-2026-11-28-projectile-common-ownership-b3-b7`、Projectile/Emission/Entity/Physics/Combat/Attributes README 与 progress 均已同步 |

### B2/B6 补做：通用 emission processor 与生成排空顺序（2026-11-29）

B7 于 2026-11-28 标完成时，B6 删除清单里的 `ProjectileEmissionDrainProcessor` 仍在生产注册中：
B2 要求的"通用 emission processor"没有落地，发射→生成这一段仍由投射物域的转发器承担，
且 §5「Projectile 专属适配器已删除」这一条被提前勾选。本轮按计划原文补齐，并同时发现一个
由执行序导致的真实缺陷。

| 项 | 结果 |
| --- | --- |
| 新增 | `Share/Emission/Query/IEmissionContentResolver.cs`（内容 id 文本 → 实体定义 id 的只读端口）、`Share/Emission/System/EmissionSpawnProcessor.cs`、`System/EmissionDrainStatus.cs`、`System/EmissionDrainResult.cs` |
| 删除 | `Projectile/System/ProjectileEmissionDrainProcessor.cs`、`Projectile/System/EmissionDrainStatus.cs`（投射物版结果类型，含无生产者的 `EmitterNotProjectileOwner`） |
| 内容侧收敛 | `ProjectileCatalog` 改为 `IEntityDefinitionResolver + IEmissionContentResolver`：只回答"内容 id → 定义 id"，不再承担归属/阵营/入队 |
| 执行的缺陷 | `EntitySpawnRequest` 在 Preparation 段排在 `EmissionDrain` 之前，而两者隔着严格同 tick 的 `EntitySpawnQueueComponent`：生成排空先跑，请求进队后只能停到下一次入队被 `BeginTick` 清掉——物品使用永远生成不出弹体。DataFlow 里的 `EmissionDrain → EntitySpawnQueueComponent → EntitySpawnRequest` 边与段内顺序相反，属两套顺序来源打架 |
| 顺序修正 | Preparation 改为 `CommunicationIngressPreparation → CommunicationSessionTick → ItemUseEmission → EmissionDrain → EntitySpawnRequest`；段大小与屏障位不变（5/24/14/4、barrier=3），47 键集合不变，枚举值不变 |
| 验证（新） | `Terraria.Emission` 新增 6 项：生成请求定义/归属/坐标/阵营/tick/归因逐项落地、阵营跟随发射者、DefinitionUnknown、EmitterUnavailable、错 tick 不排空；`Terraria.Projectile` 新增 5 项：物品使用一 tick 内生成弹体、实例级输入落地、反序时请求滞留且下一 tick 也不补捞；`GoldenProbe` 新增 `emission-chain-closes-in-one-tick` |
| 验证（全量） | 21 个验证项目全部 exit=0、0 FAIL；`NSSLC.Server` 构建 0 error |
| 文档 | 本计划 §5/§6、`CR-2026-11-29-projectile-emission-seam-closure`、Emission 与 Projectile README、`2026-11-25-emission-system-design.md` 状态行、`progress.md` 同步 |

补做后 `Projectile` 目录只剩内容定义与装配：没有任何 `*System.cs`，也没有 `*Processor.cs`。

### 仍未闭合（不属本计划删除门槛）

- 回执里的反射伤害、吸血与击退仍只有计算、没有目标 owner 提交（计划 B4 的"副作用分别进入
  Combat/Life/Movement"只完成了"物理侧不提交"，没有完成"有人提交"）。这是 Combat 副作用
  闭环问题，归[组件协作问题清单 §2.6](../reviews/audits/2026-11-28-component-collaboration-problem-list.md)。
- Server smoke test（真实起服 + 客户端画面）未做：本仓库没有可用的原版客户端联调环境，
  该验收口径与既有长期未闭合项一致。
