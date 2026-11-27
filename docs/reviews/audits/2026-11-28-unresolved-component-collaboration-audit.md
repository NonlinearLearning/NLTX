# 新架构仍无法解决的组件协作模型审计

| 项目 | 值 |
| --- | --- |
| 审计 ID | `AUDIT-2026-11-28-UNRESOLVED-COMPONENT-COLLABORATION` |
| 状态 | `open`（只读审计；问题仍未闭合） |
| 日期 | 2026-11-28 |
| 范围 | 组件组合、跨组件/跨域请求与结果、实体关系与生命周期、组件身份与版本、协作 DAG 与 RuntimeAccess 绑定 |
| 关联 CR | [CR-2026-11-27 组件复合数据与意图融合](../../cr/CR-2026-11-27-component-data-transfer-boundary.md) |
| 关联设计 | [Scheduling 组件协作子 DAG 与运行时读写端口设计](../../architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md) |
| 关联计划 | [Scheduling 运行时读写端口与 Movement 单一 owner 执行计划](../../plans/2026-11-27-scheduling-runtime-access-movement-owner-execution-plan.md) |
| 证据方式 | 源码只读检索、调用链核对、组件 owner/读写边界和调度契约审计 |
| 源码变更 | 无 |

## 1. 审计口径

本审计只保留当前新架构仍然无法直接或间接保证的问题。新架构的能力范围包括：

- `ComponentCatalog`、`ComponentId` 和组件 owner 登记；
- 协作子 DAG、静态图、动态组闭包和节点顺序；
- `RuntimeAccess`/`MovementAccess` 的声明式读写授权；
- Movement 单一逻辑 owner、优先级和确定性裁决；
- 将跨领域变化交给明确目标 owner 的请求或命令；
- 删除无消费者的中间组件，以及拆开多个 owner 的复合输出。

这些能力可以收敛组件访问权限、写者冲突、调度顺序和 Movement 请求适配层，但不能自动产生下列组件协作语义：

- 实体身份、代际、结构变更和失败回滚；
- 跨实体关系的失效、重定向和反向索引清理；
- 两阶段提交、回执关联、幂等和补偿；
- Item、Inventory、Buff、Life、Shield、Mana 等领域的来源与资源事务。

一次性读取多个组件形成调用内不可变事实快照、将单一 Movement 输出交给 Movement owner、以及通过目标域请求提交状态，均不属于本审计的问题。

## 2. 已排除的问题

以下问题已经可以由本轮新架构直接或间接收敛，因此不列入 unresolved 清单：

- `ProjectileBehaviorStateComponent` 无消费者的心跳状态；
- `ProjectileAiSnapshotProvider` 和 NPC snapshot contributor 的调用内不可变快照；
- Projectile/NPC Movement 生产者迁移到统一 Movement 访问端口；
- `MovementIntentRequest`、队列和安装系统作为中转层的删除；
- Movement 多生产者的 owner、优先级和稳定顺序裁决；
- 未声明系统直接写 Movement；
- Static/Dynamic DAG 的模型校验本身；
- `ProjectileTargetComponent` 的单一获取/重定向写者本身；
- PlayerInput 复合 command 的目标域拆分本身；
- SessionComponent 作为单一 Communication owner；
- TileEntity request/result 作为目标域请求的形式。

这些项目仍可能存在实现缺口，但它们的责任类型已经有新架构可以承接；本文件只记录组件协作边界仍无法定义或保证的语义，以及协作 DAG/RuntimeAccess 当前尚未真正接入执行器的风险。

## 3. 业务模型仍未解决的问题

### 3.1 Entity 身份、组件组合和结构生命周期

证据路径：

- `src/NSSLC/Share/Entity/System/Entity.cs`
- `EntityBuilder.cs`
- `EntityComponentSet.cs`
- `EntitySystem.cs`
- `ArchEntityHost.cs`
- `EntityRuntimeRegistry.cs`
- `EcsServerEntityCreationTicket.cs`

当前模型同时包含 `EntityUuid`、`WorldScope`、`Generation`、Arch 运行时实体、同步创建、Deferred 创建、CommandBuffer playback、Add/Remove/Destroy、创建失败回滚和销毁清理。

`ComponentCatalog` 只登记组件身份，`RuntimeAccess` 只访问已经装配的值组件，协作 DAG 只安排节点和屏障。它们不能定义：

- deferred ticket 在 playback 后如何替换成 live entity；
- EntityUuid 与运行时句柄如何绑定；
- generation 何时递增；
- 创建失败时组件、索引和句柄如何回滚；
- 销毁时跨实体关系、网络槽位和反向索引如何清理；
- 重建实体后旧句柄如何失效。

需要独立的 `EntityLifecycle/IdentityTransaction` 契约。

### 3.2 EntitySpawn 到 NetworkIdentity 的延迟结构事务

关键路径：

- `src/NSSLC/World/ComponentSystem/EntitySpawn/EntitySpawnSystem.cs:157-185`
- `src/NSSLC.Network/NpcNetworkIdentitySystem.cs:171-214`

当前链路为：

```text
SpawnDeferred
  -> EntitySpawnFactQueue
  -> CommandBuffer Playback
  -> buffered entity 替换为 live entity
  -> NetworkIdentity 分配 slot/generation
  -> 槽位不足时销毁 deferred entity
```

即使 DAG 能固定系统顺序，也不能把实体结构提交、网络身份分配、槽位不足回滚和 playback 后句柄替换变成一个原子事务。可能出现实体已经创建但网络身份失败、网络槽位已分配但实体创建失败、旧 spawn fact 继续引用被销毁实体，或网络 generation 与实体 generation 不一致。

需要实体生成事务、提交结果和失败补偿协议。

### 3.3 跨实体 owner/target 关系和代际清理

关键路径：

- `src/NSSLC/Projectile/Component/ProjectileOwnerComponent.cs`
- `ProjectileTargetComponent.cs`
- `ProjectileHitImmunityStateComponent.cs`
- `ProjectileTargetAcquisitionSystem.cs`
- `src/NSSLC/Share/Entity/Query/NearestEntityQuery.cs`

该模型包含 Projectile owner attribution、owner 排除、target handle、target revision、目标销毁/重建、目标重定向、每目标免疫窗口和最近目标选择。

`RuntimeAccess` 只能检查一次访问时实体是否属于当前 World、是否仍然存活；它不能定义：

- 目标销毁后关系如何断开；
- generation 变化后旧目标如何失效；
- target revision 何时递增；
- 重定向时旧关系是否保留；
- 免疫表如何清理；
- 是否需要反向索引；
- 最近目标查询的稳定 tie-break 和关系有效期。

需要独立的 `Relationship/TargetOwner` 以及代际失效规则。

### 3.4 Projectile 命中、穿透预算和 Combat 回执事务

关键路径：

- `ProjectilePenetrationStateComponent.cs`
- `ProjectileHitResolutionSystem.cs`
- `ProjectileDamageRequestSystem.cs`
- `ProjectileDamageResultSystem.cs`
- `CombatDamageResultQueueComponent.cs`
- `ProjectileTerminationQueueComponent.cs`

当前流程为：

```text
Simulation 预扣穿透
  -> Combat Damage request
  -> Damage result
  -> Applied 确认或 Rejected 回滚
  -> 可能终止 Projectile
```

`Remaining`、`PendingConsumed`、`Consumed` 和 `SuppressesDamage` 共同表达跨系统事务。需要处理重复、过期、未知回执，预检通过但权威裁决拒绝，终止与回执同时到达，以及同一命中是否可以重复结算。

RuntimeAccess 和 DAG 只能表达访问权限与节点顺序，不能提供两阶段提交、回执关联、幂等、回滚和终止原因优先级。需要独立的 `ProjectileHitTransaction/CombatReceipt` owner。

### 3.5 Combat 回执副作用没有目标 owner

关键路径：

- `DamageMitigationResult.cs`
- `DamageAppliedReceipt.cs`
- `DamageMitigationSystem.cs`
- Projectile/NPC/Player damage result consumers

回执同时携带 `ReflectedDamage`、`LifeSteal` 和 `Knockback`，但没有完整定义：

- 反射伤害由哪个 Combat owner 重新提交；
- 吸血写入哪个 Life owner；
- 击退是否进入 Movement owner；
- 副作用如何关联原始命中；
- 部分成功、拒绝和回滚如何表达；
- 原始命中拒绝后哪些副作用应撤销。

新架构可以限制每个目标组件的写入者，但不能从一个复合 receipt 推导多个副作用的目标、关联和补偿语义。需要拆成独立的 Combat、Life 和 Movement effect contract。

### 3.6 CombatDamageResultQueue 的破坏性单消费者模型

关键路径：

- `CombatDamageResultQueueComponent.cs`
- Damage request/result systems
- Projectile、NPC 和 Player combat consumers

当前队列按 source drain，先消费的系统会取走结果，后续消费者可能只能得到空队列。source 已销毁时结果也可能在下一 tick 清空；同一 receipt 没有 broadcast、ack、retention 或 consumer registration。

单一 owner 只能解决谁写队列，不能定义结果应该由一个消费者消费、由多个消费者观察，还是由 owner 保留到所有消费者确认。需要结果分发、保留和未处理诊断协议。

### 3.7 Inventory 与 Item 拾取没有跨域原子性

关键路径：

- `ItemTickSystem.cs:187-225`
- `InventoryPickupRequestSystem.cs:48-68`
- `ItemSystem.cs`
- `ItemStore.TryTransferToContainer`

当前路径类似：

```text
WorldItem snapshot
  -> Inventory 插入
  -> 另一个 Item consume request
```

可能出现背包已经增加但世界物品扣除失败、request 使用旧 ItemStack snapshot、重复消费、tick 间物品已被其他系统改变，以及断线重放后 Item/Inventory 数量不守恒。

DAG 可以固定顺序，单一 Item owner 可以固定写入者，但不能自动提供 Item+Inventory 原子 CAS、回滚、幂等和守恒证明。需要独立的跨域拾取事务。

### 3.8 Item、Inventory 和 PlayerItemUse 缺少 revision、CAS 和持久身份

关键路径：

- `ItemRequest.cs`
- `ItemState.cs`
- `InventorySystem.cs`
- `ItemContainerAddress`
- `PlayerItemUseRequest`
- `PlayerItemUseFact`

请求没有稳定携带 expected revision、item instance identity、container generation、operation id、packet sequence 或 replay key。`ContainerId = entity.Id + 1` 仍是进程内地址式身份，不能覆盖存档恢复、实体重建、网络重连、stale packet、旧槽位更新、重复使用和重复扣除。

需要 `ItemInstanceId`、`ContainerGeneration`、`ExpectedRevision` 和 operation id。单一 owner 不会自动创造这些协议。

### 3.9 Buff、DoT 和 Attribute 缺少来源身份与事务语义

当前模型包含以下缺口：

- Inventory 属性来源 ID 只是 `slot.Definition.Index + 1`，不是 item instance、prefix 或 generation；
- `BuffApplyRequestComponent` 是单值请求，同 tick 多个请求会覆盖；
- Buff refresh 先移除旧来源再添加新 modifier，没有 rollback/result linking；
- DoT 只保存 long `SourceId`，丢失施加者 handle、Faction、Element、ImmunityChannel 和 credit provenance；
- 同一个 Buff 可能同时声明 LifeRegeneration attribute 和 PeriodicHeal behavior，缺少互斥 schema；
- 部分 AttributeKind 只有 enum/metadata，没有有效 owner 和读写闭环。

新架构可以约束 Buff/Attribute 的写者，但不能推导来源实体、DoT 归因、refresh 失败恢复、多请求保序或重复效果的互斥规则。需要 source identity、effect operation id、版本检查和 Buff 事务规则。

### 3.10 LifeRestore、Shield 和 Mana 缺少资源语义与跨域事务

当前问题包括：

- `LifeRestoreRequestQueueComponent` 用 `amount == 0` 同时表达复活满血和 0 数值治疗；
- 复活请求使用 `sourceId = 0`、`tick = 0`，不能表达真实来源和幂等；
- `DamageCommitSystem` 先计算伤害再消费 Shield，Life 与 Shield 没有 transaction token、版本检查和回滚；
- `PlayerItemUseRequest/Fact` 没有 operation id、slot revision 和 item revision；
- `ItemUse.ManaCost` 有定义，但没有 ManaComponent、Mana owner、扣除请求和结果模型。

RuntimeAccess 可以限制 Life、Shield 或未来 Mana 的写入者，但不能决定复活/治疗命令边界、盾与生命的原子提交、物品重放行为、Mana 不足时的回滚或资源结果的网络关联。

需要独立资源 owner 和跨资源提交协议。

### 3.11 BasicFramework 示例仍把 Movement 和 Combat 合并到一个输出模型

关键路径：

- `src/NSSLC/Share/AI/BasicFramework/Examples/ExampleAiIntent.cs`
- `ExampleCombatAiEnvironment.cs`
- `ICombatAiEnvironment.cs`
- `AttackAction.cs`
- `GoapAgent.cs`

`ExampleAiIntent` 同时包含 Move、StopMoving、Jump、BeginAttack、CancelAttack、TargetRevision 和 RequestId。`ICombatAiEnvironment` 同时提供 Movement 与 Combat 语义。

新架构可以约束真实生产系统的 owner，但不能改变这个公共示例契约自身的 union 语义。需要独立的 Movement 输出、Combat 输出和各自的 request/receipt contract。

## 4. 当前组件协作架构自身尚未形成有效保证

以下条目不是“业务模型超出 Scheduling 的能力”，而是当前实现尚未把设计文档中的新架构接入真实执行器。因此它们仍然是未闭合的架构风险。

### 4.1 RuntimeAccess 尚未真正绑定 DynamicPlan

关键路径：

- `src/NSSLC.Infrastructure/Scheduling/EcsServer.cs:613-659`
- `EcsRuntimeAccessFrame.cs:168-184`
- `SchedulingRuntimeCatalog.cs`
- `DynamicPlanController.cs`

当前每个 tick/系统由 `TimedSystem.BindRuntimeAccess` 临时构造访问帧，使用伪造的 `NodeId(Key.ToString())`、固定 `GroupId("server.runtime")`、固定 `PlanVersion(1)` 和注册表 RuntimeReads/RuntimeWrites。`CreateProductionPlan` 与 `DynamicPlanController` 没有接入执行器。``EcsRuntimeAccessFrame.For(...)`` 还允许用任意 node/group/读写集合重建 lease，只检查组件目录能力，不检查节点是否属于当前激活计划。

因此真实执行仍由 49 键 `EcsSegmentPlan`、手工 DataFlow、角色声明和注册顺序共同决定，而不是由 DynamicPlan 和 RuntimeAccessFrame 共同成为唯一事实来源。

### 4.2 Runtime owner state 生命周期与访问帧契约不一致

`EcsServer._ownerStates` 是 Server 级字典，却被传给每个 tick 的访问帧。访问帧注释声称 owner state 随 frame 丢弃、不能跨 tick，实际数据会跨 tick 保留。

当前 `MovementArbitrationState` 自行清理 tick stamps，只能缓解 Movement 一个实例的状态污染，不能保证未来 owner state 不跨 tick、跨 World 或跨 plan 泄漏，也不能保证实体销毁后状态被清理。

需要明确 owner state 的 World 隔离、plan version 绑定、tick 生命周期和销毁清理。

### 4.3 StaticDAG/DynamicDAG 尚未表达真实协作组

`SchedulingRuntimeCatalog.CreateProductionManifest` 当前主要建立一个 `server.tick` 协作组，节点复制 `EcsServerRegistrationOrder.Declared`，边按连续注册项线性连接。

因此 DynamicDAG 实际只能选择一个大组，真实执行仍依赖 49 键分段表、手工 DataFlow 和角色声明。当前模型还不能表达真正的独立协作子 DAG、完整组依赖闭包、功能组启停或计划切换后的唯一执行来源。

### 4.4 同一 owner 的多节点写入没有统一 arbitration policy

StaticDAG 目前只在同一组件由不同 owner 写入时报告冲突，同一 owner 的多个节点仍可写同一组件而没有统一的裁决策略。

生产 manifest 中 `PlayerInputApply`、`ProjectileAiMovement`、`NpcMovementIntent`、`ProjectileTileResolution` 和 `MovementIntentOwner` 都声明写 `MovementIntent`；当前依赖 MovementAccess 自己裁决才保持安全，其他同 owner 组件没有同等级的保证。

需要把“同 owner 多写者允许的条件、裁决策略、结果和顺序”纳入 manifest 或专用 owner contract。

### 4.5 DynamicPlanController 未接入 EcsServer 且缺少并发保护

`DynamicPlanController` 的 pending/current/in-tick 状态没有锁或其他并发保护，也没有真正替换 EcsServer 的执行器和访问帧。即使它能验证组依赖闭包，也不能保证计划只在 tick 边界生效，不能保证旧访问帧立即失效。

需要将控制器、执行器、计划版本和访问帧绑定为一个 tick boundary transaction。

## 5. 结论与后续独立契约

本次新架构已经解决的是“组件访问和单一 owner 的组织问题”。剩余问题集中在组件协作所需的“身份、版本、生命周期和事务”语义：

1. `EntityLifecycle/IdentityTransaction`：实体身份、generation、结构提交和回滚；
2. `Relationship/TargetOwner`：跨实体关系、重定向和代际失效；
3. `ProjectileHitTransaction/CombatReceipt`：命中预扣、回执、回滚和幂等；
4. Combat effect contracts：反射、吸血、击退的目标 owner 和结果；
5. Item/Inventory transaction：拾取原子性、CAS、持久身份和重放去重；
6. Buff/effect provenance：来源身份、DoT 归因、refresh 事务和互斥 schema；
7. Resource transaction：Life、Shield、Mana 和 ItemUse 的跨资源提交；
8. AI output contract：Movement 与 Combat 输出、目标域请求和 receipt 的独立边界；
9. Scheduling plan binding：DynamicPlan、执行器、RuntimeAccessFrame 和 owner state 的唯一绑定。

这些契约需要分别定义状态 owner、输入/输出模型、版本字段、失败结果、重复语义、生命周期和验证方式。仅继续增加组件目录、DAG 节点或 RuntimeAccess 声明，不会自动补齐上述语义。

## 6. 证据与验证记录

- 本轮由 5 个并行只读审计分区完成；最终只保留与组件协作、跨组件请求/结果和调度绑定直接相关的证据。
- 所有代理均已正常返回；没有因网络中断而停止的代理，没有重复创建超过 5 个代理。
- 审计期间未修改生产源码、测试项目或既有文档。
- 调度基础设施增量构建已通过：

```powershell
dotnet build src/NSSLC.Infrastructure/Scheduling/NSSLC.Infrastructure.Scheduling.csproj --no-restore --nologo --verbosity normal
```

结果为退出码 0、0 warning、0 error。该构建只证明当前调度项目可编译，不证明 DynamicPlan 已接入或跨组件事务已闭合。

本文件记录的是 unresolved 审计结果，不是实施计划。后续若要关闭条目，应为对应契约建立源码入口、生产调用链、失败/重复语义和针对真实行为的验证证据。