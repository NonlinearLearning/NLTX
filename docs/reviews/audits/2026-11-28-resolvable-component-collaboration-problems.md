# 组件协作新架构可以解决的问题清单

| 项目 | 值 |
| --- | --- |
| 审计 ID | AUDIT-2026-11-28-RESOLVABLE-COMPONENT-COLLABORATION |
| 状态 | partially-closed（Projectile AI 删除已完成；其余条目仍为只读整理） |
| 日期 | 2026-11-28 |
| 范围 | 组件身份、组件组合、owner、RuntimeAccess、协作 DAG、AI 输出、Movement、Combat、Item、Inventory、Buff、Life、World interaction、TileEntity |
| 关联 CR | [CR-2026-11-27 组件复合数据与意图融合](../../cr/CR-2026-11-27-component-data-transfer-boundary.md) |
| 关联设计 | [Scheduling 组件协作子 DAG 与运行时读写端口设计](../../architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md) |
| 关联审计 | [新架构仍无法解决的组件协作模型审计](2026-11-28-unresolved-component-collaboration-audit.md) |
| 证据方式 | 5 个只读分区的源码检索、调用链核对和 owner/读写边界审计 |
| 源码变更 | 无 |

## 1. 使用口径

这里的“可以解决”指当前组件协作架构能够提供明确的承接方式：

- 直接解决：已有组件、请求/结果端口、owner 或调度模型已经能表达并约束；
- 间接解决：需要为现有组件补一个窄的请求、事实、结果或版本契约，仍属于组件协作边界；
- 迁移未完成：架构已有承接点，但生产代码或注册表还没有全部接线，不能写成已完成。

本清单只讨论组件之间如何组合、读取、写入和提交。以下内容排除：

- TCP/队列背压、ACK、传输重放、帧排序和协议注册栈；
- WorldStorage、WorldGen、文件 I/O、后台线程和 shutdown join；
- AI runtime 的 Planner、Context、Binding 的 Stop、Detach、Dispose 生命周期；
- Profile 参数实例化、外部世界存储内部事务和网络快照历史；
- 组件协作之外的业务规则实现。

一次性读取多个组件形成调用内不可变事实快照，只要不跨 tick 保存为权威副本，就属于允许的查询输入。

## 2. 直接可承接的问题

### 2.1 组件身份、存储类别和 owner 不稳定

组件/类型：

- ComponentId、ComponentDescriptor、ComponentCatalog；
- ComponentOwner、ComponentStorageKind；
- MovementIntent、LocationComponent、VelocityComponent；
- 各类 RequestValue 和 ResultValue 队列组件。

源码：

- src/NSSLC.Infrastructure/Scheduling/SchedulingIdentity.cs
- src/NSSLC.Infrastructure/Scheduling/ComponentCatalog.cs
- src/NSSLC.Server/Registration/SchedulingRuntimeCatalog.cs

可解决的问题：

- 同一组件在不同协作组中重复登记不同身份；
- 运行时 C# 类型、组件语义身份和实体身份混用；
- 实体值、请求值、结果值和世界值没有分类；
- 多个系统都把同一组件当作自己的可变状态；
- 删除组件后复用旧索引；
- 组件 owner 与 RuntimeRead/RuntimeWrite 能力没有绑定。

解决机制：

- ComponentCatalog 对 ComponentId、名称、运行时类型、schema version 和 owner 去重；
- 删除组件保留 tombstone，旧 ID 不复用；
- ComponentStorageKind 区分 EntityValue、WorldValue、RequestValue 和 ResultValue；
- catalog seal 后禁止组件身份漂移；
- 协作组只能引用目录中已经存在的组件身份。

目录解决“组件是什么、谁负责、允许怎样访问”，不负责把组件装到实体上。

### 2.2 组件、节点、边和读写声明没有统一协作契约

类型：

- CollaborationGroupManifest；
- CollaborationGroupCatalog、StaticDAG、StaticDagNode；
- EcsServerSystemRegistration；
- FreshReads、ProducedWrites、RuntimeReads、RuntimeWrites。

源码：

- src/NSSLC.Infrastructure/Scheduling/CollaborationGraph.cs
- src/NSSLC.Infrastructure/Scheduling/EcsServerSystemRegistration.cs
- src/NSSLC.Server/Registration/SchedulingRuntimeCatalog.cs

可解决的问题：

- 文件顺序或注册顺序被误当成组件数据依赖；
- 生产者和消费者没有显式数据边；
- 读写组件不属于所属协作组；
- 未知组件、未知节点、重复节点、重复/反向边和环没有在启动阶段拒绝；
- 不同 owner 写同一组件而没有诊断；
- 本 tick 新鲜值和普通 RuntimeRead 被混为一种依赖。

解决机制：

- manifest 同时登记 Components、Nodes、Edges、FreshReads、ProducedWrites、RuntimeReads 和 RuntimeWrites；
- StaticDAG.Compile 验证节点/组件/边闭合、环、owner 冲突和访问声明；
- GraphHash 与 PlanVersion 使契约变化可诊断；
- FreshReads/ProducedWrites 表达本 tick 生产消费关系，RuntimeReads/RuntimeWrites 表达访问权限。

### 2.3 未声明、越权、缺组件或死实体访问没有稳定拒绝

类型/组件：

- RuntimeAccessDeclaration、EcsRuntimeAccessFrame、IEcsRuntimeAccess、EcsRuntimeAccessException；
- MovementIntent、LocationComponent、VelocityComponent。

源码：

- src/NSSLC.Infrastructure/Scheduling/EcsRuntimeAccessFrame.cs
- src/NSSLC.Infrastructure/Scheduling/EcsServerTickContext.cs
- src/NSSLC.Infrastructure/Scheduling/EcsServer.cs
- src/NSSLC/Share/Physics/SpatialSimulation/SpatialSimulationCoordinatorSystem.cs

可解决的问题：

- 系统直接通过 World API 写未声明组件；
- 组件缺失时用默认值静默继续；
- 已销毁实体仍被旧系统写入；
- 访问跨越 tick、旧计划或已失效的访问帧；
- 结构 Add/Remove 被伪装成普通值写入；
- 错误无法定位到节点、组、组件和 tick。

解决机制：

- Read/Write 检查目录能力、RuntimeReads/RuntimeWrites、World、实体存活和组件装配；
- 结构变更不经过值访问端口；
- 访问帧失效后拒绝继续读写；
- 诊断携带 NodeId、GroupId、ComponentId、Entity、Tick 和 PlanVersion；
- Spatial 路径可通过 context.AccessFrame.TryRead 读取 MovementIntent。

该端口主要覆盖已装配的 unmanaged 值组件；集合、外部 Store 和 I/O 仍由所属领域 API 管理。

### 2.4 MovementIntent 存在多个隐式写者和不确定的最后写入者

组件/类型：

- MovementIntent、MovementIntentSource；
- IMovementAccess、MovementAccess；
- MovementWriteResult、MovementArbitrationState；
- MovementIntentOwnerSystem。

源码：

- src/NSSLC/Share/Physics/Movement/Command/MovementIntent.cs
- src/NSSLC/Share/Physics/Movement/System/MovementAccess.cs
- src/NSSLC/Share/Physics/Movement/System/MovementRuntimeAccess.cs
- src/NSSLC/Share/Physics/Movement/System/MovementIntentOwnerSystem.cs
- src/NSSLC/Player/PlayerInputRequestSystem.cs
- src/NSSLC/Npc/NpcMovementIntentSystem.cs
- src/NSSLC/Projectile/ProjectileTileResolutionSystem.cs

可解决的问题：

- Player、NPC 和 ExternalForce 各自直接写 MovementIntent；
- AI、碰撞反弹和输入依赖调用顺序决定结果；
- Dictionary 或 Arch 查询顺序成为裁决依据；
- 被优先级淘汰、过期 tick、死实体和缺失 Movement 组件没有明确结果。

解决机制：

- 所有生产者调用 IMovementAccess.Write；
- Movement owner 按 Priority、SourceRank、StableNodeOrder 和 AccessSequence 确定性裁决；
- 写入返回 Applied、RejectedByPriority、StaleTick、InvalidEntity 或 MissingMovementIntent；
- Spatial 只读取最终裁决的 Movement 值并提交位置/速度。

当前边界：Projectile AI Movement producer 已删除；ProjectileTileResolutionSystem 仍有直接写 VelocityComponent 的路径，MovementIntent 的单一 owner 与所有速度写入归 Spatial owner 仍需继续收敛。

### 2.5 AI 快照变成跨 tick 的复合权威状态

组件/类型：

- AiSnapshot、IAiSnapshotProvider、AiRequirements、AiBehaviorDeclaration；
- LocationComponent、VelocityComponent；
- NpcAiMovementFact、NpcAiTargetFact、NpcAiLifeFact、NpcAiWorldFact。

源码：

- src/NSSLC/Share/AI/System/AiSnapshot.cs
- src/NSSLC/Share/AI/Query/IAiSnapshotProvider.cs
- src/NSSLC/Share/AI/System/AiRequirements.cs
- src/NSSLC/Share/AI/System/AiBehaviorDeclaration.cs
- src/NSSLC/Npc/System/NpcAiSnapshotProvider.cs
- src/NSSLC/Npc/System/NpcAiSnapshotContributors.cs

可解决的问题：

- 为了让 AI 读取多个组件而新增跨 tick 的 AI 聚合组件；
- 同一个事实由多个 contributor 重复声明；
- 行为声明读取 provider 没有投影的事实；
- 缺少输入组件时用默认值掩盖准入错误。

解决机制：

- contributor 分别读取来源组件，只生成调用内不可变事实；
- AiSnapshot 不附着实体、不持有 World、不作为写入口；
- provider 用 FactTypes 唯一性检查防止重复来源；
- AiRequirements 和 AiBehaviorDeclaration.Reads 对齐行为需求与可投影事实；
- 缺失事实或组件时拒绝计算。

### 2.6 AI 输出同时携带 Movement、Combat 或 Projectile 生命周期语义

组件/类型：

- NpcAiIntent、NpcBehaviorStateComponent、NpcAiIntentCommitTable；
- AiBehaviorSelectionComponent、ProjectileDispositionStateComponent；
- MovementIntent、CombatAttackIntentQueueComponent。

源码：

- src/NSSLC/Npc/Command/NpcAiIntent.cs
- src/NSSLC/Npc/Component/NpcBehaviorStateComponent.cs
- src/NSSLC/Npc/System/NpcAiIntentCommitTable.cs
- src/NSSLC/Npc/NpcBehaviorStateSystem.cs
- src/NSSLC/Npc/NpcMovementIntentSystem.cs
- src/NSSLC/Share/AI/BasicFramework/Examples/ExampleAiIntent.cs

可解决的问题：

- 一个 AI 结果同时携带移动、攻击、目标版本和生命周期字段；
- NPC 行为状态直接包含移动速度或 Combat 请求；
- Movement owner 需要理解 AI 的目标、Projectile 生命周期或 Combat 语义。

解决机制：

- NPC NpcAiIntent 只提交 NpcBehaviorStateComponent；
- NpcMovementIntentSystem 从行为状态和运动事实计算 Movement 输出；
- Combat 进入 CombatAttackIntentQueueComponent，由 Combat owner 解析；
- 选择、资格、目标和 Movement 各自保存自己的语义，不互相复制。

BasicFramework 的 ExampleAiIntent 仍是待收窄的示例 union；Projectile AI 侧已不再保留对应的专属输出契约。

### 2.7 Projectile 目标获取、AI 事实和 Movement 输入混在一起（已退役）

组件/类型：

- ProjectileTargetComponent、ProjectileTargetFact；
- ProjectileOwnerComponent、ProjectileHomingCapabilityComponent；
- ProjectileMovementIntent；
- ProjectileTargetAcquisitionSystem、NearestEntityQuery。

源码：

- src/NSSLC/Projectile/Component/ProjectileTargetComponent.cs
- src/NSSLC/Projectile/ProjectileTargetAcquisitionSystem.cs
- src/NSSLC/Projectile/System/ProjectileTargetFact.cs
- src/NSSLC/Projectile/System/ProjectileAiSnapshotContributors.cs
- src/NSSLC/Share/Entity/Query/NearestEntityQuery.cs

Projectile 专属目标获取、AI 事实和 Movement 输入链已随 Projectile AI 删除批次移除；该条不再代表当前生产代码问题。

可解决的问题：

- 目标选择系统同时解释 AI 和移动；
- 目标句柄/revision 被复制到 Movement request；
- Movement owner 需要理解 Projectile target 语义；
- 目标获取和 AI 结果产生第二个目标写者。

解决机制：

- ProjectileTargetAcquisitionSystem 是目标组件唯一获取/重定向写者；
- provider 把目标组件投影为调用内 ProjectileTargetFact；
- ProjectileMovementIntent 只传速度，不携带 target/revision；
- 协作图显式表达 target 写入 → AI 读取 → Movement 输出。

### 2.8 NPC 行为状态和 Movement 状态互相污染

组件/类型：

- NpcBehaviorStateComponent、NpcAiIntent；
- MovementIntent、GroundingComponent、VelocityComponent；
- NpcAiIntentCommitTable、NpcMovementIntentSystem。

源码：

- src/NSSLC/Npc/Component/NpcBehaviorStateComponent.cs
- src/NSSLC/Npc/Command/NpcAiIntent.cs
- src/NSSLC/Npc/System/NpcAiIntentCommitTable.cs
- src/NSSLC/Npc/NpcBehaviorStateSystem.cs
- src/NSSLC/Npc/NpcMovementIntentSystem.cs

可解决的问题：

- AI 阶段、冷却和行为槽与目标速度、跳跃冲量混在一个组件；
- Movement 系统直接解释 AI 复合输出；
- Combat 反馈、行为状态和 Movement 之间出现隐式写者。

解决机制：

- NpcAiIntentCommitTable 只把 AI intent 映射到行为状态；
- NpcBehaviorStateComponent 保存阶段、tick、冷却和状态槽；
- NpcMovementIntentSystem 读取状态、Grounding 和 Velocity，再调用 MovementAccess；
- Combat 反馈若修改行为状态，必须作为显式目标域输入并纳入仲裁。

### 2.9 实体能力通过继承对象或共享可变组件表达

组件/类型：

- EntityIdentityComponent、EntityDefinition、EntityBuilder、EntityComponentSet；
- PlayerEntityDefinition、NpcEntityDefinition；
- AiComponent、AiBehaviorSelectionComponent、LifeComponent、LocationComponent、VelocityComponent。

源码：

- src/NSSLC/Share/Entity/Component/EntityIdentityComponent.cs
- src/NSSLC/Share/Entity/System/Entity.cs
- src/NSSLC/Share/Entity/System/EntityBuilder.cs
- src/NSSLC/Share/Entity/System/EntityComponentSet.cs
- src/NSSLC.Server/Registration/PlayerEntityDefinition.cs
- src/NSSLC.Server/Registration/NpcEntityDefinition.cs

可解决的问题：

- Player/NPC/Projectile 通过大继承对象共享运行时状态；
- EntityDefinition 携带实体实例的可变组件；
- 多个实体共享同一个可变组件实例；
- 实体能力只能靠类型判断；
- 定义中重复安装组件或缺少必需组件。

解决机制：

- definition 保存不可变 component factory、required types 和 AI 声明；
- 每次 CreateComponents 生成独立组件实例；
- EntityBuilder.Add/Require/Build 拒绝重复和缺项；
- Player、NPC、Projectile 由能力组件组合表达；
- ComponentCatalog 负责语义登记，EntityDefinition 负责实际装配。

### 2.10 结构变更绕过统一屏障，值访问和 Add/Remove 混在一起

组件/类型：

- EcsServerCommandBuffer；
- ArchEntityDefinitionHost；
- EcsServerEntityCreationTicket；
- EntitySystem；
- EntitySpawnFactQueueComponent、EntitySpawnedFact。

源码：

- src/NSSLC.Infrastructure/Scheduling/EcsServerCommandBuffer.cs
- src/NSSLC/Share/Entity/System/ArchEntityHost.cs
- src/NSSLC.Server/Registration/EcsServerEntityCreationTicket.cs
- src/NSSLC/Share/Entity/EntitySystem.cs
- src/NSSLC/World/ComponentSystem/EntitySpawn/EntitySpawnSystem.cs
- src/NSSLC/World/ComponentSystem/EntitySpawn/Component/EntitySpawnFactQueueComponent.cs

可解决的问题：

- 系统通过 RuntimeAccess 直接 Add/Remove 组件；
- deferred entity 在 playback 前被当作 live entity；
- 结构写者没有唯一屏障；
- 创建失败后残留句柄或 spawn fact；
- 销毁后旧组件关系继续被读取。

解决机制：

- Create/Add/Remove/Destroy 统一进入 EcsServerCommandBuffer；
- deferred ticket 在 playback 后解析真实 Arch entity；
- after-playback callback 绑定 live entity，discard callback 清理失败路径；
- StructurallyWrites/ReadsFreshEntities 与屏障分开结构写节点和新实体读节点；
- RuntimeAccess 保持值读写职责。

### 2.11 World interaction 通过复合对象直接越过 World owner

组件/类型：

- WorldInteractionCapabilityComponent；
- WorldInteractionRequestComponent；
- WorldInteractionResultComponent；
- WorldInteractionSystem、WorldInteractionAccess；
- IWorldTileReader、IWorldInteractionWorld。

源码：

- src/NSSLC/World/Component/WorldInteractionCapabilityComponent.cs
- src/NSSLC/World/Component/WorldInteractionRequestComponent.cs
- src/NSSLC/World/Component/WorldInteractionResultComponent.cs
- src/NSSLC/World/WorldInteractionSystem.cs
- src/NSSLC/World/Query/IWorldTileReader.cs
- src/NSSLC/World/System/WorldInteractionWorld.cs

可解决的问题：

- 其他域把 WorldRuntime、tile map 或文件句柄塞进实体组件；
- 调用方直接修改 World tile；
- 请求没有实体作用域、权限、tick 或结果关联；
- capability 与实际请求分散在隐式状态里。

解决机制：

- 实体只安装 capability 并写短生命周期 request；
- request 携带 operation、coordinate、tick 等目标域字段，不携带 tile map 或 Arch 引用；
- WorldInteractionSystem 是唯一请求消费者和结果写者；
- capability、World scope、alive 和 request tick 在提交点校验；
- result 通过 requestId/tick 返回拒绝或成功。

这里解决的是组件协作边界；WorldRuntime 内部 dense storage、锁和持久化事务不属于本清单。

### 2.12 TileEntity 请求、结果和持久状态互相越权

组件/类型：

- WorldTileEntityRequestQueueComponent；
- WorldTileEntityResultQueueComponent；
- WorldTileEntityRequest、WorldTileEntityResult；
- WorldTileEntityRequestSystem、WorldTileEntityStore；
- WorldChestState、WorldSignState。

源码：

- src/NSSLC/World/ComponentSystem/TileEntity/Component/WorldTileEntityRequestQueueComponent.cs
- src/NSSLC/World/ComponentSystem/TileEntity/Component/WorldTileEntityResultQueueComponent.cs
- src/NSSLC/World/ComponentSystem/TileEntity/Command/WorldTileEntityRequest.cs
- src/NSSLC/World/ComponentSystem/TileEntity/System/WorldTileEntityResult.cs
- src/NSSLC/World/ComponentSystem/TileEntity/System/WorldTileEntityRequestSystem.cs
- src/NSSLC/World/ComponentSystem/TileEntity/System/WorldTileEntityStore.cs
- src/NSSLC/World/ComponentSystem/TileEntity/System/WorldChestState.cs
- src/NSSLC/World/ComponentSystem/TileEntity/System/WorldSignState.cs

可解决的问题：

- Communication、UI 或其他域直接持有并修改 TileEntityStore；
- Chest、Sign 和其他 TileEntity 各自实现一套请求入口；
- 箱子打开状态存在多个 session owner；
- 告示牌文本校验散落在协议适配器；
- 请求完成后没有逐请求 result。

解决机制：

- 外部域只 enqueue WorldTileEntityRequest；
- WorldTileEntityRequestSystem 唯一 drain 请求、调用 Store 并发布 result；
- WorldChestState._openedBy 作为唯一打开 lease owner；
- WorldSignState 统一规范化和长度校验；
- ECS 只承载 request/result，持久化记录留在专用 Store。

### 2.13 Combat 攻击意图绕过 Combat owner 直接修改目标

组件/类型：

- CombatAttackIntent、CombatAttackIntentQueueComponent；
- CombatDamageRequestQueueComponent、CombatDamageResultQueueComponent；
- LifeComponent；
- CombatAttackRequestSystem、CombatDamageRequestSystem；
- CombatDamageSystem、DamageCommitSystem。

源码：

- src/NSSLC/Share/Combat/Command/CombatAttackIntent.cs
- src/NSSLC/Share/Combat/Component/CombatAttackIntentQueueComponent.cs
- src/NSSLC/Share/Combat/Component/CombatDamageRequestQueueComponent.cs
- src/NSSLC/Share/Combat/Component/CombatDamageResultQueueComponent.cs
- src/NSSLC/Share/Combat/Component/LifeComponent.cs
- src/NSSLC/Share/Combat/CombatAttackRequestSystem.cs
- src/NSSLC/Share/Combat/CombatDamageRequestSystem.cs
- src/NSSLC/Share/Combat/CombatDamageSystem.cs
- src/NSSLC/Share/Combat/DamageCommitSystem.cs

可解决的问题：

- Projectile、NPC、Player 和通信适配器各自拼装 DamagePayload；
- 攻击来源直接读写目标 LifeComponent；
- 不同来源使用不同攻击定义、目标解析和准入规则；
- Combat request、damage request、damage result 没有稳定生产→消费边。

解决机制：

- 所有来源只提交 CombatAttackIntent；
- Combat owner 统一解析攻击定义、source/target 和 damage request；
- DamageCommitSystem 负责权威 Life 提交；
- LifeComponent 写入归 Combat owner；
- 协作 DAG 固化 CombatAttackIntent → CombatDamageRequest → CombatDamageResult 数据流。

### 2.14 预检和权威裁决使用两套不同的无敌窗口事实

组件/类型：

- ImmunityWindowComponent、AttackerImmunityComponent；
- DamageImmunityQuery；
- ImmunityWindowExpirySystem、AttackerImmunityExpirySystem；
- CombatDamageRequestQueueComponent。

源码：

- src/NSSLC/Share/Combat/Component/ImmunityWindowComponent.cs
- src/NSSLC/Share/Combat/Component/AttackerImmunityComponent.cs
- src/NSSLC/Share/Combat/Query/DamageImmunityQuery.cs
- src/NSSLC/Share/Combat/ImmunityWindowExpirySystem.cs
- src/NSSLC/Share/Combat/AttackerImmunityExpirySystem.cs

可解决的问题：

- Projectile 预检和 Combat 权威提交各自复制免疫规则；
- 预检和权威提交读取不同窗口状态；
- 免疫过期和 damage request 依赖偶然注册顺序。

解决机制：

- Simulation 和 Combat 共用 DamageImmunityQuery；
- 免疫组件由对应 owner 维护，查询只读；
- DAG 固化 expiry、request、result 的 FreshReads/ProducedWrites；
- 预检与权威裁决可以共享同一事实来源。

### 2.15 Combat 直接修改 Shield，绕过 Attributes owner

组件/类型：

- AttributeShieldConsumeRequestComponent；
- AttributeShieldConsumeResult；
- ShieldPoolComponent；
- AttributeShieldCommands；
- DamageCommitSystem。

源码：

- src/NSSLC/Share/Attributes/Component/AttributeShieldConsumeRequestComponent.cs
- src/NSSLC/Share/Attributes/Command/AttributeShieldCommands.cs
- src/NSSLC/Share/Attributes/System/AttributeShieldConsumeResult.cs
- src/NSSLC/Share/Attributes/Component/ShieldPoolComponent.cs
- src/NSSLC/Share/Combat/DamageCommitSystem.cs

可解决的问题：

- Combat 直接修改 ShieldPoolComponent；
- Shield 消耗规则分散在多个伤害来源；
- 伤害系统无法区分请求量和实际扣除量。

解决机制：

- Combat 提交窄的 shield consume request；
- Attributes owner 修改 ShieldPoolComponent；
- result 返回实际消费量；
- ComponentCatalog/RuntimeAccess 禁止 Combat 获得 ShieldPool 的直接 RuntimeWrite。

这里解决 owner 和请求边界；跨 Life/Shield 的原子事务仍需要额外事务契约。

### 2.16 Buff 周期效果直接写 Life 或 Combat 状态

组件/类型：

- BuffApplyRequestComponent、BuffListComponent；
- DamageOverTimeComponent、LifeRegenerationComponent；
- LifeRestoreRequestQueueComponent、CombatDamageRequestQueueComponent；
- StatusEffectPeriodicSystem、BuffApplyRequestSystem。

源码：

- src/NSSLC/Share/Attributes/Buff/Component/BuffApplyRequestComponent.cs
- src/NSSLC/Share/Attributes/Buff/Component/BuffListComponent.cs
- src/NSSLC/Share/Attributes/Buff/Component/DamageOverTimeComponent.cs
- src/NSSLC/Share/Attributes/Buff/Component/LifeRegenerationComponent.cs
- src/NSSLC/Share/Combat/Component/LifeRestoreRequestQueueComponent.cs
- src/NSSLC/Share/Combat/Component/CombatDamageRequestQueueComponent.cs
- src/NSSLC/Share/Attributes/Buff/StatusEffectPeriodicSystem.cs
- src/NSSLC/Share/Attributes/Buff/BuffApplyRequestSystem.cs

可解决的问题：

- 外部域直接修改 BuffList；
- Buff 周期系统直接写 Life；
- DoT 同时携带 Combat 和 Life 写入语义；
- Buff 请求没有明确目标 owner 和消费点。

解决机制：

- 外部域只写 BuffApplyRequestComponent；
- Buff owner 修改 BuffListComponent；
- 周期效果分别进入 LifeRestoreRequestQueueComponent 或 CombatDamageRequestQueueComponent；
- DAG 固化 Buff periodic → Life/Combat request 的边；
- 目标域系统负责最终写入。

当前仅能解决协作边界；Buff refresh 回滚、来源 identity 和同 tick 多请求保序需要后续契约。

### 2.17 Item、Inventory 和 PlayerInput 直接互相写入

组件/类型：

- ItemRequest、ItemRequestQueueComponent、ItemState、ItemStack；
- InventoryComponent、InventoryPickupRequestQueueComponent、InventoryPickupRequest；
- PlayerInputRequestQueueComponent、PlayerInputRequest；
- PlayerInputRequestSystem、InventorySystem、ItemSystem。

源码：

- src/NSSLC/Share/Item/Command/ItemRequest.cs
- src/NSSLC/Share/Item/Component/ItemRequestQueueComponent.cs
- src/NSSLC/Share/Item/System/ItemState.cs
- src/NSSLC/Share/Item/ItemStack.cs
- src/NSSLC/Share/Inventory/InventoryComponent.cs
- src/NSSLC/Share/Inventory/Component/InventoryPickupRequestQueueComponent.cs
- src/NSSLC/Share/Inventory/Command/InventoryPickupRequest.cs
- src/NSSLC/Player/Component/PlayerInputRequestQueueComponent.cs
- src/NSSLC/Player/Command/PlayerInputRequest.cs
- src/NSSLC/Player/PlayerInputRequestSystem.cs
- src/NSSLC/Share/Inventory/InventorySystem.cs
- src/NSSLC/Share/Item/ItemSystem.cs

可解决的问题：

- Communication 适配器直接写 Inventory 或 ItemStore；
- WorldItem 逻辑直接修改玩家槽位；
- Inventory 直接修改世界物品；
- Player input 同时承担 Movement、HeldSlot 和 Inventory 最终写入；
- Item payload 在多个组件复制，出现第二份权威 ItemStack。

解决机制：

- 外部输入只进入 Player/Inventory/Item request queue；
- Inventory owner 计算拾取数量和槽位变化，再提交 Item Consume request；
- Item owner 是 ItemStore 的唯一提交者；
- ItemStack/ItemState 留在 Item owner，Inventory 保存槽位/地址/HeldSlot；
- PlayerInputSystem 将 Movement 交给 MovementAccess，将 HeldSlot/Inventory 交给对应 owner；
- DAG 固化 ItemTick → InventoryPickup → ItemCommit 的顺序。

该机制解决 owner、载荷归属和阶段顺序；Item+Inventory 原子 CAS、回滚和守恒仍需独立事务模型。

### 2.18 PlayerItemUse 同时解释 Player、Inventory 和 Projectile

组件/类型：

- PlayerItemUseRequestQueueComponent、PlayerItemUseRequest；
- PlayerItemUseStateComponent；
- PlayerItemUseFactQueueComponent、PlayerItemUseFact；
- EmissionQueueComponent、ProjectileSpawnQueueComponent；
- ProjectileItemUseSpawnSystem。

源码：

- src/NSSLC/Share/Inventory/Component/PlayerItemUseRequestQueueComponent.cs
- src/NSSLC/Share/Inventory/Command/PlayerItemUseRequest.cs
- src/NSSLC/Share/Inventory/Component/PlayerItemUseStateComponent.cs
- src/NSSLC/Share/Inventory/Component/PlayerItemUseFactQueueComponent.cs
- src/NSSLC/Share/Inventory/Command/PlayerItemUseFact.cs
- src/NSSLC/Share/Emission/Component/EmissionQueueComponent.cs
- src/NSSLC/Projectile/Component/ProjectileSpawnQueueComponent.cs
- src/NSSLC/Projectile/ProjectileItemUseSpawnSystem.cs

可解决的问题：

- 物品使用适配器同时扣 Inventory、改 Player state、生成 Projectile；
- Projectile 生成系统直接读取玩家库存；
- ammo/use gate 与 projectile emission 没有阶段边界；
- ItemUse fact 和实际生成 request 混成一个跨域对象。

解决机制：

- Player owner 校验 held slot/use gate/ammo，写 PlayerItemUseStateComponent；
- Player 只发布 PlayerItemUseFact；
- Projectile owner 只消费 fact 和 ItemUseCatalog，生成 emission/spawn request；
- DAG 固化 PlayerItemUse → PlayerItemUseFact → ProjectileItemUseSpawn → Emission → ProjectileSpawn。

### 2.19 Projectile 生成和终止请求越过生命周期 owner

组件/类型：

- ProjectileSpawnQueueComponent、ProjectileSpawnRequest；
- ProjectileTerminationQueueComponent、ProjectileTerminationRequest；
- ProjectileDispositionStateComponent；
- ProjectileLifecycleSystem、ProjectileSpawnRequestSystem、ProjectileTerminationCommitSystem。

源码：

- src/NSSLC/Projectile/Component/ProjectileSpawnQueueComponent.cs
- src/NSSLC/Projectile/Command/ProjectileSpawnRequest.cs
- src/NSSLC/Projectile/Component/ProjectileTerminationQueueComponent.cs
- src/NSSLC/Projectile/Command/ProjectileTerminationRequest.cs
- src/NSSLC/Projectile/Component/ProjectileDispositionStateComponent.cs
- src/NSSLC/Projectile/ProjectileLifecycleSystem.cs
- src/NSSLC/Projectile/ProjectileSpawnRequestSystem.cs
- src/NSSLC/Projectile/ProjectileTerminationCommitSystem.cs

可解决的问题：

- Combat、Tile、ItemUse 或 AI 直接 Add/Remove Projectile 组件；
- Projectile 终止由多个系统直接 Destroy；
- 生成 fact、组件组合和实体创建没有明确 owner；
- 终止请求无法按原因和 tick 统一提交。

解决机制：

- 来源域只写 spawn/termination request queue；
- Projectile lifecycle owner 统一解析请求、装配组件、注册句柄和执行 Destroy；
- CommandBuffer 负责结构屏障；
- ProjectileDispositionStateComponent 保存活动/终止资格，不能被 Movement 输出替代。

### 2.20 World interaction、TileEntity 和实体能力通过组件组合表达

组件/类型：

- WorldInteractionCapabilityComponent、WorldInteractionRequestComponent、WorldInteractionResultComponent；
- WorldTileEntityRequestQueueComponent、WorldTileEntityResultQueueComponent；
- EntityIdentityComponent、EntityDefinition、EntityBuilder；
- SingletonComponent<T>。

源码：

- src/NSSLC/World/Component/WorldInteractionCapabilityComponent.cs
- src/NSSLC/World/Component/WorldInteractionRequestComponent.cs
- src/NSSLC/World/Component/WorldInteractionResultComponent.cs
- src/NSSLC/World/ComponentSystem/TileEntity/Component/WorldTileEntityRequestQueueComponent.cs
- src/NSSLC/World/ComponentSystem/TileEntity/Component/WorldTileEntityResultQueueComponent.cs
- src/NSSLC/Share/Entity/Component/EntityIdentityComponent.cs
- src/NSSLC/Share/Entity/System/Entity.cs
- src/NSSLC/Share/Entity/System/EntityBuilder.cs
- src/NSSLC/Share/Entity/Component/SingletonComponent.cs

可解决的问题：

- 按 Player/NPC 类别硬编码能力，而不是按实体组件组合准入；
- World interaction 和 TileEntity interaction 使用隐式宿主引用；
- 世界级 queue 被多个宿主重复创建；
- 缺少 capability 的实体被系统默认当作可交互实体。

解决机制：

- capability/request/result 通过实体组合声明；
- SingletonComponent<T> 保证世界级队列只绑定唯一宿主；
- Require 在缺失或多宿主时直接拒绝；
- 协作组按组件存在性筛选实体，并登记 producer→owner→result 边。

## 3. 需要局部契约即可间接收敛的问题

下面的问题仍属于组件协作，可以由本架构承接，但当前需要补一个明确的目标域组件、结果组件或窄命令；不能写成已经自动完成。

### 3.1 DamageAppliedReceipt 同时携带多个 owner 的副作用

现有类型：

- DamageMitigationResult、DamageAppliedReceipt、CombatDamageResult；
- ProjectileHitResolutionSystem、NpcCombatResultSystem、PlayerCombatResultSystem。

源码：

- src/NSSLC/Share/Combat/System/DamageMitigationResult.cs
- src/NSSLC/Share/Combat/System/DamageAppliedReceipt.cs
- src/NSSLC/Share/Combat/System/CombatDamageResult.cs
- src/NSSLC/Projectile/ProjectileHitResolutionSystem.cs
- src/NSSLC/Npc/NpcCombatResultSystem.cs
- src/NSSLC/Player/PlayerCombatResultSystem.cs

可收敛方向：

- Combat result 只保留 Combat/Life 结算事实；
- 击退转换为 MovementAccess 写入；
- Projectile 穿透/终止转换为 Projectile termination request；
- 反射伤害、吸血转换为独立 Combat/Life request；
- 每种结果在 manifest 中绑定自己的 owner、ProducedWrites 和 RuntimeWrites。

### 3.2 InventoryAttributeContribution 跨域直接写 Attributes

现有类型：

- InventoryAttributeContributionSystem；
- AttributeSetComponent；
- AttributeContribution、AttributeModifier。

源码：

- src/NSSLC/Share/Inventory/InventoryAttributeContributionSystem.cs
- src/NSSLC/Share/Attributes/Component/AttributeSetComponent.cs
- src/NSSLC/Share/Attributes/System/AttributeContribution.cs

可收敛方向：

- Inventory 只读取 Item/Inventory 槽位，生成 AttributeContributionRequest；
- Attributes owner 独写 AttributeSetComponent；
- 新 request 标为 RequestValue，owner=attributes；
- manifest 登记 Inventory→Attributes 的明确边和 RuntimeWrite。

当前仓库尚无该 request component，这是可收敛的局部迁移 seam，不是已完成能力。

### 3.3 PlayerInputRequest 仍同时包含 Movement、HeldSlot 和 Inventory

现有类型：

- PlayerInputRequest；
- PlayerInputRequestQueueComponent；
- PlayerInputRequestSystem；
- InventoryComponent、MovementIntent。

源码：

- src/NSSLC/Player/Command/PlayerInputRequest.cs
- src/NSSLC/Player/Component/PlayerInputRequestQueueComponent.cs
- src/NSSLC/Player/PlayerInputRequestSystem.cs
- src/NSSLC/Share/Inventory/InventoryComponent.cs
- src/NSSLC/Share/Physics/Movement/Command/MovementIntent.cs

可收敛方向：

- 拆成 Position/Movement request、SelectHeldSlot request 和 InventorySlot request；
- PlayerInputSystem 只负责按目标 owner 分发；
- Movement 使用 MovementAccess；
- HeldSlot/Inventory 交给 Inventory owner；
- 每个 request 在 manifest 中只有一个目标 owner。

当前 Movement 已通过 MovementAccess 承接，剩余是请求载荷目标域收窄。

### 3.4 LifeRestoreRequest 的 sentinel 同时表达复活和治疗

现有类型：

- LifeRestoreRequest；
- LifeRestoreRequestQueueComponent；
- PlayerDeathRespawnSystem；
- LifeRestoreRequestSystem。

源码：

- src/NSSLC/Share/Combat/Component/LifeRestoreRequestQueueComponent.cs
- src/NSSLC/Player/PlayerDeathRespawnSystem.cs
- src/NSSLC/Share/Combat/LifeRestoreRequestSystem.cs

可收敛方向：

- 将复活请求和周期治疗请求拆成独立目标域 request；
- 去除 amount == 0 的复合 sentinel；
- 每种 request 由 Life owner 产生明确结果；
- manifest 分别登记 Player/Buff → Life 的边和消费节点。

当前架构可以承接拆分后的 owner/phase，但不会自动决定复活与治疗的业务语义。

### 3.5 WorldInteraction 与 TileEntity 操作需要同一实体级协调

现有组件：

- WorldInteractionCapabilityComponent；
- WorldInteractionRequestComponent、WorldInteractionResultComponent；
- WorldTileEntityRequestQueueComponent、WorldTileEntityResultQueueComponent。

可收敛方向：

- 同一只读事实快照分别生成 World tile request 和 TileEntity request；
- 两个请求保持不同 owner，不建立同时写两域的复合变更组件；
- 协作组显式登记顺序、FreshReads 和结果边；
- 如果只要求顺序和拒绝传播，DAG 可承接；真正跨域 rollback 需要另建事务 API。

### 3.6 Item pickup 的 owner/phase 边界

现有组件：

- InventoryPickupRequestQueueComponent、InventoryPickupRequest；
- ItemRequestQueueComponent、ItemState；
- InventoryComponent。

可收敛方向：

- ItemTick 只产生 Inventory pickup request；
- Inventory owner 计算接受数量；
- Inventory owner 产生 Item Consume request；
- Item owner 最终修改 ItemStore；
- manifest 固化 ItemTick→InventoryPickup→ItemCommit 的边和组件 owner。

这能解决 World、Inventory、Item 直接互相写入的协作边界；Item+Inventory 原子 CAS、回滚和守恒仍需独立事务模型。

### 3.7 EntitySpawnEnvironment 的第二份组件事实

现有类型：

- EntitySpawnEnvironment；
- WorldRuntimeStateComponent；
- EntitySpawnSystem；
- EntitySpawnFactQueueComponent。

源码：

- src/NSSLC/World/ComponentSystem/EntitySpawn/EntitySpawnSystem.cs
- src/NSSLC/World/Component/WorldRuntimeStateComponent.cs
- src/NSSLC/World/ComponentSystem/EntitySpawn/Component/EntitySpawnFactQueueComponent.cs

可收敛方向：

- World owner 提供带 epoch/tick 的只读 spawn facts；
- EntitySpawnSystem 通过 RuntimeRead/窄 Query 读取；
- 不在 EntitySpawnSystem 内保存第二份 DayTime/BloodMoon/Eclipse 可变状态；
- EntitySpawn 只提交自己的 spawn decision/fact。

这是组件事实输入边界的局部补充，不是 WorldStorage、WorldGen 或网络问题。

### 3.8 TileEntity Store 生命周期与 ECS World epoch 对齐

现有类型：

- WorldTileEntityStore；
- WorldTileEntityRequestQueueComponent、WorldTileEntityResultQueueComponent；
- EntityRuntimeHandle；
- WorldRuntimeStateComponent。

可收敛方向：

- 为 Store load/reset/dispose 增加 World owner lifecycle command；
- World epoch 变化时清理请求/结果 queue；
- 旧 epoch request 在 TileEntity owner 入口被拒绝；
- generation 和 queue singleton 共同防止旧实体请求进入新 World。

这里只讨论 Store 与组件请求生命周期的协作接缝；Store 内部持久化和网络快照不在范围内。

## 4. 不应从本清单推导的结论

- “可由架构承接”不等于生产代码已经全部迁移；
- DynamicPlanController 和 RuntimeAccessFrame 当前仍需接入真实 EcsServer 执行器，才能把模型约束变成生产保证；
- ProjectileTileResolutionSystem 的直接 VelocityComponent 写入仍需收敛到 Spatial owner；
- 目标句柄销毁后的关系失效、Combat 两阶段回执、Item/Inventory 原子 CAS、Buff 来源身份和资源事务仍需独立领域契约；
- WorldRuntime dense storage、网络 ACK/transport、WorldGen 后台生命周期和协议栈不属于本清单。

## 5. 证据与验证记录

- 本轮由 5 个并行只读审计分区完成：AI、ECS/Entity、Combat/Item/Communication、World/Entity/TileEntity、Scheduling/Infrastructure。
- AI 分区首次调用遇到 429，随后重新唤起并成功返回；最终 5 个分区均完成，没有代理停止未处理。
- 所有代理均未修改源码或文档。
- 本文件只记录组件协作的正向承接范围；未重复列出纯网络、WorldGen、后台任务和协议栈问题。
- Scheduling 增量构建证据：

~~~
dotnet build src/NSSLC.Infrastructure/Scheduling/NSSLC.Infrastructure.Scheduling.csproj --no-restore --nologo --verbosity normal
~~~

结果为退出码 0、0 warning、0 error。该构建只证明调度项目可编译，不证明每一项迁移已经完成。
