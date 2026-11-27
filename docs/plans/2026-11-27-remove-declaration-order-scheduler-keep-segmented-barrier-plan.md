# 移除声明序协作系统、保留分段屏障与层级调度执行计划

文档 ID：PLAN-2026-11-27-REMOVE-DECLARATION-ORDER-SCHEDULER-KEEP-SEGMENTED-BARRIER

状态：draft，待变更审批与排期；本计划只描述迁移，不执行源码删除。

变更原文：

> 保留系统B删除系统A的的相关代码写一份移除计划

变更提出时间：2026-11-27

变更提出渠道：当前会话

建议等级：major。该变更替换 EcsServer 的生产执行边界，影响系统顺序、结构命令播放时机、启动门禁、验证项目和回滚方式。

## 1. 目标与最终状态

当前系统 A 是“注册声明序协作系统”：

    Program.BuildRegistrations
        -> EcsServer.Create(world, registrations)
        -> EcsServer.DeclareInOrder
        -> EcsDagExecutor<ComponentSystemType, EcsServerTickContext>
        -> 所有系统完成后 commands.Playback(World)

系统 B 是“分段屏障与层级调度系统”：

    EcsServerRegistrationOrder.DataFlow + 角色声明
        -> DagCompiler / DagLayering
        -> EcsSegmentCompiler
        -> EcsSegmentPlan
        -> EcsBarrierExecutor
        -> 唯一屏障 Playback

本计划的最终状态是：

1. 生产 EcsServer 必须接收有效的 EcsSegmentPlan<ComponentSystemType>；无计划的生产创建入口删除。
2. 生产 tick 只通过 EcsBarrierExecutor 执行，屏障由计划切分点决定。
3. 生产组合根恢复 BuildDefaultSegments、SelectScheduling 和 PartitionRoles 接线。
4. 默认模式恢复为 segmented；显式 NSSLC_ECS_SCHEDULING=compiled 时使用层级编译产出。
5. 结构写者与新实体读者通过 EcsBarrierContract.Validate 在启动期校验。
6. 删除系统 A 的声明序执行、无计划创建重载、忽略计划的兼容代码、tick 末尾兜底播放和对应兼容属性。
7. 保留系统 B 依赖的 EcsDagExecutor，因为它仍然是每个段内部的按序执行器；删除系统 A 不等于删除共享内层执行器。
8. EcsServerCommandBuffer 仍然是唯一结构命令通道；Playback 的公共 API 不改。

## 2. 当前证据与问题边界

当前生产组合根位于 src/NSSLC.Server/Program.cs，生产入口现在是：

    EcsServerRegistrationOrder.ValidateDataFlow(registrations);
    using EcsServer server = EcsServer.Create(ecsWorld, registrations);

当前 EcsServer 位于 src/NSSLC.Infrastructure/Scheduling/EcsServer.cs：

- 使用 DeclareInOrder 形成注册声明序；
- 直接创建并执行单个全局 EcsDagExecutor；
- 在 Update 中先执行全部系统，再在 tick 尾部调用 commands.Playback(World)；
- 保留带 EcsSegmentPlan 参数但实际忽略计划的兼容重载；
- 保留返回空段计时的兼容属性；
- 不调用 EcsBarrierContract。

系统 B 的基础设施文件仍在：

- src/NSSLC.Infrastructure/Scheduling/Dag/EcsSegmentPlan.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/EcsBarrierExecutor.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/EcsSegmentCompiler.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagCompiler.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagLayering.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagLayerPlan.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagNode.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagEdge.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagDiagnostic.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/DagSchedule.cs
- src/NSSLC.Infrastructure/Scheduling/Dag/EcsDagExecutor.cs

结构角色校验仍在 src/NSSLC.Infrastructure/Scheduling/EcsBarrierContract.cs，角色输入仍在 EcsServerSystemRegistration 的 StructurallyWrites 和 ReadsFreshEntities 属性中。

当前验证项目仍包含两类测试：

- Test/Terraria.Components/Terraria.Entity.Scheduling/Program.cs 同时覆盖计划/屏障和协作规则；
- Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/Program.cs 覆盖层级、段编译和屏障推导；
- Test/NSSLC.Server/Terraria.Server.GoldenProbe/Program.cs 复算生产 48 键、DataFlow、层级和屏障基线。

## 3. 删除、保留与恢复清单

### 3.1 删除系统 A 的生产执行代码

src/NSSLC.Infrastructure/Scheduling/EcsServer.cs：

- 删除 EcsServer 对 DeclareInOrder 作为生产排序权威的依赖；
- 删除直接持有并执行单个全局 EcsDagExecutor 的生产路径；
- 删除无计划 Create(world, registrations, bool ownsWorld) 重载；
- 删除带 ignoredPlan、但忽略计划并回落到声明序的兼容重载；
- 删除 _compatibilityPlan 字段；
- 删除 SegmentPlan、空 SegmentMilliseconds、空 DescribeSlowestSegments 等兼容属性；
- 删除 tick 末尾 if (!commands.IsPlayedBack) commands.Playback(World) 回退路径；
- 删除“所有系统完成后再提交”的 A 专用注释和 XML 契约。

src/NSSLC.Server/Program.cs：

- 删除 EcsServer.Create(ecsWorld, registrations) 调用；
- 删除 A 专用的声明序生产接线；
- 删除 A 专用的注册序金表校验，改为对实际选中的 B 计划校验；
- 删除 A 专用的“无分段调度”启动日志和说明。

### 3.2 恢复系统 B 的生产执行代码

src/NSSLC.Infrastructure/Scheduling/EcsServer.cs：

- 恢复 _segmentPlan、EcsBarrierExecutor 和屏障回调字段；
- 将带计划的 Create 重载设为生产入口；
- 用 EcsBarrierExecutor.Create(_segmentPlan, systemsByKey) 替换直接的全局 EcsDagExecutor.Create；
- 恢复计划覆盖校验；
- 恢复按段生成 OrderedRegistrations 和 OrderedRegistrationKeys；
- 恢复段前执行、唯一屏障、段后执行；
- 恢复屏障未执行失败，而不是 tick 尾部兜底播放；
- 恢复 EcsBarrierExecutor.LastFailureKey 的失败归因；
- 恢复真实 SegmentPlan、SegmentMilliseconds 和 DescribeSlowestSegments。

src/NSSLC.Server/Program.cs：

- 恢复 BuildDefaultSegments(registrations)；
- 恢复四段 segmented 计划：Preparation、Simulation、Commit 在屏障前，Projection 在屏障后；
- 恢复 SelectScheduling 的 DataFlow -> DAG -> Layering -> SegmentCompiler 链路；
- 恢复 PartitionRoles；
- 恢复 EcsBarrierContract.Validate(selected, writers, readers)；
- 将实际选中的计划传入 EcsServer.Create；
- 恢复 segmented/compiled 启动日志和模式选择；
- segmented 模式校验四段冻结序；
- compiled 模式打印层级、边、位移和屏障诊断。

### 3.3 必须保留的共享代码

以下代码不能因为删除系统 A 而删除：

- EcsDagExecutor：系统 B 的段内执行器；
- EcsServerCommandBuffer：结构变更的唯一缓冲通道；
- EcsServerRegistrationOrder.DataFlow：系统 B 的层级输入；
- EcsServerSystemRegistration.Reads/Writes：DataFlow 校验和层级输入；
- StructurallyWrites / ReadsFreshEntities：系统 B 的屏障角色输入；
- EcsCoordinationRule / EcsCoordinationRuleSet：协作契约类型；
- DagCompiler / DagLayering 及诊断类型：系统 B 的启动编译和验证基础设施。

EcsCoordinationRuleSet 是否加载到生产属于独立决策，本计划不把它与系统 A 的删除混为同一变更。

## 4. 批次计划

### B0：变更基线与运行状态冻结

动作：

1. 保存当前工作区状态和三份关键文件的局部 diff；
2. 记录当前声明序模式的服务器启动日志；
3. 记录当前 B 相关文件是否存在、生产是否接线；
4. 明确本次只处理系统 A -> 系统 B，保留其他未提交修改。

退出条件：

- 有当前生产日志；
- 有 Program.cs 和 EcsServer.cs 的当前 diff；
- 无任何源码删除。

### B1：先恢复 EcsServer 的 B 执行骨架

动作：

1. 恢复 _segmentPlan、EcsBarrierExecutor 和屏障回调字段；
2. 将带计划的 Create 重载设为生产入口；
3. 删除无计划创建重载和忽略计划的兼容重载；
4. 用 EcsBarrierExecutor.Create 替换直接的全局 EcsDagExecutor.Create；
5. 恢复计划覆盖校验；
6. 恢复按段生成执行序属性；
7. 恢复唯一屏障和未播放失败；
8. 删除 _compatibilityPlan 和空段计时兼容属性。

验证：

- EcsServer 相关项目构建；
- Terraria.Entity.Scheduling 中计划覆盖、屏障位置和失败归因测试；
- 检查不存在无计划生产创建调用。

### B2：恢复组合根的 B 计划来源

动作：

1. 在 Program.cs 恢复 BuildDefaultSegments；
2. 恢复四段 segmented 计划；
3. 恢复 SelectScheduling 的 DataFlow、DAG、Layering 和 SegmentCompiler 链路；
4. 恢复 PartitionRoles 和 EcsBarrierContract.Validate；
5. 生产使用 EcsServer.Create(ecsWorld, registrations, selectedPlan)；
6. 恢复 segmented/compiled 启动日志和模式选择；
7. 将金表校验绑定到 segmented 计划，将 compiled 差异绑定到位移报告。

验证：

- 默认启动日志包含 ecs.scheduling.roles；
- NSSLC_ECS_SCHEDULING=segmented 打印四段、屏障在第 3 段后；
- NSSLC_ECS_SCHEDULING=compiled 打印层数、边数、位移和 ecs.scheduling.adopted；
- 角色错位在启动期抛 BarrierViolation。

### B3：删除系统 A 的剩余兼容代码

动作：

1. 删除 DeclareInOrder 作为生产路径的实现；
2. 删除 A 专用的 tick 末尾 Playback；
3. 删除 A 专用的“声明序是权威”注释和 XML 文档；
4. 删除无计划 Create 重载；
5. 删除忽略计划的兼容重载和兼容属性；
6. 删除只为 A 保留的空计时/兼容字段；
7. 保留 EcsDagExecutor，确认它只被 EcsBarrierExecutor 使用。

静态判据：

- 生产没有 EcsServer.Create(world, registrations)；
- 没有 ignoredPlan 或 _compatibilityPlan；
- EcsServer.cs 没有 DeclareInOrder；
- EcsServer.cs 中 Playback 只位于屏障回调；
- EcsBarrierExecutor 是生产唯一的 EcsDagExecutor 消费者。

### B4：更新验证项目与测试意图

动作：

1. 保留并增强 Terraria.Scheduling.Layering 的纯算法和段编译测试；
2. 将 Terraria.Entity.Scheduling 中针对系统 A 的声明序和末尾播放断言删除或改为 B 契约断言；
3. 保留 B 的计划覆盖、空段拒绝、重复键拒绝、屏障恰好一次、屏障后结构写拒绝、角色错位启动失败、失败系统归因测试；
4. 更新 GoldenProbe，让生产模式和 compiled 基线都从 B 的实际接线计算；
5. 测试中不得继续把“带计划但被忽略”作为合法行为。

退出条件：

- 验证项目 PASS 行全部对应系统 B 语义；
- 不再存在只验证系统 A 的 tick 尾部兜底播放特征断言；
- 测试项目构建不依赖无计划兼容入口。

### B5：文档、入口与回滚收尾

动作：

1. 更新 src/NSSLC.Infrastructure/Scheduling/README.md，删除“生产尚未接入”和系统 A 的现状描述；
2. 将分段执行设计标为当前生效版本，或明确它已被系统 B 的最终接线修订；
3. 更新 docs/cr/，记录系统 A 删除、系统 B 恢复的实际文件和验证证据；
4. 更新当前计划状态、未闭合项和回滚点；
5. 不删除系统 A 的历史文档，历史记录改为 superseded/retired 并链接到本计划。

## 5. 关键不变量

### 5.1 执行与屏障

- 每个注册键在 B 计划中恰好出现一次；
- 每个注册键都有对应系统实例；
- 每 tick 只有一个生产 Playback；
- Playback 位于计划的 BarrierAfterSegmentIndex；
- 屏障前结构写者全部完成后才播放；
- 新实体读者只在屏障后运行；
- 未播放不得静默结束 tick；
- 屏障后结构写入必须失败。

### 5.2 顺序

- segmented 模式保持 48 键冻结序列；
- compiled 模式的每个位移必须有位移报告；
- 层内顺序保持声明序；
- 排序决定来自 DagLayering，不来自目录、文件行号或注册序回退；
- 生产不存在无计划执行入口。

### 5.3 共享依赖

- EcsDagExecutor 只作为 B 的段内执行器存在；
- EcsServerCommandBuffer 的公开语义不改变；
- Reads/Writes 表、结构角色和层级计划的来源保持单一；
- EcsCoordinationRuleSet 是否加载到生产属于独立后续决策。

## 6. 验证矩阵

### 静态验证

| 检查 | 预期 |
|---|---|
| 生产无 EcsServer.Create(world, registrations) | 0 命中 |
| 生产有带计划创建入口 | 至少 1 个组合根调用 |
| EcsBarrierExecutor 生产消费者 | EcsServer |
| EcsDagExecutor 直接生产消费者 | 0 个，除 B 内部持有 |
| A 的 ignored-plan 兼容成员 | 0 命中 |
| A 的 tick 末尾 Playback | 0 个生产命中 |

### 构建与验证命令

    dotnet build src/NSSLC.Server/NSSLC.Server.csproj --nologo --verbosity minimal
    dotnet build src/NSSLC.Infrastructure/Scheduling/NSSLC.Infrastructure.Scheduling.csproj --nologo --verbosity minimal
    dotnet build Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/Terraria.Scheduling.Layering.csproj --nologo --verbosity minimal
    dotnet build Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj --nologo --verbosity minimal
    dotnet build Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --nologo --verbosity minimal

    dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.Layering/Terraria.Scheduling.Layering.csproj --no-build --no-restore
    dotnet run --project Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj --no-build --no-restore
    dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --no-build --no-restore

所有构建产物、日志和验证输出写入 Build/bin/ 或 Build/runtime/。

### 真实启动验证

默认 segmented：

    $env:NSSLC_ECS_SCHEDULING='segmented'
    NSSLC.Server.exe src/World/科研.wld

预期日志包含：

    ecs.scheduling.roles mode=segmented writers=8 readers=4 barrierAfter=3 segments=4
    ecs.server.ready ...
    ecs.projectile.precheck admittedAuthorityRejected=0 ...

compiled：

    $env:NSSLC_ECS_SCHEDULING='compiled'
    NSSLC.Server.exe src/World/科研.wld

预期日志包含：

    ecs.scheduling.compiled ...
    ecs.scheduling.adopted mode=compiled ...
    ecs.scheduling.roles mode=compiled ...
    ecs.server.ready ...

两个模式都必须满足：

- stderr 为空；
- 服务器持续运行；
- 没有 ecs.server.failed；
- 没有 Playback 屏障错误；
- 投射物预检和 outbound 诊断持续产生；
- 输出写入 Build/runtime/。

## 7. 回滚方案

每个批次独立提交，回滚顺序与执行顺序相反：

1. B5 文档回滚；
2. B4 测试回滚；
3. B3 恢复 A 的兼容接口只允许作为紧急回退，不恢复生产默认路径；
4. B2 恢复生产计划选择；
5. B1 恢复 EcsServer 的段执行器；
6. B0 保留基线证据。

紧急回退目标是恢复系统 B 的最近一个通过验证的提交，而不是重新启用系统 A。若 B 无法启动，应停止服务器并回到最近一个已验证的 B 版本。

## 8. 风险与处理

| 风险 | 影响 | 处理 |
|---|---|---|
| 误删 EcsDagExecutor | B 无法执行段 | B1 明确保留，静态验证其唯一生产消费者为 EcsBarrierExecutor |
| 计划覆盖不完整 | 系统不运行或重复运行 | 构造期 ValidateCoverage + GoldenProbe |
| 结构写者角色遗漏 | 屏障后结构写、实体丢失 | EcsBarrierContract 启动拒绝 + 负向用例 |
| 旧测试继续调用忽略计划重载 | 测试假绿 | B4 删除兼容入口依赖，测试只使用真实 B 创建入口 |
| compiled 位移改变行为 | 玩法或网络行为变化 | 两模式真实启动、固定输入状态对照和投射物/网络诊断对照 |
| 生产规则集仍为 Empty | 协作规则未接入 | 本计划不假装关闭该问题，在 B5 文档中明确为独立后续项 |
| 当前工作区有无关未提交修改 | 回滚误伤其他任务 | 只修改本计划列出的调度文件，逐批检查 git diff --name-only |

## 9. 计划完成条件

本计划完成不等于所有系统行为已经证明等价。执行完成条件为：

1. 系统 A 的生产入口、直接执行器、tick 末尾播放和兼容接口删除；
2. 系统 B 成为 EcsServer 的唯一生产执行路径；
3. segmented 和 compiled 两种模式都能构建、验证并真实启动；
4. B 的屏障和角色契约负向用例通过；
5. 生产日志显示 B 的计划、屏障和层级诊断；
6. 文档和测试不再把 A 当作当前系统；
7. 所有证据记录在 Build/runtime/ 和对应 docs/cr/；
8. 每个批次有独立回滚点。

执行前必须确认本重大变更的范围、排期和是否允许删除系统 A 的公开/兼容创建入口；本文件本轮只作为待审批执行计划。

## 10. 本轮执行记录

2026-11-27 已按 `spec` 方略完成 B1–B4 的实现与验证：

- `EcsServer` 已恢复为 `EcsSegmentPlan` + `EcsBarrierExecutor` 的生产执行边界；
- 生产组合根已恢复 segmented/compiled 计划选择、角色分区和 `EcsBarrierContract.Validate`；
- 无计划创建、忽略计划兼容重载、声明序生产执行和 tick 末尾回退播放已从生产 `EcsServer` 路径移除；
- `EcsDagExecutor` 保留为分段执行器的段内按序执行器；
- segmented 真实启动打印 `ecs.scheduling.roles mode=segmented writers=8 readers=4 barrierAfter=3 segments=4`；
- compiled 真实启动打印 `ecs.scheduling.adopted`，基线为 48 节点、66 条边、11 层、屏障在第 10 层前、覆盖率 92%；
- `Terraria.Entity.Scheduling`：31/31 PASS；
- `Terraria.Scheduling.Layering`：24/24 PASS；
- `Terraria.Server.GoldenProbe`：7/7 PASS；
- `NSSLC.Server` 构建：exit 0，0 错误；构建产物位于 `Build/bin/NSSLC.Server/Debug/net10.0/`；
- segmented/compiled 真实服务器冒烟均到达 `ecs.server.ready`，stderr 为空，投射物预检无权威拒绝。

本轮没有把 `EcsCoordinationRuleSet` 从 `Empty` 改成生产规则集；该项仍是独立后续决策。compiled 模式的 42/48 位移也只完成了启动和静态基线验证，尚未完成逐 tick 玩法状态等价证明。

当前分支：`feat/plan-2026-11-27-scheduler-b`。过程任务和 checkpoint 位于 `.agent-workplace/`，不作为业务提交产物。

