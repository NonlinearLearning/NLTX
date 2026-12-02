# Projectile AI 删除执行计划

| 项目 | 值 |
| --- | --- |
| 计划 ID | `PLAN-2026-11-28-PROJECTILE-AI-REMOVAL` |
| 状态 | `completed` |
| 日期 | 2026-11-28 |
| 策略 | `spec`：按依赖批次删除，每批构建并运行对应验证 |
| 目标 | 删除 Projectile 专属 AI、目标获取和 Movement 输出链，保留初始速度驱动的共享空间运动 |
| 关联问题清单 | [组件协作问题清单](../reviews/audits/2026-11-28-component-collaboration-problem-list.md) |
| 关联审计 | [新架构仍无法解决的组件协作模型审计](../reviews/audits/2026-11-28-unresolved-component-collaboration-audit.md) |

## 1. 变更边界

本计划删除 Projectile 专属 AI 子系统，而不是只删除一个系统文件。删除范围包括：

- `ProjectileAiMovementSystem`；
- Projectile 专属 `ProjectileMovementIntent`；
- Projectile AI 的行为目录、Profile、注册入口、直线/追踪行为实现；
- Projectile AI 快照 provider、contributors 和 `ProjectileTargetFact`；
- Projectile 目标获取系统及其只为 AI 服务的 `ProjectileTargetComponent`；
- Projectile 追踪能力组件、追踪 section、内容 reader 和相关组合参数；
- Projectile 内容中的 `behaviorId`、`profileId` 和 `homing` 字段；
- 生产注册键、DataFlow、RuntimeAccess 声明、GoldenProbe 和 Projectile 验证程序中的 AI 链路。

删除后，Projectile 的速度来源改为内容定义中的 `initialVelocity`，由实体组合装配为
`VelocityComponent`，再由现有 `SpatialSimulationCoordinatorSystem` 推进。Projectile 的碰撞、反弹、
穿透、伤害、免疫、寿命、终止、owner 和网络投影继续保留。

以下共享类型不能删除：

- `AiComponent`、`AiBehaviorSelectionComponent`、`AiSystem`、`AiEntitySystem`：NPC 仍使用；
- `VelocityComponent`、`MovementCapabilityComponent`、`MovementIntent`、`MovementAccess`：共享空间管线仍使用；
- `ProjectileOwnerComponent`、`ProjectileDispositionStateComponent`、`ProjectileTarget` 之外的 Projectile 生命周期/战斗组件。

## 2. 分批执行

### B0：冻结删除边界和验证基线

任务：

- 记录 Projectile AI 专属类型的全仓引用；
- 确认 `AiComponent` 和 `AiBehaviorSelectionComponent` 的 NPC 消费者；
- 确认 `VelocityComponent` 仍由 Projectile composition 装配并由 Spatial 消费；
- 保存当前 Projectile、LVCS、GoldenProbe 和 Server 的验证入口。

验收：

- 删除候选类型没有生产消费者遗漏；
- 共享 AI/NPC 类型不在删除列表；
- 删除后直线 Projectile 仍有非零 `initialVelocity` 的内容测试覆盖。

### B1：删除 Projectile AI 运行链

任务：

- 从组合根删除 `ProjectileBehaviorCatalog`、Projectile AI snapshot、AI entity system 和两个注册键；
- 从注册顺序、DataFlow、RuntimeAccess manifest、GoldenProbe 删除目标获取和 AI Movement 节点；
- 从 `ProjectileLifecycleSystem` 删除行为目录依赖、行为解析和 `AiComponent` 装配；
- 删除 `ProjectileAiMovementSystem`、`ProjectileTargetAcquisitionSystem` 及其 AI 专属类型。

验收：

- 生产源码不再出现 Projectile AI Movement、Projectile Target Acquisition 或 ProjectileMovementIntent；
- 生成 Projectile 不再因为缺失行为 Profile 被拒绝；
- 生成后的实体仍装配 `VelocityComponent`，由初始速度驱动空间移动。

### B2：收窄 Projectile 内容模型

任务：

- 从 `ProjectileBasicsSection`、`ProjectilePrototype` 和 `ProjectileBasicsReader` 删除行为选择字段；
- 删除 `ProjectileHomingSection`、`ProjectileHomingReader`、追踪能力组件和 `homing` 内容字段；
- 删除 `ProjectileCompositionParameters.MovementAcceleration` 及其唯一声明方；
- 更新 Projectile JSON 和 LVCS 验证。

验收：

- 内容 schema 不再要求或读取 `behaviorId`、`profileId`、`homing`；
- `initialVelocity` 成为运动内容的唯一 Projectile 专属输入；
- 直线、反弹、重力、液体、穿透等其余内容族仍能装配。

### B3：清理验证和文档

任务：

- 删除 Projectile 验证程序中 AI、目标获取、快照和 homing 专属断言；
- 保留并补充初始速度、Spatial 推进、碰撞和生命周期验证；
- 更新 Projectile README、相关审计/计划中的过时描述；
- 从问题清单中移除已解决的 ProjectileAiMovementSystem 问题，并保留 Projectile 命中回执等相邻未决项。

验收：

- `rg` 不再找到生产代码中的删除目标类型；
- Projectile、LVCS、GoldenProbe、Server 构建和运行验证通过；
- 文档不再声称 Projectile 有 AI Movement 或目标获取链。

## 3. 不在本轮处理

- 不删除共享 AI 框架或 NPC AI；
- 不改变 Projectile 的碰撞、穿透、Combat、免疫、生命周期和网络投影语义；
- 不处理 `ProjectileTileResolutionSystem` 未来是否需要收窄到 Spatial owner 的独立问题；
- 不处理 Combat 回执、Item/Inventory 原子性、Buff 来源身份或 DynamicPlan 执行器接线；
- 不为删除后的初始速度运动新建第二套 Projectile 运动系统。

## 4. 完成标准

- [x] 删除目标类型和注册键已从生产源码、测试和调度表移除；
- [x] Projectile 实体仍能由内容定义装配并用 `initialVelocity` 移动；
- [x] Projectile 碰撞、反弹、穿透、伤害、寿命和终止链路保持可用；
- [x] 共享 AI/NPC 路径构建通过；
- [x] Projectile、LVCS、GoldenProbe 和 Server 验证通过；
- [x] 计划状态更新为 `completed`，并记录命令、退出码、告警/错误数和产物路径。

## 5. 本轮验证记录

| 命令 | 结果 | 产物 |
| --- | --- | --- |
| `dotnet build src/NSSLC/Terraria.Components.csproj --no-restore --nologo --verbosity minimal` | 退出码 0；0 warning；0 error | `Build/bin/Terraria.Components/Debug/net10.0/` |
| `dotnet build src/NSSLC.Server/NSSLC.Server.csproj --no-restore --nologo --verbosity minimal` | 退出码 0；0 warning；0 error | `Build/bin/NSSLC.Server/Debug/net10.0/` |
| `dotnet build Test/Terraria.Components/Terraria.Projectile/Terraria.Projectile.csproj --no-restore --nologo --verbosity minimal` | 退出码 0；0 warning；0 error | `Build/bin/Terraria.Projectile/Debug/net10.0/` |
| `dotnet run --project Test/Terraria.Components/Terraria.Projectile/Terraria.Projectile.csproj --no-build --no-restore` | 退出码 0；全部 PASS | Projectile 初始速度、Spatial 被动推进、队列生成和终止 |
| `dotnet build Test/NSSLC.Server/Terraria.Server.Lvcs/Terraria.Server.Lvcs.csproj --no-restore --nologo --verbosity minimal` | 退出码 0；0 error；21 个既有 warning | `Build/bin/Terraria.Server.Lvcs/Debug/net10.0/` |
| `dotnet run --project Test/NSSLC.Server/Terraria.Server.Lvcs/Terraria.Server.Lvcs.csproj --no-build --no-restore` | 退出码 0；全部 PASS | Projectile 内容加载、初始速度和其余 section |

`NSSLC.Server` 单独构建为 0 warning；包含 WorldGeneration 的 LVCS 验证构建保留仓库已有的 21 个
外部 warning，未新增错误。
