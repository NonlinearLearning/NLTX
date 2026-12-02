# CR-2026-12-02 Projectile/System 冗余设计清理（B1–B5 完成）

**文档 ID**：CR-2026-12-02-projectile-system-redundancy-cleanup
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-12-02
**上游**：[清理计划](../../.agent-workplace/docs/plan/2026-12-02-projectile-system-redundancy-cleanup.md)（工作区外文档，随代码分发时可能不包含）

## 1. 一句话

移除投射物配方与组合里的冗余访问面，并把两处"缺了就静默失效"的契约变成构造期失败：
配方 Sections 改成真只读视图，液体交互能力从"启用才要"升为空间协调器的无条件前置项，
同时删掉无仓内调用点的两个 `internal` 目录成员、冗余参数属性与过期取整派生值。

## 2. 改了什么

| 批次 | 落点 | 变化 |
| --- | --- | --- |
| B1 | `Projectile/System/ProjectileRecipe.cs` | `Sections` 改为 `Array.AsReadOnly` 包装的属性；底层数组仍私有，写面消失 |
| B1 | `Projectile/System/ProjectileComposition.cs` | `LiquidInteractionCapabilityComponent` 进 `SpatialPrerequisiteTypes`，无条件校验；`LiquidContactComponent` 仍只在 `LiquidEnabled` 时要求 |
| B2 | `Projectile/System/ProjectileCatalog.cs` | 删除 `internal EntityDefinitions` 与 `internal GetEntityDefinition(ProjectileId)`；`_entityDefinitions` 与 `TryResolve(EntityId, …)` 保留 |
| B2 | `Projectile/System/ProjectileCompositionParameters.cs` | 删除 `AffectedLiquids` 属性与赋值；`DeclareLiquid` 的启用态类别校验保留 |
| B3 | `Projectile/System/ProjectileBasicsSection.cs` | 删除 `PixelWidth` / `PixelHeight` 与构造期取整；`ColliderWidth` / `ColliderHeight` 注释改为当前用途 |
| B3 | `NSSLC.Server/Content/Projectile/ProjectileBasicsReader.cs` | 注释删掉"取整由 section 单点派生"的过期说法 |
| 收尾 | `Projectile/System/ProjectileCatalog.cs` | `TryResolve(string, …)` 的 `out` 局部变量改为可空标注，消掉 CS8600 |
| 文档 | `Projectile/README.md` | 液体族装配结果区分"恒挂能力 / 启用才挂接触"；补只读 Sections 与无条件前置项说明 |
| B5 | `Test/Terraria.Components/Terraria.Projectile/Program.cs` | 新增 7 项断言（`recipe-sections-not-a-writable-array`、两条 `catalog-resolves-*`、`composition-requires-liquid-capability`、`disabled-liquid-keeps-capability-without-contact`、`enabled-liquid-flags-come-from-section`、`collider-keeps-fractional-content-size`） |
| B5 | `Test/NSSLC.Server/Terraria.Server.Lvcs/Program.cs` | 新增 `projectile-arrow-liquid-capability`，钉住真实内容加载后的能力组件与类别 |

## 3. 判据与证据

| 判据 | 结果 | 证据 |
| --- | --- | --- |
| Sections 不能被强转成数组替换元素 | 成立 | `recipe-sections-not-a-writable-array`：`type=ReadOnlyCollection\`1 rejected=True` |
| 省略液体能力在组合阶段失败并点名缺失类型 | 成立 | `composition-requires-liquid-capability`：`…is missing required components: LiquidInteractionCapabilityComponent.` |
| 关闭液体仍保留能力、不挂接触状态 | 成立 | `disabled-liquid-keeps-capability-without-contact` |
| 液体组件的 flags 与内容一致 | 成立 | `enabled-liquid-flags-come-from-section`：`enabled=True flags=Water, Lava` |
| 真实内容加载后能力组件齐备 | 成立 | `projectile-arrow-liquid-capability`（LVCS） |
| 编目仍按定义 id 解析、按内容 id 解析 | 成立 | `catalog-resolves-paired-composition-by-entity-id`、`catalog-resolves-content-id-to-entity-id` |
| 碰撞体保留小数尺寸 | 成立 | `collider-keeps-fractional-content-size`：`<7.5, 9.25>` |
| 删除成员无仓内悬空引用 | 成立 | `grep` 对 `EntityDefinitions`、`GetEntityDefinition`、`PixelWidth\|PixelHeight`、参数 `AffectedLiquids` 零命中（仅剩 section/组件的同名成员） |
| 生产与验证构建 | 成立 | 见 §5 |

## 4. B4 公开 API 审核决定

审核问题与结论。先核实的前提事实：`dotnet msbuild src/NSSLC/Terraria.Components.csproj -getProperty:IsPackable`
返回 `IsPackable=true`、`PackageId=Terraria.Components`，即该程序集在 SDK 默认语义下**是可打包的**；
仓库内没有任何 `dotnet pack`、`PublishUrl` 或 `GeneratePackageOnBuild` 配置，也没有对外发布流程记录。
结论：既不能证明"绝不外发"，也不能证明"有外部消费方"——仓内零调用点**不构成**可删证明，
按计划 §5「外部使用情况未知时保留 API」处置。

逐项核实后的仓内读取情况（`grep` 排除 `Build/`，把验证程序的读取计为仓内消费者）：

| 候选 | 仓内读取者 | 决定 | 理由 |
| --- | --- | --- | --- |
| `ProjectileRecipe.CreateComposition()` | 0 | 保留 | 唯一完全无仓内调用点的公开成员；外部是否有影子对照用途未知，按计划 §5「外部使用情况未知时保留 API」 |
| `ProjectileBasicsSection.LifetimeTicks` | 0（读者读的是 `ProjectilePrototype.LifetimeTicks`，另一个类型） | 保留 | 公开内容查询面，与同族 `ExtraUpdates` / `InitialVelocity` 一致；收缩未获批准 |
| `ProjectileBasicsSection.ColliderWidth` / `ColliderHeight` | 0 | 保留，注释修正 | 原注释声称"供生成请求构造碰撞体组件"，该路径已不存在；实际值仍用于本类型构造 `ColliderComponent`。注释改为如实描述，getter 本身保留 |
| `ProjectileGravitySection.Strength` / `MaximumFallSpeed` | 0（`ProjectileGravityReader` 读的是原型同名字段） | 保留 | 公开内容查询面；收缩未获批准 |
| `ProjectileGravitySection.Enabled`、`ProjectileLiquidSection.Enabled` / `AffectedLiquids`、`ProjectileBounceSection` 四个参数、`ProjectilePenetrationSection` 的 `MaximumHits` / `IsUnlimited` | 有（LVCS 验证程序 `VerifyProjectileContent` 按族读） | 保留 | 已有仓内消费者，删除会直接打穿验证 |
| `ProjectileSectionContext.Id` 与两个接口方法的 context 参数 | 0（只有构造与签名实现） | 保留 | `IProjectileSection` 是公开扩展点：LVCS 的 `ProbeFamilySection` 与真实 readers 都按该签名实现；去掉 context 会破坏外部实现 |

结论：B4 **完成审核，不收缩公开 API**。按计划 §2 与 §5，仓外使用未知时保留公开签名；`IProjectileSection` 的 context 输入继续作为扩展契约。以后如需删除这些 API，应由维护者明确批准并单独评估兼容版本与迁移安排。`Recipe` 缺少 Liquid Section 时早期失败已执行，并由 `composition-requires-liquid-capability` 锁定。

## 5. 构建与验证证据

以下为源码定稿后**逐条重跑**的结果（每条验证先构建再以 `--no-build` 运行，避免用旧 dll 假绿）：

| 命令 | 退出码 | 警告 / 错误 | 产物 |
| --- | --- | --- | --- |
| `dotnet build src/NSSLC/Terraria.Components.csproj` | 0 | 0 / 0 | `Build/bin/Terraria.Components/Debug/net10.0/Terraria.Components.dll` |
| `dotnet build src/NSSLC.Server/NSSLC.Server.csproj` | 0 | 0 / 0 | `Build/bin/NSSLC.Server/Debug/net10.0/NSSLC.Server.dll` |
| `dotnet build Test/Terraria.Components/Terraria.Projectile/Terraria.Projectile.csproj` | 0 | 0 / 0 | `Build/bin/Terraria.Projectile/Debug/net10.0/Terraria.Projectile.dll` |
| `dotnet run --project Test/Terraria.Components/Terraria.Projectile --no-build --no-restore` | 0 | 43 项 PASS / 0 FAIL | — |
| `dotnet build Test/NSSLC.Server/Terraria.Server.Lvcs/Terraria.Server.Lvcs.csproj` | 0 | 0 / 0 | `Build/bin/Terraria.Server.Lvcs/Debug/net10.0/Terraria.Server.Lvcs.dll` |
| `dotnet run --project Test/NSSLC.Server/Terraria.Server.Lvcs --no-build --no-restore` | 0 | 74 项 PASS / 0 FAIL | — |

说明：`dotnet build src/NSSLC.Server -t:Rebuild` 的全量重编仍会暴露 48 条既有警告，
全部落在 `NSSLC.WorldGeneration`（38）与 `NSSLC.Network`（10），与本计划无关。
`Terraria.Components` 原有的 CS8600（`ProjectileCatalog.cs` 的 `out` 局部变量）已在本轮顺手修正，
因此四个增量构建均为 0 警告 / 0 错误。
未执行全解决方案 Rebuild 作为验收手段，遵循
[构建与验证约束](../../Context/项目约束/构建与验证约束.md)。

## 6. 收尾状态

B1–B5 已完成，目标构建与验证于 2026-12-02 复验通过，本轮范围关闭。其他项目在全量 Rebuild 中出现的既有警告不属于本计划目标，留待对应项目的独立清理轮次。
