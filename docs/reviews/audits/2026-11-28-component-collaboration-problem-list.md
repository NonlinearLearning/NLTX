# 组件协作问题清单

| 项目 | 值 |
| --- | --- |
| 状态 | `open` |
| 日期 | 2026-11-28 |
| 性质 | 讨论用问题清单，不是实施计划 |
| 来源 | [新架构仍无法解决的组件协作模型审计](./2026-11-28-unresolved-component-collaboration-audit.md) 及后续讨论 |
| 范围 | 实体、关系、Projectile、Combat、Item、Inventory、Buff、Life、Shield、Mana、AI 输出和 Scheduling |
| 源码变更 | 无 |

## 1. 这份清单记录什么

这份文档把审计和讨论中发现的问题单独列出来，方便后续逐项判断。它不把每个问题直接命名成一个新模块，也不默认每个问题都需要新的通用事务框架。

问题分成三种：

1. 当前实现已经可能造成实际错误；
2. 已经有部分实现，但失败、重复、生命周期或验证语义还没有闭合；
3. 当前调度设计与真实执行器之间仍然有两套事实来源。

下面的编号只是问题编号，不表示实施顺序。

## 2. 当前最可能造成实际错误的问题

### 2.1 拾取不是一次完成的原子操作

当前路径大致是：

```text
ItemTickSystem
  → InventoryPickupRequest

InventoryPickupRequestSystem
  → InventorySystem.TryInsert()
  → 背包先增加

下一次 ItemSystem
  → ItemRequestKind.Consume
  → 世界物品再扣除
```

背包增加和世界物品扣除不在同一次提交里。只要中间发生物品变化、请求重复、玩家掉线、实体失效或扣除失败，就可能出现：

- 背包增加了，但世界物品没有减少；
- 世界物品减少了，但背包没有完整收到；
- 同一批物品被重复拾取；
- 使用了过期的 `ItemStack` 快照；
- 数量无法证明守恒。

相关代码：

- `src/NSSLC/Share/Item/ItemTickSystem.cs`
- `src/NSSLC/Share/Inventory/InventoryPickupRequestSystem.cs`
- `src/NSSLC/Share/Inventory/InventorySystem.cs`
- `src/NSSLC/Share/Item/System/ItemStore.cs`

`ItemStore.TryTransferToContainer` 已经表达了同一提交内转移的方向，但当前拾取生产路径仍然使用“先插入库存、再发起消费”的两步流程。

### 2.2 Buff 应用请求是单值组件，同一 tick 的多个请求会互相覆盖

`BuffApplyRequestComponent` 只能在实体上保存一个请求。假设同一 tick 有两个来源分别施加两个 Buff，后写入的请求会覆盖前一个请求。

可能的后果包括：

- 同 tick 多个 Buff 请求无法保序；
- 同一来源刷新和其他来源叠加可能互相覆盖；
- 请求丢失时没有明确的拒绝或诊断结果。

当前 `BuffApplyRequestSystem` 消费一个请求后会移除这个组件，因此问题不是调度顺序可以自动解决的。

相关代码：

- `src/NSSLC/Share/Attributes/Buff/Component/BuffApplyRequestComponent.cs`
- `src/NSSLC/Share/Attributes/Buff/BuffApplyRequestSystem.cs`

### 2.3 `LifeRestore` 的 `Amount == 0` 同时表达两种不同意思

当前 `Amount == 0` 表示“恢复到满血”，但它也可以被理解成“恢复零点生命”。复活请求还会使用假的来源和时间值：

```text
Amount = 0
SourceId = 0
Tick = 0
```

因此目前无法清楚区分：

- 复活满血；
- 普通数值治疗；
- 零数值治疗；
- 重复的复活请求；
- 没有真实来源的内部请求。

相关代码：

- `src/NSSLC/Share/Combat/Component/LifeRestoreRequestQueueComponent.cs`
- `src/NSSLC/Share/Combat/LifeRestoreRequestSystem.cs`

### 2.4 护盾可能已经被修改，但伤害提交仍然返回失败

`DamageCommitSystem` 先通过 Attributes 域消费护盾，然后检查实际消费量是否符合预期。如果不符合，就返回 `TargetChanged`。

这可能形成如下状态：

```text
Shield 已经减少
  → Combat 发现结果不符合预期
  → 返回失败
```

Combat 认为这次伤害没有提交，但 Shield 已经发生变化。这个失败路径没有完整回滚，也没有把“护盾部分成功”明确表达成一次成功结果。

相关代码：

- `src/NSSLC/Share/Combat/DamageCommitSystem.cs`
- `src/NSSLC/Share/Attributes/Command/AttributeShieldCommands.cs`
- `src/NSSLC/Share/Attributes/Component/ShieldPoolComponent.cs`

### 2.5 Projectile 穿透预扣没有和具体的 Combat 请求关联

弹体命中时会增加 `PendingConsumed`，Combat 回执回来后再确认或回滚。但当前拒绝入口只接收 projectile handle：

```text
Reject(projectileHandle)
```

它没有使用具体的 `RequestId`。同一个弹体同一 tick 有多个命中时，就无法可靠区分：

- 哪一笔命中已经确认；
- 哪一笔命中被拒绝；
- 哪一笔回执已经处理过；
- 哪一笔回执已经过期；
- 重复回执应该忽略还是再次回滚。

当前逻辑依赖“每个结果严格按顺序、只到达一次”的隐含前提。

相关代码：

- `src/NSSLC/Projectile/ProjectileHitResolutionSystem.cs`
- `src/NSSLC/Projectile/Component/ProjectilePenetrationStateComponent.cs`
- `src/NSSLC/Share/Combat/Command/DamageRequest.cs`
- `src/NSSLC/Projectile/ProjectileDamageResultSystem.cs`

### 2.6 Combat 回执里已经计算了副作用，但没有明确消费者

`DamageMitigationResult` 和 `DamageAppliedReceipt` 已经携带：

- `ReflectedDamage`；
- `LifeSteal`；
- `Knockback`。

但这些值没有完整的目标 owner 和提交路径：

- 反射伤害由谁重新提交；
- 吸血由谁写入 Life；
- 击退由谁提交给 Movement；
- 副作用是否拥有独立的 request id；
- 原始命中被拒绝后副作用是否撤销；
- 部分成功时哪些副作用生效。

结果是 `DamageAppliedReceipt` 同时承担了命中结果和多个后续效果的语义，但没有对应的消费闭环。

相关代码：

- `src/NSSLC/Share/Combat/System/DamageMitigationResult.cs`
- `src/NSSLC/Share/Combat/System/DamageAppliedReceipt.cs`
- `src/NSSLC/Share/Combat/DamageMitigationSystem.cs`

### 2.7 `CombatDamageResultQueue` 是破坏性单消费者模型，但消费者所有权没有完全写死

`ConsumeResults(source)` 会把某个 source 的结果从队列里移除。这个设计只有在“每个 source 只有一个结果 owner”时才安全。

当前仍有这些未决问题：

- 第一个消费者取走结果后，其他消费者只能拿到空队列；
- Projectile、NPC、Player 侧的消费责任依赖注册顺序和约定；
- source 在结果消费前被销毁时，结果如何处理不明确；
- 结果是否需要保留到多个系统确认不明确；
- 没有统一的未处理结果诊断；
- 没有明确区分“单一 owner 消费”和“多个观察者广播”。

相关代码：

- `src/NSSLC/Share/Combat/Component/CombatDamageResultQueueComponent.cs`
- `src/NSSLC/Share/Combat/System/CombatResultDrain.cs`
- `src/NSSLC/Projectile/ProjectileDamageResultSystem.cs`
- `src/NSSLC/Npc/NpcCombatResultSystem.cs`
- `src/NSSLC/Player/PlayerCombatResultSystem.cs`

### 2.8 Projectile 的 owner 关系和命中免疫生命周期仍需明确

Projectile 现在只保留 owner 和按目标句柄记录的命中免疫窗口；Projectile 专属 target acquisition、target revision 和 homing 状态已删除。命中免疫窗口仍需要明确销毁、重建和清理规则。

还没有统一说明：

- 旧 target 的免疫表何时清理；
- Projectile 终止后免疫表是否立即清理；
- 目标 generation 变化后旧免疫记录是否只靠 handle 匹配自然失效。

相关代码：

- `src/NSSLC/Projectile/Component/ProjectileOwnerComponent.cs`
- `src/NSSLC/Projectile/Component/ProjectileHitImmunityStateComponent.cs`

### 2.9 实体创建、网络身份分配和失败清理没有一个统一的提交结果

当前已经有 deferred entity、`EcsServerEntityCreationTicket`、`EntityRuntimeRegistry`、`EntitySpawnFactQueue` 和 `NpcNetworkIdentitySystem`，但它们分散在不同系统中。

还需要对以下失败场景给出明确结果：

- deferred ticket 被 discard 后，registry 是否一定没有残留；
- playback 前销毁实体后，spawn fact 是否一定移除；
- 网络槽位不足时，实体是否一定不会留下；
- 网络槽位已经分配但实体创建失败时，槽位是否释放；
- buffered entity 是否可能继续被后续系统引用；
- 实体 generation 和网络 generation 是否被错误地当成同一个东西。

相关代码：

- `src/NSSLC/Share/Entity/System/EcsServerEntityCreationTicket.cs`
- `src/NSSLC/Share/Entity/System/EntityRuntimeRegistry.cs`
- `src/NSSLC/World/ComponentSystem/EntitySpawn/EntitySpawnSystem.cs`
- `src/NSSLC.Network/NpcNetworkIdentitySystem.cs`

### 2.10 实体结构生命周期的责任虽然分散存在，但没有集中证明

当前同时存在同步创建、deferred 创建、CommandBuffer playback、Add/Remove/Destroy、失败回滚和 runtime handle 注册。

`RuntimeAccess` 只能访问已经存在的值组件，DAG 只能安排节点顺序。它们不能自动保证：

- 组件组合变更何时生效；
- 结构提交失败时哪些状态回滚；
- 旧 Arch entity 句柄何时彻底失效；
- 实体重建后旧关系、旧网络槽位和旧 owner state 如何清理；
- 结构变更和跨域事实之间如何保持一致。

这更像是现有实现缺少一组完整行为证明，而不是已经确定需要一个通用实体事务框架。

## 3. 已有部分实现，但没有真正闭合的问题

### 3.1 Item 有 revision，但请求没有携带 expected revision

`ItemState` 已经有 `Revision`，但以下请求没有真正使用它：

- `InventoryPickupRequest`；
- `PlayerItemUseRequest`；
- Item consume/update 请求；
- 其他库存相关操作。

请求主要携带 slot、stack、player 和 actor，没有稳定表达：

- 请求看到的是哪个 revision；
- 请求针对的是哪一个物品实例；
- 容器当前是哪一代；
- 请求是否已经执行过；
- 网络包是否是旧包；
- 重放时如何去重。

### 3.2 Item 容器身份仍然是进程内地址

当前库存容器使用：

```text
ContainerId = entity.Id + 1
```

这个值在当前进程里可以工作，但不能稳定表达：

- 存档恢复后的容器；
- 实体销毁后重新创建的容器；
- 网络重连后的旧请求；
- 跨进程或跨服务器迁移；
- 同一个实体身份的不同 generation。

因此当前 Item identity 适合进程内运行，不足以支持持久化和可靠重放。

### 3.3 Buff、DoT 和 Attribute 的来源身份还不够完整

目前一些来源只保存 `long SourceId`，而不是完整的来源身份，因此会丢掉：

- 来源实体 handle；
- world scope；
- generation；
- faction；
- element；
- 来源是否仍然存活；
- 来源是哪个 item instance 或 prefix；
- 来源是否已经被销毁或重建。

其他未闭合点包括：

- Buff refresh 先移除旧 modifier，再尝试添加新 modifier，中间失败时没有回滚；
- 多个来源的周期效果缺少统一的 operation id；
- 同一 Buff 同时声明属性恢复和周期治疗时，是否允许两种效果并存没有明确 schema；
- 一些 `AttributeKind` 只有枚举和 metadata，没有完整 owner 和读写闭环；
- `StunComponent` 已存在，但移动域还没有消费者；
- `BuffApplyRequestComponent` 当前没有完整的内容侧生产者闭环。

相关文档和代码：

- `src/NSSLC/Share/Attributes/README.md`
- `src/NSSLC/Share/Attributes/Buff/README.md`
- `src/NSSLC/Share/Attributes/Buff/System/ActiveBuff.cs`
- `src/NSSLC/Share/Combat/Command/DamageRequest.cs`

### 3.4 Life、Shield 和 Mana 还没有统一的资源提交语义

当前存在几种不同的资源变化路径：

- Combat 直接提交 Life；
- Combat 通过 Attributes 窄接口消费 Shield；
- Player 通过 LifeRestore 请求治疗或复活；
- `ItemUse` 定义了 `ManaCost`，但没有 `ManaComponent`、Mana owner 或 Mana 结果模型。

还没有统一解决：

- Life 和 Shield 是否必须原子提交；
- Shield 消费成功但 Life 提交失败时如何处理；
- Mana 不足时物品使用是否回滚；
- 物品、弹药和 Mana 如何关联为一次使用操作；
- 资源结果如何回到网络层；
- 重复使用请求如何去重。

### 3.5 Projectile 命中链的“预扣、请求、回执、终止”顺序依赖隐含约定

当前流程大致是：

```text
预扣穿透
  → Combat damage request
  → Combat result
  → 确认或回滚
  → 可能终止 Projectile
```

以下情况没有完整定义：

- 同一命中重复入队；
- 旧回执晚到；
- Projectile 已经终止但回执随后到达；
- 终止和命中确认同时到达；
- 回执未知；
- 回执与 pending 状态不匹配；
- 穿透确认和 Projectile 销毁的优先级。

### 3.6 同一 owner 的多个节点写同一组件，没有统一的 manifest 级策略

当前多个节点都可能声明写 `MovementIntent`，例如：

- `PlayerInputApply`；
- `NpcMovementIntent`；
- `ProjectileTileResolution`；
- `MovementIntentOwner`。

`MovementAccess` 自己有优先级和来源裁决，所以现在还能维持一定秩序。但 StaticDAG 主要检查不同 owner 之间的写冲突，对“同一个 owner 的多个节点怎么写、谁优先、是否允许覆盖、结果如何保留”没有统一表达。

安全性仍然依赖 MovementAccess 的具体实现，而不是完整的协作图契约。

## 4. Scheduling 自身的架构问题

### 4.1 DynamicPlan 实际没有成为执行器的唯一事实来源

当前 `EcsServer` 真正执行的是：

```text
EcsSegmentPlan
  → EcsBarrierExecutor
```

`DynamicPlan` 会被创建、打印和传给 `RuntimeAccessFrame`，但没有真正接管系统执行顺序或启停。

当前现实更接近：

```text
EcsSegmentPlan 决定执行顺序
DynamicPlan 提供计划身份和部分访问声明
RuntimeAccessFrame 提供访问授权
```

设计文档描述的“DynamicPlan 决定活跃节点和真实执行图”还没有真正实现。

相关代码：

- `src/NSSLC.Infrastructure/Scheduling/EcsServer.cs`
- `src/NSSLC.Infrastructure/Scheduling/DynamicPlan.cs`
- `src/NSSLC.Server/Registration/SchedulingRuntimeCatalog.cs`

### 4.2 RuntimeAccessFrame 仍然可以被重新构造出任意节点和访问声明

`EcsRuntimeAccessFrame.For(...)` 可以接收调用方传入的：

- `NodeId`；
- `GroupId`；
- `RuntimeReads`；
- `RuntimeWrites`。

它主要检查组件目录能力，没有严格证明这个节点属于当前激活的 `DynamicPlan`。

潜在后果是：

- 访问帧的身份可能来自调用方伪造；
- 不在当前计划里的节点可能获得访问租约；
- 计划、节点和访问权限没有完全绑定；
- 运行时授权还不是由当前计划唯一派生出来的。

### 4.3 RuntimeAccess 使用了伪造或兜底的节点和协作组身份

`TimedSystem.BindRuntimeAccess` 中使用：

```text
NodeId(Key.ToString())
```

如果当前 `DynamicPlan` 找不到该节点，还会退回：

```text
GroupId("server.runtime")
```

并使用注册时的 `RuntimeReads/RuntimeWrites`。

当系统不在当前计划中时继续运行，只是换一套假的身份，会掩盖注册表、DynamicPlan 和执行器之间的错位。

### 4.4 owner state 的实际生命周期和注释不一致

注释说 owner state 会随着访问 frame 结束而丢弃，但 `_ownerStates` 实际上是 `EcsServer` 级别的字典，会被多个 tick、多个系统和多个访问 frame 共享。

目前只靠 `MovementArbitrationState` 自己清理 tick stamp，不能保证未来其他 owner state 不会：

- 从一个 tick 泄漏到下一个 tick；
- 从一个 World 泄漏到另一个 World；
- 从旧 plan 泄漏到新 plan；
- 在实体销毁后继续保留；
- 在 plan 切换后继续使用旧状态。

### 4.5 DynamicPlanController 没有接入 EcsServer 的真正 tick 边界

`DynamicPlanController` 自己有 pending/current/in-tick 状态，但：

- `EcsServer` 没有真正持有它；
- 执行器不会根据它切换；
- 访问 frame 不由它统一创建；
- 旧 frame 的失效和新 plan 的启用没有绑定；
- pending/current 状态没有并发保护。

当前它更像一个独立验证类，而不是服务器调度的一部分。

### 4.6 生产 manifest 只有一个大协作组，不能表达真实的协作子图

`SchedulingRuntimeCatalog.CreateProductionManifest` 当前主要生成：

```text
server.tick
```

节点按注册表顺序排列，边也主要是连续节点之间的线性边。

因此 DynamicDAG 当前不能真实表达：

- Projectile 子图；
- NPC 子图；
- Combat 子图；
- Inventory 子图；
- 网络投影子图；
- 功能组独立启停；
- 组之间的依赖闭包；
- 某个功能停用后的合法剩余计划。

### 4.7 Scheduling 声明的 RuntimeReads/Writes 和真实执行顺序可能不一致

RuntimeAccess 声明来自注册表和 manifest，但真正执行顺序仍由手工维护的 `EcsSegmentPlan`、DataFlow 和注册顺序共同决定。

因此可能出现：

- manifest 认为节点已经激活，但执行器没有运行它；
- RuntimeAccess 允许读写，但实际屏障顺序不满足预期；
- DataFlow 改了，RuntimeReads/Writes 没同步；
- 组件声明与真实代码访问不一致；
- 计划日志看起来正确，但运行行为仍由旧表决定。

### 4.8 手工维护的读写声明不会随着系统代码自动更新

当前读写集、RuntimeReads、RuntimeWrites 和 DataFlow 都是手工表格或注册声明。

系统改动后，如果开发者只改了实际代码，没有同步声明，可能出现：

- 启动时过度拒绝；
- 访问运行时失败；
- 访问声明过宽；
- DAG 顺序没有随真实依赖改变；
- 测试通过但实际系统顺序已经不对。

## 5. 公共示例和接口层面的问题

### 5.1 BasicFramework 示例仍把 Movement 和 Combat 合并在同一个 AI 输出模型里

`ExampleAiIntent` 同时包含：

- Move；
- StopMoving；
- Jump；
- BeginAttack；
- CancelAttack；
- TargetRevision；
- RequestId。

`ICombatAiEnvironment` 也同时提供 Movement 与 Combat 语义。

这和已经确认的组件边界规则冲突：AI 输出应该只属于一个明确 owner。即使它目前只是示例，也会继续向使用者传递“一个 AI union 可以同时提交移动和战斗”的模型。

相关代码：

- `src/NSSLC/Share/AI/BasicFramework/Examples/ExampleAiIntent.cs`
- `src/NSSLC/Share/AI/BasicFramework/Examples/ExampleCombatAiEnvironment.cs`
- `src/NSSLC/Share/AI/BasicFramework/ICombatAiEnvironment.cs`
- `src/NSSLC/Share/AI/BasicFramework/Actions/AttackAction.cs`

### 5.2 部分组件已经有名字和类型，但没有完整的生产者—消费者闭环

当前比较明显的例子包括：

- `StunComponent` 没有移动消费者；
- `BuffApplyRequestComponent` 没有完整内容侧生产者；
- `ManaCost` 有定义但没有 Mana 状态；
- 一些 `AttributeKind` 只有枚举和 metadata；
- 某些 Combat 副作用只计算不提交；
- 某些结果队列只有生产者和单边消费，没有失败或未处理结果。

这些类型容易给人一种“功能已经存在”的错觉，实际上只是数据类型先建出来了。

## 6. 三个总问题

上面的具体问题可以归纳成三个更大的缺口：

### 6.1 状态转移没有完全定义

实体、物品、生命、护盾、Mana 和 Buff 都有跨域变化，但失败、重复和回滚语义没有统一闭合。

### 6.2 结果关联没有完全定义

Projectile 命中、Combat 回执、Buff refresh、物品使用和资源变化都缺少完整的 request、revision 或 operation 关联。

### 6.3 调度计划还没有完全接管执行

DynamicPlan、RuntimeAccessFrame、owner state 和真实执行器之间仍然存在两套事实来源。

## 7. 问题优先级的现实划分

这份清单不等于“立即创建 26 个新模块”。更实际的划分是：

### 7.1 应该先处理的真实行为风险

- 拾取的数量守恒和两步提交问题；
- Buff 单值请求覆盖；
- Life restore 的复活/治疗歧义；
- 护盾部分修改后返回失败；
- Projectile 回执没有按 request id 关联；
- Combat 回执副作用没有消费者。

### 7.2 应该先补证据或明确 owner 的问题

- deferred entity、registry、spawn fact 和网络槽位的失败清理；
- target 销毁、重建和 generation 失效；
- Combat 结果队列的单消费者所有权；
- owner state 的真实生命周期；
- 同一 owner 多节点写入的裁决规则；
- 组件生产者—消费者闭环。

### 7.3 有真实需求后再扩展的协议问题

- 持久化或跨进程的 `ItemInstanceId`；
- 存档恢复和网络重放所需的 container generation；
- Mana 资源提交协议；
- 通用跨资源事务；
- 多消费者广播和结果保留；
- DynamicPlan 热切换；
- 面向所有关系的通用反向索引。

## 8. 后续逐项判断时的最小问题集

每一个问题后续只需要先回答以下五件事：

1. 谁拥有这份状态；
2. 收到什么输入；
3. 成功和失败分别是什么；
4. 重复、过期和未知结果怎么处理；
5. 用哪个真实行为验证它已经闭合。

只有在这五件事无法由现有模块清楚表达时，才考虑新增一个更深的模块或接口。此文档本身不预先决定具体实现名称。
