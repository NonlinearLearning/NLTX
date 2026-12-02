# CR-2026-11-29 Projectile 发射接缝收口（B2 通用 processor + B6 最后一项删除）

**文档 ID**：CR-2026-11-29-projectile-emission-seam-closure
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-11-29
**上游**：[执行计划](../plans/2026-11-28-projectile-common-ownership-migration-execution-plan.md)、
[B0–B2 CR](CR-2026-11-28-projectile-common-ownership-b0-b2.md)、
[B3–B7 CR](CR-2026-11-28-projectile-common-ownership-b3-b7.md)

## 1. 一句话

原本标为完成的 B2/B6 还剩一个投射物专属转发器在线上：本轮把"发射意图 → 通用生成请求"
这段搬进 `Share/Emission`，删除 `ProjectileEmissionDrainProcessor`，并在补齐过程中发现并修正
一个真实的执行序缺陷——生成排空排在发射排空之前，使物品使用永远生成不出弹体。

## 2. 改了什么

| 项 | 落点 | 变化 |
| --- | --- | --- |
| B2 通用端口 | `Share/Emission/Query/IEmissionContentResolver.cs` | 新增：内容 id 文本 → 实体定义 id 的只读查询，内容族只暴露这一个事实 |
| B2 通用 processor | `Share/Emission/System/EmissionSpawnProcessor.cs` | 新增：查定义 id、发射者当归属、发射者阵营当生成阵营，写通用 `EntitySpawnRequest`；不装配组件、不登记句柄、不创建实体 |
| B2 通用结果 | `Share/Emission/System/EmissionDrainStatus.cs`、`EmissionDrainResult.cs` | 新增：`Enqueued` / `DefinitionUnknown` / `EmitterUnavailable`，逐条保留 |
| B6 删除 | `Projectile/System/ProjectileEmissionDrainProcessor.cs` | 删除：内容理解留在 `ProjectileCatalog`，转发与解释不再由投射物域承担 |
| B6 删除 | `Projectile/System/EmissionDrainStatus.cs` | 删除：投射物版结果类型整体让位给共享版；其 `EmitterNotProjectileOwner` 无任何生产者 |
| 内容侧 | `Projectile/System/ProjectileCatalog.cs` | 追加实现 `IEmissionContentResolver`：`TryResolve(contentId, out EntityId)` 只做查表 |
| 组合根 | `NSSLC.Server/Program.cs` | 注册 `EmissionSpawnProcessor`；发射接缝整段移到 `CombatSystemRegistration.Create` 之前 |
| 段表 | `NSSLC.Server/Registration/EcsServerRegistrationOrder.cs` | Preparation 改为 `…SessionTick → ItemUseEmission → EmissionDrain → EntitySpawnRequest` |
| 基线 | `Test/NSSLC.Server/Terraria.Server.GoldenProbe` | 冻结序列同步；新增 `emission-chain-closes-in-one-tick` |

## 3. 判据与证据

| 判据 | 结果 | 证据 |
| --- | --- | --- |
| 发射域不认识任何内容族 | 成立 | `Share/Emission` 不引用 `Terraria.Unshared.Projectiles`；处理器只依赖 `IEmissionContentResolver` 与两个运行时解析端口 |
| 生成请求逐字段落地 | 成立 | `drain-spawn-request-is-generic-and-complete`：定义 `probe/arrow`、归属、坐标 `<104,192>`、tick、归因 `emission/probe.arrow` |
| 阵营跟随发射者 | 成立 | `drain-faction-follows-emitter`：敌对发射者产出 `Hostile`，缺组件时 `Neutral` |
| 内容缺失 / 发射者失效可辨且不入队 | 成立 | `drain-definition-unknown`、`drain-emitter-unavailable`（队列均为 0） |
| 跨 tick 不误排空 | 成立 | `drain-wrong-tick-yields-nothing` |
| 物品使用一 tick 内生成弹体 | 成立 | `item-use-spawns-projectile-in-one-tick`、`item-use-spawn-installs-instancing`（归属/归因/坐标/阵营） |
| 反序时请求滞留且不补捞 | 成立 | `spawn-drain-before-emission-sees-nothing`、`reversed-order-strands-the-spawn-request`、`reversed-order-never-spawns-next-tick` |
| 段内顺序与 DataFlow 同向 | 成立 | `emission-chain-closes-in-one-tick`：`emissionAt=3 spawnAt=4`，边方向 `EmissionDrain → EntitySpawnQueueComponent → EntitySpawnRequest` |
| 执行序其余部分未漂移 | 成立 | 47 键集合、段大小 5/24/14/4、屏障位 3、`waves=9 segments=9 edges=60` 全部不变 |
| 全量验证 | 成立 | 21 个验证项目 exit=0、0 FAIL；`NSSLC.Server` 构建 0 error |

## 4. 副作用登记（高风险项）

- **读取**：`EmissionQueueComponent`（严格本 tick）、`IEmissionContentResolver`（内容域封口后的只读查表）、
  发射者的 `EntityFactionComponent`（缺失按 `Neutral`）。
- **写入**：只写 `EntitySpawnQueueComponent`（世界级队列，生产者只入队）；实体创建仍由
  `EntitySpawnOwner` 经 `EcsServerCommandBuffer` 在屏障一次播放。
- **顺序**：Preparation 段内 `ItemUseEmission → EmissionDrain → EntitySpawnRequest`。这不是风格选择：
  三条队列都按 tick 号严格排空，生成排空先跑会让请求停到下一次入队被清掉，并且**队列计数仍然正常**，
  所以顺序错了只能靠断言发现，不能靠观测。
- **失败**：内容缺失与发射者失效是逐条结果，不抛异常、不打断整帧；队列缺失仍是启动期缺陷（`Require` 抛）。
- **重复**：队列按 tick 排空一次，重复排空返回空；deferred ticket 的 discard/after-playback 各执行一次。

## 5. 未闭合

- 回执里的反射/吸血/击退仍无目标 owner 消费（计划 §6「仍未闭合」第一条，归组件协作问题清单 §2.6）。
  本轮不动它：`ReflectRatio`、`LifeStealRatio` 在内容与属性来源里都没有生产者，`DamagePayload.Knockback`
  也没有生产者传入非零值，先加提交路径只会造出"永远为零的效果链"。
- Server smoke（真实起服 + 客户端画面）未做，理由同既有长期未闭合项。
- `AttributeKind.ProjectilePenetrationLimit`、`ProjectileHitImmunityTicks` 两个键名仍带投射物语义，
  值语义已通用；改名属 Attributes 域，未在本轮改动。
- `EcsServerRegistrationOrder.Validate` 拿计划序与计划表比对，恒等成立：注册书写序与表不一致
  不会被它发现（真正生效的是表）。本轮按表改的顺序就是执行序，`Program.cs` 的书写序只是
  可读性对齐；要真正锁两端，需要让校验读取原始注册序列而不是 `OrderedRegistrations`。
