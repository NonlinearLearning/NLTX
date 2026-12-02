# NSSLC 协作系统与网关接入后的 11 组删除与合并计划

2026-12-01 · **已执行，11/11 组完成。** 编号对应审计报告。依据为当前工作树，包括尚未提交的网关接入和投射物迁移。实施范围以 `src/NSSLC` 为主，调用迁移涉及 `src/NSSLC.Network`、`src/NSSLC.Server` 和对应验证项目。[原始审计](../reviews/audits/2026-12-01-nsslc-coordination-gateway-cleanup.md) · [入站提交设计](../architecture/2026-12-01-server-ingress-domain-input-design.md)

## 执行次序

| 顺序 | 审计组号 | 安排依据 |
| --- | --- | --- |
| 先修出站错误 | 1 | 只改背包，两个活动会话都收到世界物品包。先把这个复现写进验例，修复可单独交付。 |
| 再清理提交路径 | 2 → 3，另做 4 | 第 2 组先锁定逐操作掉落，第 3 组改写同一结果的传递方式。第 4 组复用物品写入逻辑，可以独立实施。 |
| 移除转发层 | 5、6 | 两组各有明确的现行入口，可分别删除和回退。 |
| 收窄领域模型 | 7、8、9、10 | 四组分别涉及 Buff、聊天、接触采集和 NPC AI，可逐组验收。 |
| 收尾合并查找 | 11 | 复用第 1、2、4 组的玩家输入与掉落验例，检查生产者和消费者取得同一队列。 |

每组将生产改动、调用迁移和该组断言作为一个可回退的变更。方框列出实施后要验证的结果。原审计已运行 10 个验证项目，并在隔离世界复现了第 1 组的错误包。服务端的观察点是领域状态、队列和会话出站缓冲。[审计基线与复现](../reviews/audits/2026-12-01-nsslc-coordination-gateway-cleanup.md#L61)

## 分组实施与验收

### 1. 从世界物品广播中剔除容器态 Transfer

将 `IItemProjectionSource` 的消费入口收窄为 `DrainWorldMutations()`。由 `ItemStore` 一次取走本批，只向投影返回真实世界槽上的 `Spawn`、`Update`、`Ownership`、`Retire`，保持原顺序。沿用同一待处理队列，保留容器记录与 `ItemStore.DrainMutations()` 的全量读取语义。一次生产投影只消费一次，筛选在展开会话之前完成。网络端显式映射 Spawn/Update 到 21、Ownership 到 22、Retire 到 151，删除把其余种类一律编码成 21 的分支。[物品存储](../../src/NSSLC/Share/Item/System/ItemStore.cs#L158) · [投影端口](../../src/NSSLC/Share/Item/Query/IItemProjectionSource.cs) · [世界投影](../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs#L162)

- [x] 在两个已绑定的活动会话、零世界物品的夹具里，仅由 A 发包 5 给背包放一支火把。同一 tick 运行玩家投影和世界投影，按会话检查缓冲增量。A 恰好收到一个包 5，槽、数量和修订与提交事实一致，B 收到零个包 5，双方收到的 21/22/151 均为零，世界物品数仍为零。非法改槽两边均无回显。现有包 5 常规验例只推进玩家投影，须补上世界投影，采样前由投影自己取走变更。[入站夹具](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L141) · [权威回显](../../src/NSSLC.Network/PlayerInputNetworkProjectionSystem.cs#L72)
- [x] 部分拾取时给出原槽剩余量的包 21，全量拾取时给出原槽的包 151。容器转回世界时给新槽发 21，预留状态变化时给真实槽发 22。出站载荷槽号均在 `0 ≤ slot < ItemStore.SlotCount` 范围内，第二次投影无重复。入站包 21 的槽号 400 仍可请求分配真实槽。容器记录可按地址查询，转移前后总量相等。[双态转移](../../src/NSSLC/Share/Item/System/ItemStore.cs#L527) · [物品验证](../../Test/Terraria.Components/Terraria.WorldItem/Program.cs)

### 2. 从地块变更删除掉落字段

从 `WorldMutation` 删除 `DropItemType`、`DropStack`，同步删掉 `WorldRuntime.RecordMutationUnsafe`、`WorldMutationRules.Create/Merge` 的掉落参数，以及世界投影合并同格时挑选掉落类型的代码和旧注释。地块变更只保留坐标、首次 `Previous` 和最终 `Current`，沿用抵消规则和有界排空。拆块仍由 `WorldRuntime.TryBreakTile` 计算掉落，外部输入与实体交互各对自己成功的操作写一条 `WorldDropFact`。`WorldInteractionResult` 和 `WorldInputResult` 的同名字段仍表达单次操作的结果。[合并规则](../../src/NSSLC/World/System/WorldMutationRules.cs) · [拆块提交](../../src/NSSLC/World/System/WorldRuntime.cs#L227) · [掉落消费](../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs#L115)

- [x] 先放好一块 type 1 地块并排空初始化变更，再在同一 tick 拆掉并原样放回。有活动会话时应得到两条成功回执，仅拆除回执带物品 3 × 1。该坐标净变更为零，包 20 增量为零。投影后内部创建请求数增加一，下一次 `ItemRequestCommit` 后世界实得物品 3 × 1，再推进一次数量仍为一。拒绝拆除产生零掉落。重放两边各自断言恰好一次，另用现有出站验证检查地块按上限分批排空。[同格拆放验例](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L497) · [双计划重放](../../Test/NSSLC.Server/Terraria.Server.IngressReplay/Program.cs#L293) · [排空上限](../../Test/NSSLC.Network/Terraria.Network.OutboundOrdering/Program.cs#L310)

### 3. 删除外部地块输入的临时组件和 LastOutcome

删除 `WorldInputApplySystem.BuildRequest`、外部路径构造的请求与结果组件，以及 `outcome = Rejected("not attempted")` 占位值。外部执行直接返回本次 `WorldInteractionResult`，调用方用原请求的序号、epoch、目标 tick 和本次执行 tick 记录 `WorldInputResult`。把原由请求组件构造器承担的序号、tick 非负检查移到外部执行的地块写入之前。内部 `WorldInteractionSystem` 用本次调用的局部结果派发掉落，仅在回写实体结果槽时转成 `WorldInteractionResultComponent`，同时传回读格得到的 `Tile`，删除公开的 `LastOutcome`。[外部提交](../../src/NSSLC/World/WorldInputApplySystem.cs#L39) · [内部实体槽](../../src/NSSLC/World/WorldInteractionSystem.cs#L64) · [原非负校验](../../src/NSSLC/World/Component/WorldInteractionRequestComponent.cs#L12)

- [x] 包 17 同格双请求各得自己的序号、状态、失败原因和掉落，反转两个会话的到达顺序时赢家反转。非本 tick、失效玩家、权限不足和不支持的外部操作各返回原有拒绝，地块和掉落均无增量。合法实体读格仍返回实际地块、请求 ID 和 tick，并消费一次请求。连续处理拆除、读格或拒绝时，后一次绝不能继承前一次掉落。直接构造负序号或负 tick 的请求仍抛 `ArgumentOutOfRangeException`，并在写入前失败。此项明确提前了畸形请求的报错时点。沿用第 2 组的单次掉落断言。[世界回执](../../src/NSSLC/World/Command/WorldInputResult.cs) · [争用验例](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L535)

### 4. 合并物品提交的五种操作分派

在 `ItemSystem` 留一个域内执行入口，例如 `TryApply(in ItemRequest request, out string? rejection)`，集中分派 Create、Update、Release、Retire、Consume 并各调用一次相应的 `ItemStore` 方法。后置 `ItemRequestCommit` 用它消费内部队列。前置 `ItemInputApplySystem` 先做现有校验，再用同一入口，从原请求和实际 tick 一次构造完整 `ItemInputResult`。删 `ApplyExternal` 的零值回执、调用方的 `with` 补写和第二份存储分派。未知种类在外部校验和内部执行各自沿用现有拒绝或异常语义。[重复分派](../../src/NSSLC/Share/Item/ItemSystem.cs#L42) · [回执与距离校验](../../src/NSSLC/Share/Item/ItemInputApplySystem.cs#L56) · [宿主两处注册](../../src/NSSLC.Server/Program.cs#L897)

- [x] 给两套独立存储相同的五种操作，分别走前置和后置入口，逐项核对创建参数、预留者、部分消费余量及拒绝时的存储状态。Consume 用领域请求队列驱动。每个外部请求恰有一条含原序号、Actor 对应的 epoch、种类、槽、目标 tick、执行 tick、成功与原因的回执，内部提交产生零条外部回执。包 21/39/151 的结果在 `ItemTick` 取快照前可见。先操作再移动按批初位置判距，先移动再操作按已提交位置判距。投影派发的内部创建到下一 tick 的后置提交才生效。[时序验例](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L415) · [物品存储验例](../../Test/Terraria.Components/Terraria.WorldItem/Program.cs)

### 5. 删除投射物运行时注册表转发层

删服务器中未读取的 `projectiles = new ProjectileRuntimeRegistry(entities)`，将投射物验证中 `registry.Allocate/Register/TryResolve` 等调用直接改到同一个 `entities` 实例，然后删除 `ProjectileRuntimeRegistry.cs`。复核并删除共享表中只转调 `Register` 的 `RegisterEntity`、`RegisterOwner`。生成和终止系统继续共享原表。同步修正 Combat README 和系统输入约束中把旧类型列为当前实现的文字。[转发层](../../src/NSSLC/Projectile/System/ProjectileRuntimeRegistry.cs) · [共享表](../../src/NSSLC/Share/Entity/System/EntityRuntimeRegistry.cs) · [宿主](../../src/NSSLC.Server/Program.cs#L165) · [现行说明](../../src/NSSLC/Share/Combat/README.md#L114)

- [x] 投射物夹具经共享表分配和绑定，命令缓冲播放前句柄查不到实体，播放并完成绑定后正向和反向查询一致。移除再分配同一 UUID 时代次递增，旧句柄与其他世界的句柄均解析失败。运行投射物与发射验证并构建服务器，确认从发射、生成到终止均使用宿主的同一实例。[投射物夹具](../../Test/Terraria.Components/Terraria.Projectile/Program.cs#L70) · [发射验证](../../Test/Terraria.Components/Terraria.Emission/Program.cs)

### 6. 删除 PlayerAttackIntentAdapter

删除无仓内构造、注册或测试调用的 `PlayerAttackIntentAdapter.cs`。`GameCommunicationAdapter.ApplyDamageNpc` 已能用 `DamageCause.PlayerAttack` 向 `CombatAttackIntentQueue` 入队，攻击定义与目标生命由 `CombatAttackRequestSystem` 验证。当前默认服务器创建玩法适配器时未传 NPC 与攻击定义解析器，包 28 在这个配置下会提前返回。[待删类型](../../src/NSSLC/Player/System/PlayerAttackIntentAdapter.cs) · [包 28 分支](../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs#L264) · [默认宿主](../../src/NSSLC.Server/Program.cs#L1247)

- [x] 在 `Terraria.Server.IngressApply` 的玩法适配器夹具里显式提供两个解析器、已登记的攻击定义和有效的活目标。合法包 28 恰产生一条玩家攻击意图，Combat 消费后恰产生一条来源、目标、tick、cause 正确的伤害请求。用默认选项或未知目标重跑，同一队列增量为零。此次删除沿用宿主当前的包 28 配置。[Combat 消费者](../../src/NSSLC/Share/Combat/CombatAttackRequestSystem.cs#L37) · [入站夹具](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L63)

### 7. 统一再生和中毒的周期定义

从 `BuffContent.Regeneration`、`Poison` 的 `Behaviors` 删去重复声明，各保留一个 `BuffPeriodicEffect`。收窄 `BuffBehaviorContribution` 到普通行为种类，删掉其 `PeriodTicks`、`Magnitude` 和对应构造参数，构造时拒绝周期种类。调整 `StatusEffectBehaviorSystem` 的两个读取循环，让普通行为写来源集合，让周期定义按 `SourceId` 生成治疗或伤害条目。沿用叠层倍率、已有条目的 `NextTick` 和到期撤销。再生的 `LifeRegeneration +4` 属性贡献单独保留。[内置内容](../../src/NSSLC/Share/Attributes/Buff/System/BuffContent.cs#L47) · [普通声明](../../src/NSSLC/Share/Attributes/Buff/System/BuffBehaviorContribution.cs) · [物化系统](../../src/NSSLC/Share/Attributes/Buff/StatusEffectBehaviorSystem.cs#L53)

- [x] 在 `Terraria.Attributes` 断言每种周期效果仅有一处定义。单层从应用起满 60 tick，再生恰产生一次强度 4 的恢复请求，中毒恰产生一次强度 4 的伤害请求，各自保留来源。到点前请求数为零，同源重算保留下次触发时间，到期后停止。独立的再生属性仍为 +4，隐身的赋予、可见性投影和撤销仍通过。[效果闭环验例](../../Test/Terraria.Components/Terraria.Attributes/Program.cs#L189)

### 8. 合并聊天历史与广播重复的消息字段

`ChatSystem.Publish` 一次构造 `ChatMessage(Channel, AuthorName, Text, AuthorId, Tick)`。`ChatBroadcast` 改为携带该值、`Color`、`OnlyFor`，保留按目标派生的 `IsPrivate`。仅 `ChatMessage.DisplayText` 负责显示格式，网络投影从 `broadcast.Message` 读取作者和显示正文。公开消息用同一个消息值写历史，私聊仅入投递队列。同步迁移两个验证项目中读取广播字段的断言。[生产点](../../src/NSSLC/Chat/ChatSystem.cs#L261) · [消息格式](../../src/NSSLC/Chat/System/ChatMessage.cs) · [包 82 投影](../../src/NSSLC.Network/ChatNetworkProjectionSystem.cs#L76)

- [x] 在 `Terraria.Chat` 中，一次公开发言增加一条历史且值等于广播携带的消息，作者名只出现一次。运行 `Terraria.Network.ChatLoopback`，比较包 82 的作者字节、正文、颜色和接收会话。两名在线玩家均收到公开发言，只有发起者收到 `/help`，私聊前后历史条数相同。[聊天验证](../../Test/Terraria.Components/Terraria.Chat/Program.cs#L214) · [网络回环](../../Test/NSSLC.Network/Terraria.Network.ChatLoopback/Program.cs#L306)

### 9. 收窄实体接触采集的 SpatialBody

让 `SpatialBody<TEntity>` 直接携带实体、`LocationComponent`、`ColliderComponent`、`EntityCollisionCapabilityComponent`。`PhysicsContactCaptureSystem` 删除速度读取、默认速度及完整快照的构造，`EntityCollisionSystem.FindContacts` 直接读这四项。同步修正调度表里“捕获读速度”的注释。运动求解继续使用完整 `SpatialEntitySnapshot` 中的速度、着地、液体和子步数据。[采集入口](../../src/NSSLC/Share/Physics/ContactFact/PhysicsContactCaptureSystem.cs#L41) · [碰撞检测](../../src/NSSLC/Share/Physics/CollisionGeometry/EntityCollisionSystem.cs#L16) · [运动求解](../../src/NSSLC/Share/Physics/SpatialSimulation/SpatialSimulationCoordinatorSystem.cs#L101)

- [x] 在 `Terraria.Physics.Interaction` 增加从真实采集系统开始的场景。覆盖无速度组件、静止、非零速度三种布局，每种布局分别用相同几何、句柄及遍历顺序同改动前对照，逐条比较接触对、接触点、法线和顺序。互斥掩码或缺少句柄时该对产生零条接触。仍记录原 tick、世界修订和子步 0。运行 `Terraria.Npc.Ai` 的运动用例验证运动求解仍能提交速度、着地和跳跃。[接触队列](../../src/NSSLC/Share/Physics/ContactFact/Component/PhysicsContactQueueComponent.cs) · [接触响应夹具](../../Test/Terraria.Components/Terraria.Physics.Interaction/Program.cs) · [运动验例](../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs#L60)

### 10. 删除史莱姆单元素列表与目标事实的伪修订号

12 月 1 日已删除单元素列表和 `NpcAiTargetFact.Revision`。12 月 2 日继续将 `SlimeAiRules.Calculate` 合入行为。`SlimeAiBehavior` 更新自身跳跃计时和方向后发出一条意图，快照提供器采集目标位置、可见性和存活状态。[行为](../../src/NSSLC/Share/AI/AIBehavior/System/SlimeAiBehavior.cs) · [目标采集](../../src/NSSLC/Share/AI/AIBehavior/System/NpcAiSnapshotProvider.cs) · [逐文件复核](../cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md#11-npc-系统目录逐文件复核)

- [x] 对固定输入逐 tick 比较四个输出字段 `Phase`、`ActionPhase`、`StateSlot0`、`StateSlot1`，每次正常计算恰好一条意图。用可见目标、无目标、隐身目标和改换最近目标覆盖 Chase/Idle、方向与跳跃计时。补一次停止并重新启动史莱姆的对照，检查计时和方向回到初值。复跑现有落地起跳、NPC 移动和网络投影验例。[NPC AI 验证](../../Test/Terraria.Components/Terraria.Npc.Ai/Program.cs) · [隐身目标验证](../../Test/Terraria.Components/Terraria.Attributes/Program.cs#L255)

### 11. 合并两个事实队列的 World 单例查找

在 `SingletonComponent<T>` 共用一次查询和计数的实现。`Require` 保留调用方的缺失诊断，`Ensure` 仅在缺失时创建对应组件及宿主。创建组件的工厂参数放在 `Ensure` 上，使现有 `Require` 调用沿用原有泛型约束。保留 `PlayerInputCommitFactQueue`、`WorldDropFactQueue` 的领域入口，令两者委托给共享实现，删除两份 `TryFind`、查询描述及重复计数。两个世界分别持有自己的组件实例。[共享定位器](../../src/NSSLC/Share/Entity/Component/SingletonComponent.cs#L18) · [玩家队列](../../src/NSSLC/Player/Command/PlayerInputCommitFactQueue.cs) · [掉落队列](../../src/NSSLC/World/Command/WorldDropFactQueue.cs)

- [x] 在 `Terraria.Server.IngressApply` 增加从空 World 起步的验例，对两种组件分别检查 0、1、2 个宿主。缺失时 `Require` 抛错且世界仍为空，组合期连续两次 `Ensure` 返回同一实例并仅创建一个宿主。重复宿主时两种入口均抛 `InvalidOperationException`，诊断含组件名与数量。在两个 World 中分别写入，排空 A 后 B 仍有自己的事实。重跑第 1、2、4 组，确认物品前置校验先读玩家事实快照，玩家投影随后排空，世界掉落按既有时点各消费一次。[入站夹具](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Program.cs#L48) · [玩家事实读写](../../src/NSSLC/Player/Component/PlayerInputCommitFactQueueComponent.cs) · [掉落事实读写](../../src/NSSLC/World/Component/WorldDropFactQueueComponent.cs)

## 交付记录（2026-12-01 执行）

11 组全部落地，验收框已勾选。签名变更如下，仓外调用方需同步迁移。

| 组 | 公开签名变更 |
| --- | --- |
| 1 | `IItemProjectionSource.DrainMutations` → `DrainWorldMutations`（只交出真实世界槽变更）；`ItemStore` 仍保留 `DrainMutations` 作为全量读取 |
| 2 | `WorldMutation` 去掉 `DropItemType`/`DropStack`；`WorldMutationRules.Create/Merge` 去掉掉落参数 |
| 3 | `WorldInteractionSystem.LastOutcome` 删除；`WorldInteractionSystem.ProcessRequest` 改为返回局部结果对 |
| 4 | `ItemSystem.ApplyExternal` → `TryApply(in ItemRequest, out string? rejection)` |
| 5 | `ProjectileRuntimeRegistry` 删除；`EntityRuntimeRegistry.RegisterEntity/RegisterOwner` 删除（统一用 `Register`） |
| 6 | `PlayerAttackIntentAdapter` 删除 |
| 7 | `BuffBehaviorContribution` 只接受普通行为种类，去掉 `PeriodTicks`/`Magnitude`；新增 `BuffBehaviorKinds` 分类 |
| 8 | `ChatBroadcast` 改为携带 `ChatMessage` + `Color` + `OnlyFor` |
| 9 | `SpatialBody<TEntity>` 改为直接持有实体、位置、碰撞体、碰撞能力 |
| 10 | 12 月 1 日将规则输出收窄为一个 `NpcAiIntent` 并删除 `Revision`。12 月 2 日删除 `SlimeAiRules`，由绑定的行为直接输出 |
| 11 | `SingletonComponent<T>` 新增 `Ensure(world, factory)` 与 `TryFind`；两个事实队列入口改为委托 |

验证：13 个验证项目逐一 `dotnet build` 后 `dotnet run`，全部 0 警告 0 错误、退出码 0；
实际产物位于 `Build/bin/<项目名>/Debug/net10.0/<项目名>.dll`。

## 每组如何验证与回退

第 2、3、11 组用 `Terraria.Server.IngressReplay` 对照冻结计划和混合图处理同一串地块输入的结果。第 1、4 组的包 5 和物品包验收由 `Terraria.Server.IngressApply` 驱动，现有重放脚本的协作路由只登记了包 17。收尾时运行 `Terraria.Server.NetworkMixed`，确认生产注册各绑定一次、网络节点位置和结构屏障符合原计划。[重放路由](../../Test/NSSLC.Server/Terraria.Server.IngressReplay/Program.cs#L132) · [注册与屏障验证](../../Test/NSSLC.Server/Terraria.Server.NetworkMixed/Program.cs#L159)

从仓库根目录 `D:\TRbackup\NLTX` 使用 `global.json` 选定的 SDK。对每组点名的验证项目先构建再运行，缺少还原资产时先对同一项目执行 `dotnet restore`。以下命令运行第 1 组的入站验例，其余项目替换项目路径。[构建约束](../../Context/项目约束/构建与验证约束.md) · [验证项目目录](../../Test/README.md)

```powershell
$cleanupProject = 'Test/NSSLC.Server/Terraria.Server.IngressApply/Terraria.Server.IngressApply.csproj'
dotnet build $cleanupProject --no-restore --nologo --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw '验证项目构建失败' }
dotnet run --project $cleanupProject --no-build --no-restore
if ($LASTEXITCODE -ne 0) { throw '验证项目运行失败' }
```

标记一组完成前，按目标类型、成员及其注册名复查 `src/`、`Test/` 中的引用，核对现行配置、反射名称与项目项。带同名字段的其他模型按类型区分，尤其是操作回执的 `DropItemType` 和物理事实的 `Revision`。记录该组命令、退出码、警告与错误数及实际 DLL 路径 `Build/bin/<项目名>/Debug/net10.0/<项目名>.dll`。公开类型、构造器和接口的签名变更一并列入该组交付记录。仓外调用方未在本次审计范围内，已知使用旧签名的调用方随对应组迁移。

出现回归时回退该组的实现和调用迁移，保留复现用例，重新构建受影响项目。第 2、3 组若都已落地且都需撤回，先退第 3 组再退第 2 组。回退只取本组改动，保护同文件内已有的网关和投射物工作。已发送的包和已提交的掉落都有外部效果，复验时在新建的隔离世界重放同一输入。

## 留给审核的决定

原审计的 12 项继续由维护者裁决。直接影响本计划的边界如下。[待审核清单](../reviews/audits/2026-12-01-nsslc-coordination-gateway-cleanup.md#L31)

- 第 1、4 组沿用当前拾取结算和逐条回执。部分拾取能否改为一次原子交接、World/Item 回执由谁消费以及保留多久，归审核 1、2。
- 第 2、3 组沿用当前掉落派发的受众与预留策略，以及旧宿主的实体交互槽、ReadTile 和后置提交节点。零玩家时何时生成、多人时预留给谁、整套旧槽能否退出，归审核 3、5。
- 第 4、11 组沿用玩家位置事实和成功改槽事实的现有字段与消费时点。玩家队列容量及玩家回执拆分归审核 4。
- 第 6、9、10 组均按现有调度键执行。Combat 回执排空节点、移动顺序节点、AI 准入组件与示例 API 归审核 6、7、8、12。第 8 组沿用包 82 的现有编解码，协议职责是否迁出共享域归审核 11。
