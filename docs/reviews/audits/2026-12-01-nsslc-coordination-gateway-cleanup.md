# NSSLC 协作系统与入站网关接入后的删减清单

2026-12-01。审计对象是当前工作树 `src/NSSLC`。按 `Terraria.Components.csproj` 的编译范围检索了 13 个目录下的 571 个 C# 文件，再核对候选的构造、读写、注册、配置和仓内测试。服务器、网络层和测试只用来确认谁还在调用。工作树已有未提交的网关接入和投射物迁移，本次按磁盘上的实现判定。[编译范围](../../../src/NSSLC/Terraria.Components.csproj#L11) · [生产协作路由](../../../src/NSSLC.Server/Program.cs#L1235)

**优先删除容器变更进入世界物品广播的路径。** 本次实测只改背包槽，两个会话的出站缓冲却各多了一条世界物品消息。地块变更中的旧掉落字段、世界输入临时构造的交互组件和物品提交的重复分派也有明确替代。**优先审核**逐包回执保留多久、拾取在哪一步完成数量转移、掉落物由谁领取。这三项会影响运行中的状态。

## 建议删除或合并的 11 组

1. **从世界物品投影中剔除容器态的 `ItemMutation.Transfer`。** `InventorySystem.TrySetSlotValue` 写背包时，`ItemStore` 把 `Slot = -1` 的容器记录放进待投影队列。`IItemProjectionSource.DrainMutations()` 取出整批，世界投影把 Transfer 落入包 21 的默认分支。实测只给背包放一支火把，世界物品数为 0，两个活动会话却都得到 `MessageId=21, Slot=-1`。建议收窄世界物品投影的输入，保留容器记录、成功改槽的包 5 回显，以及拾取后真实世界槽的更新或退役。[背包提交](../../../src/NSSLC/Share/Inventory/InventorySystem.cs#L137) · [容器态入队](../../../src/NSSLC/Share/Item/System/ItemStore.cs#L772) · [投影端口](../../../src/NSSLC/Share/Item/Query/IItemProjectionSource.cs#L14) · [全量取出](../../../src/NSSLC/Share/Item/System/ItemStore.cs#L158) · [实际包型](../../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs#L162)

2. **删 `WorldMutation.DropItemType`、`DropStack` 及合并时搬运掉落值的代码。** 拆块已经在操作结果里产出掉落，两个 World 提交入口逐操作写 `WorldDropFact`。网络投影又合并了一遍 `DropItemType`，但组地块包只读坐标和当前地块，生成物品读的是掉落队列。保留地块的前后值和逐操作掉落。验收看同格拆后放恢复原状时，仍只派发一次掉落。[地块副本](../../../src/NSSLC/World/System/WorldMutation.cs#L15) · [两条掉落路径的分叉](../../../src/NSSLC/World/System/WorldRuntime.cs#L227) · [投影和派发](../../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs#L92) · [拆后放断言](../../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L515)

3. **删 `WorldInputApplySystem.BuildRequest` 及外部输入路径上的临时 `WorldInteractionResultComponent`，收回 `WorldInteractionSystem.LastOutcome`。** 一条包 17 已有玩家、序号和地块参数。执行时先把它抄成实体请求，再造实体结果，只取其中的状态和失败原因写回 `WorldInputResult`。内部提交路径则把掉落暂存在系统的“上一次结果”属性里，下一句再取。两处都可直接使用本次调用的 `WorldInteractionResult`，仅在真正写实体结果槽时转换。保留实体读格返回的 Tile、失败原因、序号和 tick 的校验。整套实体槽的去留见审核第 5 项。[外部路径](../../../src/NSSLC/World/WorldInputApplySystem.cs#L39) · [临时请求](../../../src/NSSLC/World/WorldInputApplySystem.cs#L110) · [内部路径](../../../src/NSSLC/World/WorldInteractionSystem.cs#L64) · [请求构造约束](../../../src/NSSLC/World/Component/WorldInteractionRequestComponent.cs#L12)

4. **合并 `ItemSystem.ApplyExternal` 与 `Apply` 的五个分支，删掉先填零、后补齐的 `ItemInputResult`。** 两处分别分派 Create、Update、Release、Retire、Consume，逐项调用同一 `ItemStore` 方法并传入相同业务参数。外部入口先把序号和两个 tick 写成 0，再由调用方用 `with` 覆盖。Item 内保留一份执行逻辑，外部入口掌握真实来源和 tick 时一次构造回执。外部请求仍在 `ItemTick` 前做距离校验，内部请求仍在后置 Commit 消费。[两份分派](../../../src/NSSLC/Share/Item/ItemSystem.cs#L42) · [第二个分派入口](../../../src/NSSLC/Share/Item/ItemSystem.cs#L100) · [补写回执](../../../src/NSSLC/Share/Item/ItemInputApplySystem.cs#L70)

5. **删 `ProjectileRuntimeRegistry` 转发壳。** 当前服务器用已有的 `EntityRuntimeRegistry` 构造它，局部变量此后没有被读取。真正生成、销毁和结算的系统拿到的是共享实体注册表。投射物验证仍经这个壳调用 Allocate、Register 和 TryResolve，可直接改用同一实例。共享表中的 `RegisterEntity`、`RegisterOwner` 也只有转调 `Register` 的声明。保留共享表上的世界作用域、双向句柄索引及代次检查。[转发类](../../../src/NSSLC/Projectile/System/ProjectileRuntimeRegistry.cs#L16) · [宿主构造](../../../src/NSSLC.Server/Program.cs#L165) · [实际生成和销毁](../../../src/NSSLC.Server/Program.cs#L213) · [验证调用](../../../Test/Terraria.Components/Terraria.Projectile/Program.cs#L71) · [注册别名](../../../src/NSSLC/Share/Entity/System/EntityRuntimeRegistry.cs#L90)

6. **删 `PlayerAttackIntentAdapter`。** 类型没有仓内生产构造、注册或测试调用。`Submit` 唯一做的事是给 Combat 的入队调用填 `DamageCause.PlayerAttack`。现存玩家攻击处理函数已经直接写同一个队列并填写同一个原因。可独立移除该文件，Combat 对攻击定义和目标的检查仍有真实调用方。[转发方法](../../../src/NSSLC/Player/System/PlayerAttackIntentAdapter.cs#L20) · [入队调用](../../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs#L296) · [Combat 消费](../../../src/NSSLC/Share/Combat/CombatAttackRequestSystem.cs#L37)

7. **删 Buff 内置内容里重复的周期行为声明。** 再生和中毒各把同一个种类、60 tick 和强度 4 写进 `Behaviors` 与 `PeriodicEffects`。两个循环调用同一个 `AddBehavior`，按同一个 `SourceId` 覆盖字典项。今天参数相等，若只改一处，后读的值会覆盖先读的值。保留 `BuffPeriodicEffect` 作为周期定义，普通行为只表达眩晕、隐形等种类，再去掉 `BuffBehaviorContribution` 的周期字段。再生的数值属性贡献有独立用途。现有验证已经分别检查周期定义与普通行为。[重复内容](../../../src/NSSLC/Share/Attributes/Buff/System/BuffContent.cs#L47) · [重复解释与按源写入](../../../src/NSSLC/Share/Attributes/Buff/StatusEffectBehaviorSystem.cs#L53) · [定义验证](../../../Test/Terraria.Components/Terraria.Attributes/Program.cs#L133)

8. **删聊天广播里重复的五个消息字段及一份 `DisplayText`。** `ChatSystem.Publish` 用相同频道、作者、正文、作者 ID 和 tick 分别构造 `ChatBroadcast` 与 `ChatMessage`。两类又各写了一遍显示作者名的规则。可在 Publish 创建一份 `ChatMessage`，广播携带它和颜色、目标，公开消息再写历史。私聊只投递给目标，继续排除在历史之外。[同一生产点](../../../src/NSSLC/Chat/ChatSystem.cs#L261) · [广播字段与格式](../../../src/NSSLC/Chat/System/ChatBroadcast.cs#L12) · [历史字段与格式](../../../src/NSSLC/Chat/System/ChatMessage.cs#L4) · [私聊验证](../../../Test/Terraria.Components/Terraria.Chat/Program.cs#L234)

9. **删实体接触采集里多余的 `SpatialEntitySnapshot` 嵌套和速度读取。** 捕获阶段为每个碰撞体读速度，补上默认着地、液体、子步，再用 `SpatialBody` 包一遍。唯一的 `FindContacts` 实现只读实体、位置、碰撞形状和碰撞能力。`SpatialBody` 直接持有这四项即可。空间运动求解器确实读取完整快照，继续使用原类型。[捕获](../../../src/NSSLC/Share/Physics/ContactFact/PhysicsContactCaptureSystem.cs#L54) · [检测所读字段](../../../src/NSSLC/Share/Physics/CollisionGeometry/EntityCollisionSystem.cs#L32) · [运动求解的独立调用](../../../src/NSSLC/Share/Physics/SpatialSimulation/SpatialSimulationCoordinatorSystem.cs#L101)

10. **删除史莱姆规则的单元素列表和 `NpcAiTargetFact.Revision`，已完成。** 原规则每次只返回一条意图，目标修订值只随有无目标在 0 和 1 之间取值。12 月 2 日将规则并入行为，目标采集并入现有快照提供器。[行为输出](../../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs#L96) · [目标值](../../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiTargetFact.cs) · [目标采集](../../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiSnapshotProvider.cs#L65)

11. **合并两个事实队列重复的单例查找实现。** `PlayerInputCommitFactQueue`、`WorldDropFactQueue` 各实现了查询、计数、缺失时创建、重复时报错。仓内已有 `SingletonComponent<T>.Require`，可以补齐两处确实共用的查找或 `Ensure` 操作，删掉两个私有 `TryFind`。保留按 World 隔离、组合期创建、重复宿主报错，以及各自的事实组件和消费时点。[玩家事实队列](../../../src/NSSLC/Player/Command/PlayerInputCommitFactQueue.cs#L19) · [掉落事实队列](../../../src/NSSLC/World/Command/WorldDropFactQueue.cs#L17) · [共享查找](../../../src/NSSLC/Share/Entity/Component/SingletonComponent.cs#L23)

## 需要审核的 12 项

### 影响运行中状态的决定

1. **谁消费 `WorldInputResult`、`ItemInputResult`，逐条回执保留多久？** 两个输入组件都把结果追加到独立的 `_results`。容量只约束待处理请求。生产提交每条都写，仓内调用 `DrainResults()` 的是入站验证和重放。容量设为 1 的两个队列，各循环 512 次后请求均为 0，回执均为 512。建议保留按来源关联的逐条结果，根据用途选定生产消费点，或只为诊断保留有界历史。地块最终快照无法回答某一次操作为何遭拒。[World 容器](../../../src/NSSLC/World/Component/WorldInputRequestQueueComponent.cs#L19) · [Item 容器](../../../src/NSSLC/Share/Item/Component/ItemInputRequestQueueComponent.cs#L19) · [逐条结果契约](../../architecture/2026-12-01-server-ingress-domain-input-design.md#L60) · [重放读者](../../../Test/NSSLC.Server/Terraria.Server.IngressReplay/Program.cs#L210) · [物品回执读者](../../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L404)

2. **拾取能否退役“先插库存、再发 Consume 扣世界”的两次提交？** 实际链是 `ItemTickSystem` 把槽和一份 `ItemStack` 入队，`InventoryPickupRequestSystem` 先 `TryInsert`，再按实收数量排一个 `ItemRequest.Consume`。`ItemStore.TryTransferToContainer` 已能在同一把锁里改址，仓内直接调用只见于测试，而且它要求目的地址为空。建议先确定由谁选择/合并库存槽并一次提交，再退役拾取专用的对账请求。审核需覆盖已有同类堆、部分接收、多个目标槽和失败后数量守恒。[拾取生产](../../../src/NSSLC/Share/Item/ItemTickSystem.cs#L216) · [两次提交](../../../src/NSSLC/Share/Inventory/InventoryPickupRequestSystem.cs#L57) · [已有改址的限制](../../../src/NSSLC/Share/Item/System/ItemStore.cs#L544) · [当前部分拾取验例](../../../Test/Terraria.Components/Terraria.WorldItem/Program.cs#L665)

3. **无人在线时是否应照常生成掉落物，多人在线时应预留给谁？** 目标域的 `WorldDropFact` 只带坐标、类型、数量。它的生产消费者在网络投影中，零 Active 会话时先返回，事实留在队列里。有人在线时投影用 `activeSessions[0]` 同时填写 Actor 和 ReservedFor，多人时这个值来自会话枚举顺序。独立世界中先留下一条掉落，再加入会话 31 和 52，实际创建请求的 Actor 和 ReservedFor 都是 52。请确定公开掉落或按动作发起者预留，以及离线世界的生效时点。若由游戏规则决定，World→Item 的交接应按原约定时点独立于网络受众推进。[事实字段](../../../src/NSSLC/World/Command/WorldDropFact.cs#L8) · [权威发生点](../../../src/NSSLC/World/WorldInputApplySystem.cs#L51) · [空受众分支](../../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs#L87) · [预留值](../../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs#L124)

4. **玩家移动、选槽、改槽是否都需要经过同一份 `PlayerInputRequest` 和含所有字段的回执？** 三种请求共用位置、Movement 和物品字段，位置提交给库存字段填零，库存提交又读取位置。Item 只需截至入站序号的位置，出站只需成功的改槽事实。另有明确的容量差异，玩家 `TryEnqueueAll` 对合法列表永远返回 true，实测一批 512 条全收，世界与物品队列会拒绝满队列。建议先定玩家批次的容量及两个消费者所需字段，再决定是否把槽值直接交给 Inventory。包 13 的位置与选槽需一起取得容量，旧消息不能借用稍后移动的位置。[请求](../../../src/NSSLC/Player/Command/PlayerInputRequest.cs#L13) · [回执](../../../src/NSSLC/Player/System/PlayerInputCommitFact.cs#L17) · [实际写入](../../../src/NSSLC/Player/PlayerInputRequestSystem.cs#L79) · [玩家入队](../../../src/NSSLC/Player/Component/PlayerInputRequestQueueComponent.cs#L19) · [包 13 整批交接](../../../src/NSSLC.Network/Communication/Coordination/ServerCoordinationIngress.cs#L123) · [距离读者](../../../src/NSSLC/Share/Item/ItemInputApplySystem.cs#L148) · [槽位回显读者](../../../src/NSSLC.Network/PlayerInputNetworkProjectionSystem.cs#L72)

5. **还需要每个玩家的旧世界交互请求槽和结果槽吗？** 默认协作路由已接管包 17，但可选的旧 handler 仍会写 `WorldInteractionRequestComponent`，后置节点支持 ReadTile 并写 `WorldInteractionResultComponent`。玩家模板甚至预装一个 tick 0、坐标 (0,0)、`IsPending = true` 的真实读请求。建议先取消这个占位读格，再决定是否支持旧宿主和内部读格回执。如果保留旧宿主，要保留其接收入口。若退役，需同步移除模板、注册和后置消费者。[模板](../../../src/NSSLC.Server/Registration/PlayerEntityDefinition.cs#L76) · [待处理标志](../../../src/NSSLC/World/Component/WorldInteractionRequestComponent.cs#L36) · [旧 handler](../../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs#L244) · [可选宿主调用](../../../src/NSSLC.Network/Communication/Session/CommunicationSessionTickSystem.cs#L161) · [内部读格](../../../src/NSSLC/World/WorldInteractionSystem.cs#L166)

### 影响调度和公共接口的决定

6. **NPC、Player 是否承诺在本 tick 立即移走自己的 Combat 回执？** 两个结果系统遍历实体、按源取走回执，随后丢弃返回值。物理接触回执在独立节点实际确认或回滚命中预算，Combat 也会在下一结果 tick 清理余项。建议在不需要立即排空时成组退役 `NpcCombatResultSystem`、`PlayerCombatResultSystem`、`CombatResultDrain` 及两个注册键。直接删除会改变可观察的队列长度，当前 NPC 验证明确断言同 tick 变为 0，调度基线也列了两个键。需先确认这个契约和未来命中反馈的接收方。[NPC 排空](../../../src/NSSLC/Npc/NpcCombatResultSystem.cs#L27) · [玩家排空](../../../src/NSSLC/Player/PlayerCombatResultSystem.cs#L28) · [按 tick 清理](../../../src/NSSLC/Share/Combat/Component/CombatDamageResultQueueComponent.cs#L31) · [物理结算](../../../src/NSSLC/Share/Physics/Interaction/PhysicsContactReceiptSystem.cs#L115) · [同 tick 断言](../../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs#L471)

7. **`MovementIntentOwnerSystem` 的空更新是否仍须占一个执行节点？** 它的 Update 只有注释，但生产 DataFlow 把 `MovementIntent` 的写列在它名下。玩家输入与 NPC 移动才实际调用 `MovementAccess.Write`，由该端口仲裁优先级并提交。若需要显式顺序锚点，就把它作为顺序约束记录。若删除节点，应把读写边接到真实写者，再分别检验冻结计划和编译图上 SpatialSimulation 的先后关系。直接去掉节点会动到计划身份与基线。[空更新](../../../src/NSSLC/Share/Physics/Movement/System/MovementIntentOwnerSystem.cs#L23) · [真实写入](../../../src/NSSLC/Share/Physics/Movement/System/MovementAccess.cs#L106) · [NPC 调用](../../../src/NSSLC/Share/AI/AIBehavior/NpcMovementIntentSystem.cs#L67) · [调度声明](../../../src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs#L255)

8. **`AiBehaviorSelectionComponent` 的用途已于 2026-12-01 确认。** 它约束 NPC 查询集合，并向移动分派提供 `BehaviorId`。原审计看到向导和无目标的史莱姆都会进入 Idle，单看阶段会把史莱姆误认成向导。`AiComponent.BehaviorType` 决定绑定的行为类型。12 月 2 日补齐了身份组件的运行时目录登记。[查询条件](../../../src/NSSLC/Share/AI/AIBehavior/NpcBehaviorStateSystem.cs#L21) · [移动分派](../../../src/NSSLC/Share/AI/AIBehavior/NpcMovementIntentSystem.cs#L59) · [史莱姆的 Idle](../../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs#L96) · [身份复核与实启](../../cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md)

9. **装备属性贡献还要保留哪部分生产实现？** `InventoryAttributeContributionSystem` 已显式延期，当前服务器无注册调用。它每次更新为全世界的实体身份建字典，遇到重复即停止整轮。传给 `Rebuild` 的字典和 world 参数在那里均未使用，槽值实际通过容器地址读取。保留未来装备贡献需求与保留这份旧实现可以分别决定。另有 `AttributeContributionKind` 和到 `AttributeSourceCategory` 的映射，目前仓内调用只见于枚举 11 种取值的验证。审核其是否作为内容契约发布。[身份扫描](../../../src/NSSLC/Share/Inventory/InventoryAttributeContributionSystem.cs#L52) · [实际槽位读取](../../../src/NSSLC/Share/Inventory/InventoryAttributeContributionSystem.cs#L84) · [延期范围](../../plans/2026-11-20-attribute-system-execution-plan.md#L216) · [映射验证](../../../Test/Terraria.Components/Terraria.Npc.Ai/SharedApiUsage.cs#L76)

10. **Emission 和接触响应是否对外提供逐条诊断明细？** `ItemUseEmissionResult`、`EmissionDrainResult`、`EntityContactResponseResult`、`TileContactResponseResult` 都随系统的 Results 列表公开。列表每 tick 清空，发射、生成、伤害请求和预算结算分别另有实际通路。仓内读取这些列表的是验证程序。若只需观察最终效果，可以收掉对应结果模型和列表。若要诊断每一种拒绝，保留所需的状态和关联键。这里与审核第 1 项的跨 tick 积累有不同的生命周期。[物品发射明细](../../../src/NSSLC/Share/Emission/ItemUseEmissionSystem.cs#L49) · [发射处理明细](../../../src/NSSLC/Share/Emission/EmissionDrainSystem.cs#L33) · [实体接触明细](../../../src/NSSLC/Share/Physics/Interaction/PhysicsEntityResponseSystem.cs#L49) · [地块接触断言](../../../Test/Terraria.Components/Terraria.Physics.Interaction/Program.cs#L123)

11. **包 82 的编解码是否继续放在共享 Chat？** `ChatNetTextFrame`、`ChatFrameRejection` 处理字节长度前缀、UTF-8、模块号和作者字节，调用方是网络适配器与出站投影。Chat 规则还直接引用线路作者常量。包 82 仍由旧 handler 处理。建议迁出共享域内的线路职责，保留网络输入校验及网络投影编码，聊天能力、命令、受众和历史继续由各自现有入口处理。[帧解码](../../../src/NSSLC/Chat/System/ChatNetTextFrame.cs#L73) · [入站调用](../../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs#L487) · [领域引用](../../../src/NSSLC/Chat/ChatSystem.cs#L274) · [出站调用](../../../src/NSSLC.Network/ChatNetworkProjectionSystem.cs#L76)

12. **AI 示例是否属于对外发布的组件 API？** `Share/AI/BasicFramework/Examples` 的 17 个 C# 文件随组件 DLL 编译，包括示例移动组件、目标组件、攻击反馈和另一套史莱姆行为。示例命名空间在目录外的代码引用只见于 NPC 验证，正式史莱姆由 `Terraria.Unshared.Npc` 注册。如果示例只是教学与验证材料，可整组移出生产编译并让验证项目承接。HTN、GOAP 的移植库需独立判断。[编译通配](../../../src/NSSLC/Terraria.Components.csproj#L15) · [示例入口](../../../src/NSSLC/Share/AI/AIBehavior/Examples/ExampleAiUsage.cs#L4) · [示例读者](../../../Test/Terraria.Components/Terraria.Npc.Ai/SharedApiUsage.cs#L40) · [正式史莱姆注册](../../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiRuntime.cs#L94)

## 复核范围与基线

网关决定是否放行，协作层为当前接管的六类包交接输入，领域节点在自己的提交点执行。外部 Item 队列与内部 Item 队列的执行时点不同。玩家前后位置事实用来重建某条物品请求到达时的距离。掉落逐操作记账而地块最终值按坐标合并。这些差异直接约束上面的删减范围。[会话交接](../../../src/NSSLC.Network/Communication/Session/CommunicationSessionTickSystem.cs#L175) · [领域输入设计](../../architecture/2026-12-01-server-ingress-domain-input-design.md#L20) · [距离计算](../../../src/NSSLC/Share/Item/ItemInputApplySystem.cs#L137)

在仓库根目录，使用 `global.json` 指定的 .NET SDK 10.0.400。下表每个项目都执行了以下两条命令，`$project` 是该项目的 `Test/<边界>/<项目名>/<项目名>.csproj`。每次构建退出码 0、0 警告、0 错误，验证进程退出码均为 0，逐项确认了 `Build/bin/<项目名>/Debug/net10.0/<项目名>.dll`。

```powershell
dotnet build $project --no-restore --nologo --verbosity minimal
dotnet run --project $project --no-build --no-restore
```

| 验证项目所在边界 | 本次运行的项目 |
| --- | --- |
| `NSSLC.Server` | `Terraria.Server.IngressApply`、`Terraria.Server.IngressReplay`、`Terraria.Server.BarrierSide` |
| `Terraria.Components` | `Terraria.WorldItem`、`Terraria.Projectile`、`Terraria.Npc.Ai`、`Terraria.Attributes`、`Terraria.Chat`、`Terraria.Emission`、`Terraria.Physics.Interaction` |

另用 PowerShell 在内存中加载本次生成的 `Terraria.Components.dll` 检查队列容器。对 World 和 Item 各建容量为 1 的队列，每轮用单元素批次调用 `TryEnqueueAll`，确认再入一批被拒，随后 `Drain()` 并 `Record` 一个值。512 轮后两者均为 `Count=0, ResultCount=512`，显式 `DrainResults()` 才归零。玩家队列则接受了 512 个元素的单次批入。这项探针测的是容器行为，使用的是默认值请求和回执，未通过网络发包。

另以两套隔离的 Arch World 调用本次构建的 `WorldNetworkProjectionSystem.Update`。第一套仅执行 `TrySetSlotValue(槽 0, 火把 × 1)`，世界物品数为 0，两份活动会话缓冲各收到一条 `(21, -1)`。第二套先记录一条 `WorldDropFact`，无会话推进后有 1 条掉落事实、0 条物品请求。加入会话 31 和 52 再推进后有 0 条掉落事实、1 条创建请求，Actor 和 ReservedFor 均为 52。观测点为 ECS 队列及出站缓冲，未连接客户端。

本轮交付为源码审计，生产代码未改动。运行结果记录当前行为。删改后的等价性、仓外插件对公开 API 的依赖和真实客户端表现仍需在对应改动时验证。
