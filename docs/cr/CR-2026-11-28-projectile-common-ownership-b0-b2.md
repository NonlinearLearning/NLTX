# CR-2026-11-28 Projectile 通用 owner 接管（B0–B2）

**文档 ID**：CR-2026-11-28-projectile-common-ownership-b0-b2
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-11-28
**上游**：[执行计划](../plans/2026-11-28-projectile-common-ownership-migration-execution-plan.md)、
[组件协作问题清单](../reviews/audits/2026-11-28-component-collaboration-problem-list.md)

## 1. 一句话

物品使用 → 发射、发射 → 实体生成这两段链路不再由 Projectile 专属适配器转发：它们分别落在
`Share/Emission` 的 `ItemUseEmissionSystem` 与 `Share/Entity` 的 `EntitySpawnOwner` /
`EntitySpawnRequestSystem` 上，Projectile 只剩内容定义、capability 装配和终止语义。

## 2. 改了什么

| 批次 | 落点 | 变化 |
| --- | --- | --- |
| B0 | 全仓 | 迁移前基线：服务器构建 exit=0；16 个验证项目全部 exit=0 |
| B1 | `Share/Emission/ItemUseEmissionSystem.cs` | 新增：读 `PlayerItemUseFactQueueComponent` + `ItemUseCatalog`，验证 `ItemShootProfile`，只入队 `EmissionRequest` |
| B1 | `Share/Emission/System/ItemUseEmissionStatus.cs`、`ItemUseEmissionResult.cs` | 新增：通用发射路由结果（Enqueued / NoShootProfile / UseUnknown / OwnerUnavailable） |
| B1 | `Projectile/ProjectileItemUseSpawnSystem.cs` 等 3 个文件 | 删除：`Projectile` 目录不再消费 `PlayerItemUseFact` |
| B2 | `Share/Entity/Command/EntitySpawnRequest.cs`、`Component/EntitySpawnQueueComponent.cs`、`Command/EntitySpawnQueue.cs` | 新增：通用生成请求（定义 id、归属、归因、坐标、阵营、tick）与单例 tick 队列 |
| B2 | `Share/Entity/System/EntitySpawnOwner.cs`、`EntitySpawnStatus.cs`、`EntitySpawnResult.cs`、`EntitySpawnRequestSystem.cs` | 新增：定义查找、组合装配、deferred ticket、registry 注册、失败清理 |
| B2 | `Share/Entity/Query/IEntityDefinitionResolver.cs` | 新增：只读定义端口，生成 owner 不再需要可写 `EntityRegistry` |
| B2 | `Share/Entity/Component/EntityOwnerComponent.cs`、`EntitySourceMetadataComponent.cs` | 新增：归属与归因升为共享实体域组件 |
| B2 | `src/NSSLC/Projectile/` 9 个文件 | 删除：`ProjectileSpawnRequestSystem`、`ProjectileSpawnRequest`、`ProjectileSpawnQueueComponent`、`ProjectileSpawnQueue`、`ProjectileSpawnRequests`、`ProjectileSpawnResult`、`ProjectileLifecycleStatus`、`ProjectileOwnerComponent`、`ProjectileSourceMetadataComponent` |
| B2 | `Projectile/ProjectileLifecycleSystem.cs` | 改写：只保留终止（`TryTerminate` / `TerminateOwnedBy` / `CommitTermination`） |
| B2 | `Projectile/System/ProjectileEmissionDrainProcessor.cs` | 改写：内容 id → 定义 id、发射者 → 归属与阵营，只写 `EntitySpawnRequest` |
| B2 | `NSSLC.Server/Registration/EcsServerRegistrationOrder.cs`、`SchedulingRuntimeCatalog.cs` | 改写：`ProjectileSpawnQueueComponent` → `EntitySpawnQueueComponent`（DataFlow + 组件目录） |
| B2 | `NSSLC.Server/Program.cs`、`Registration/CombatSystemRegistration.cs` | 改写：宿主构造 `EntitySpawnOwner`，`CombatProjectileSpawn` 指向 `EntitySpawnRequestSystem` |
| B2 | `Program.cs` 的 `ProjectileItemUseSpawn` 注册、`Terraria.Server.GoldenProbe` | 修正：该键的 `structurallyWrites` 撤掉——它只入队发射意图，从不创建实体；冻结基线边数 64 → 60，波次/段数/屏障位不变 |

注册键一个都没改名：`ProjectileItemUseSpawn` 与 `CombatProjectileSpawn` 保留原位置，
重命名与删除归计划 B6。

## 3. 判据与证据

| 判据 | 结果 | 证据 |
| --- | --- | --- |
| 物品使用只产生一条发射意图，被拒事实不产生 | 成立 | `Terraria.Emission`：`applied-enqueues-exactly-one`、4 个 `rejected-*-emits-nothing` |
| 发射意图坐标 = 持有者位置 + 内容偏移 | 成立 | `emission-origin-is-owner-position-plus-offset`：`(100,200)+(4,-8)=(104,192)` |
| 四类路由结果可辨 | 成立 | `no-shoot-profile`、`use-unknown`、`owner-unavailable`、`applied-emits-enqueued` |
| 发射队列严格同 tick | 成立 | `stale-tick-drains-nothing` + `current-tick-drains-one` |
| 生成 owner 能做定义解析 / deferred / registry / discard 清理 | 成立 | `spawn-definition-unknown`、`spawn-owner-unavailable`、`spawn-deferred-ticket`、`spawn-deferred-handle-not-registered-before-playback`、`spawn-deferred-discard-rolls-back-handle`、`spawn-deferred-playback-creates-entity` |
| playback 后实例级输入全部落地 | 成立 | `spawn-deferred-playback-applies-instancing`：owner / faction / location / source |
| 生成行为与迁移前一致 | 成立 | `Terraria.Projectile` 原 9 项断言（初始速度、空间推进、子步、结构装配）逐条未改即通过 |
| 注册顺序表未漂移 | 成立 | `Terraria.Server.GoldenProbe` 47 键序冻结仍 PASS |
| 全量验证 | 成立 | 20 个验证项目全部 exit=0；服务器构建 0 error |

## 4. 副作用登记（高风险项）

- **读取**：`PlayerItemUseFactQueueComponent`（tick 队列）、`ItemUseCatalog`（Seal 后不可变）、
  `IEntityDefinitionResolver`（工厂目录 Seal 后只读）。
- **写入**：`EmissionQueueComponent`、`EntitySpawnQueueComponent`（均为世界级组件队列，
  生产者只入队）；实体创建经 `EcsServerCommandBuffer` 在屏障一次播放。
- **顺序**：物品使用事实 → 发射意图 → 通用生成请求 → 实体，四级同 tick 同相位；
  任何一级跨相位会让请求落到永不排空的 tick 上（队列是严格同 tick 语义）。
- **失败**：内容缺失与归属失效是可预期结果，逐条返回 `ItemUseEmissionResult` / `EntitySpawnResult`，
  不抛异常、不打断整帧。技术异常（如 playback 之后请求 deferred）仍抛 `InvalidOperationException`，
  因为那是缺陷而不是业务拒绝。
- **重复**：队列按 tick 排空一次，重复排空返回空；deferred ticket 的 discard 与 after-playback
  回调由 `EcsServerCommandBuffer` 保证各执行一次。

## 5. 未闭合

- B3–B7 未开工，详见计划 §6。
- 本轮试写过 B3/B5 前置的通用类型（实体生命周期状态、通用终止原因/队列/owner/提交系统、
  物理交互策略与预算账本），在触到 `ProjectileTerminationQueueComponent` 与
  `ProjectileDispositionStateComponent` 的迁移面之前判断**无法在同等验证强度下收口**，
  已全部撤回，仓库没有留下"有类型、无生产者—消费者闭环"的空壳。
- B3 的通用终止请求端口与 B5 的通用终止队列是同一份类型，须先立该类型再迁接触响应，
  否则 Physics response 会反向依赖 Projectile 命名空间。
- `ComponentSystemType.ProjectileItemUseSpawn` 与 `CombatProjectileSpawn` 的键名仍带
  Projectile 字样，语义已通用；重命名归 B6。
