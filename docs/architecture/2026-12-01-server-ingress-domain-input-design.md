# 服务器入站网关与领域输入提交设计

2026-12-01 · B1–B6 已实施。遗留：B5 的出站阶段闸门，以及需要真实客户端的 R5 取证。本文规定服务器怎样接收已解码的玩家消息，以及玩家、世界和物品系统在哪个 tick 使它生效。实施批次与验收用例见[执行文档](../plans/2026-12-01-server-ingress-domain-input-execution-plan.md)。

本文里"拟议 / 拟增"的措辞保留给尚未实施的批次；已实施的类型与节点使用现在时，并在 §7 给出代码落点与实测证据。

## 1. 谁取包，谁修改世界

**DAG 执行器调用节点的 `Update(in EcsServerTickContext context)`。节点自行读取它负责的队列。** `Receive` 是通信侧的接收职责，首版由 `CommunicationSessionTick` 承担逐包处理。`Accept(input)` 是服务器协作 API 的一次方法调用，参数是一条已放行的消息。**`WorldInputApply` 是 World 域新增的 ECS 调度节点**（`ComponentSystemType.WorldInputApply`），与 `PlayerInputApply` 同级，它的运行入口是 `WorldInputApplySystem.Update`。每个包都是计划中的数据，同一份图可以处理零条、一条或多条。[双 DAG 段图设计](2026-12-01-two-dag-segment-compilation-design.md) · [执行器调用节点的位置](../../src/NSSLC.Infrastructure/Scheduling/Dag/SegmentGraphExecutor.cs)

以已进入游戏的玩家发送包 17 放置地块为例。

1. 通信准备节点从网络入站队列取出本轮可处理的事件，形成有序候选。会话节点取出一条候选消息，读取当前会话阶段并调用网关 `Evaluate`。
2. 网关放行后，会话节点立即调用 `Accept(input)`。`ServerCoordinationIngress` 从该会话的绑定解析可信玩家，把放置请求写进 **`WorldInputRequestQueueComponent`**。到这里地块仍是旧值。
3. DAG 调用绑定到 `WorldInputApply` 的 ECS 系统的 `Update` 方法。该系统从 World 队列取出请求，校验玩家能力、坐标和当前地块，成功时由 World 提交新值并记录结果。
4. 本 tick 的碰撞系统读取已提交的地块。屏障后的世界投影使用权威变更生成出站对象。若第 1 步被网关丢弃，第 2 步的调用数、World 请求增量及对应出站增量均为零。

## 2. 消息、请求与队列所有权

| 数据 | 谁写入 | 谁读取及何时读取 |
| --- | --- | --- |
| 入站事件与有序候选 | 网络适配器入队，`CommunicationIngressPreparation` 准备候选 | `CommunicationSessionTick` 按来源顺序逐条接收 |
| 玩家请求 · 包 13、5 | `ServerCoordinationIngress.Accept` 写入 `PlayerInputRequestQueueComponent` | `PlayerInputApply`（`PlayerInputRequestSystem.Update`），并写出提交事实 |
| 玩家提交事实 | `PlayerInputApply` 每次应用写一条 | `PlayerInputProjection` 在屏障后读取，生成权威回显 |
| 地块请求 · 包 17 | `ServerCoordinationIngress.Accept` 写入 `WorldInputRequestQueueComponent` | `WorldInputApply`（`WorldInputApplySystem`），在依赖地块的模拟之前消费 |
| 世界物品请求 · 包 21、39、151 | `ServerCoordinationIngress.Accept` 写入 `ItemInputRequestQueueComponent` | `ItemInputApply`（`ItemInputApplySystem`），在 `ItemTick` 取快照之前消费 |
| 模拟或投影产生的既有请求 | 各自的内部生产者 | `WorldInteractionCommit`、`ItemRequestCommit` 在原提交点处理各自的输入 |

各领域队列由当前 ECS World 的组件承载，在世界初始化时就绪。请求按来源有界入队，目标域是其队列的唯一消费者。通信层将解码对象转换成目标域认可的请求，领域层只依赖来源标识、玩家句柄与领域参数。`SessionEpoch` 已在领域程序集内，网络层的 `PacketSequence` 可在交接处取其数值。领域修订也在投影时才转换为网络的 `CommitVersion`。[ECS 系统输入边界](../../Context/项目约束/ECS系统输入边界约束.md) · [现有玩家队列](../../src/NSSLC/Player/Command/PlayerInputRequestQueue.cs) · [会话标识](../../src/NSSLC/World/ComponentSystem/Session/SessionEpoch.cs)

## 3. 审核 API 与交接结果

以下签名是已实现的通信侧 API，落在 `src/NSSLC.Network/Communication/Gateway/` 与 `Communication/Coordination/`。帧由网络宿主入队，准备节点冻结本轮候选，会话节点逐条 `Evaluate → Accept`。路由目录由协议准入状态机 `TerrariaProtocolAdmissionHandler.DescribeEnabledInboundRoutes()` 导出并封存，未登记路由默认丢弃当前包；命中显式关闭规则（会话处于 `Closing`/`Closed`）才关闭来源。帧截断等解码故障仍由协议层处理。[现有网络入口](../../src/NSSLC.Network/CommunicationHostRuntime.cs) · [既有入站网关三契约](../../src/NSSLC.Infrastructure/Network/Design/2026-11-29-nltx-communication-ingress-gateway-contracts.md)

```csharp
public interface ICommunicationIngressGateway
{
  GatewayFilterResult Evaluate(GatewayFilterInput input);
}

public sealed record IngressTickAssignment(long IngressTick, long TargetTick, int DeferralCount);
public sealed record ServerCoordinationInput(GatewayAcceptedMessage Accepted, IngressTickAssignment Timing);

public interface IServerCoordinationIngress
{
  ServerCoordinationResult Accept(ServerCoordinationInput input);
}
```

`GatewayFilterInput` 包含不可变解码对象、路由键、来源序号、当前会话阶段及绑定快照、该路由的配额状态和单调时钟值。放行结果携带原对象、来源和命中规则修订。丢弃收据携带来源序号、规则或路由、内部原因码及规则集修订，认证内容与原始载荷不进入收据。

| 返回位置 | 结果 | 调用方的下一步 |
| --- | --- | --- |
| `Evaluate` | `Allowed` | 写回本次配额状态，随即把这条消息交给 `Accept` |
| `Evaluate` | `Dropped` / `Closed` | 消费序号并记录规则、原因和来源。Dropped 继续取下一条，Closed 进入本 epoch 的关闭流程 |
| `Accept` | `Accepted` | 目标队列接管请求。领域节点随后发布提交或拒绝收据 |
| `Accept` | `Deferred` | 所有子请求均未交出。入口保留已放行消息，下次复验来源、绑定与阶段后续办 |
| `Accept` | `Rejected` / `OutcomeUnknown` | 记录确定拒绝或结果未知。只有明确尚未交出的延期消息允许重新交接 |

所有过滤分支均写回相应的下一配额状态。规则丢弃可以增加诊断和配额计数。入口每条消息至多评估一次，按序号消费一次。包 13 若映射为位置和选槽两条请求，`Accept` 须一次取得两条的容量与处理预算，再一起交出。业务上逐项产生的提交结果可用固定子序号关联。确定性拒绝使用带定位字段的内部原因码，逐条收据与领域修订独立于线路协议。

请求全程保留 `SessionEpoch`、会话内 `PacketSequence`、全局 `IngressSequence`、首次进入候选范围的 `IngressTick` 及本次执行的 `TargetTick`。来源身份取自会话绑定的玩家句柄与代次。Open、Packet、Close 按同一全局序列进入本轮候选。按序生效的 Close 使该 epoch 尚未提交的请求失效。已提交结果保留，结果未知的操作不自动重放。

## 4. 调度边与可见性

以下是同一 tick 内的先后要求。图中每条箭头都可在生产者或消费者处验证。

```text
CommunicationIngressPreparation → CommunicationSessionTick
CommunicationSessionTick → PlayerInputApply → PhysicsContactCapture / PlayerItemUse / NpcAiIntent / SpatialSimulation
CommunicationSessionTick → WorldInputApply  → PhysicsContactCapture / WorldTick / ItemTick / SpatialSimulation
CommunicationSessionTick → ItemInputApply   → ItemTick
PlayerInputApply → ItemInputApply            （物品交互使用已提交的玩家位置）
```

当前服务器默认使用冻结段表。现有 `DataFlow` 把玩家输入队列写在 Preparation 名下，实际写入发生在会话节点调用玩法 handler 时。接入时要把有序候选、各域请求和首个消费者的真实依赖写进生产声明。对于通过领域端口观察的新地块修订，以实际生产者到消费者的直接逻辑边表达。接触捕获读取上次空间求解后的状态叠加本轮玩家输入，加入 `PlayerInputApply → PhysicsContactCapture` 即可保留这层含义。[生产注册顺序与读写表](../../src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs) · [当前会话处理循环](../../src/NSSLC.Network/Communication/Session/CommunicationSessionTickSystem.cs) · [空间步](../../src/NSSLC/Share/Physics/SpatialSimulation/SpatialSimulationCoordinatorSystem.cs)

冻结段表先在 Preparation 开始时取得本轮入站上界。混合图里这份声明已落地为 `IngressNetworkNodes`：`IngressCutoff` 与 `Receive` 都在 `BeforeLogicalStart`（边 `IngressCutoff → Receive`），`Forward` 与 `Send` 都在 `AfterLogicalEnd`（边 `Forward → Send`）。`Evaluate → Accept` 继续留在同一个会话节点内，同批的后续消息才会读到前一条握手刚推进的阶段。NPC 和世界投影首版沿用现有逻辑节点。迁出的实现及其新实体读取角色一起迁移，每个节点只绑定一次：逻辑节点按 `ComponentSystemType`，网络节点按 `SegmentNodeRef.Network` 身份，后者不进入只跑逻辑键的段计划。[生产桥接](../../src/NSSLC.Server/Registration/SegmentGraphScheduling.cs)

已发布会话、预算充足且消息落入本轮截止范围时，目标为 T 内提交并供 T 的首个依赖者读取。截止后到达的消息最早进入下一轮。预算耗尽时保留全局有序前缀之后的尾部，后来的冲突请求排在其后。新会话实体须经过唯一结构屏障才能被查询，首包可能延至 T+1。`OwnerApplyTick` 由权威提交点实记，`FirstConsumerTick` 由真正读到结果的消费者实记。拒绝、延期或尚未观察到的值留空。延期的包 17 在实际交接时用新的 `TargetTick` 构造请求，满足 World 对 `request.Tick == context.Tick` 的检查。[会话准备与发布](../../src/NSSLC.Network/Communication/Ingress/CommunicationIngressPreparationSystem.cs) · [World 请求检查](../../src/NSSLC/World/WorldInteractionSystem.cs)

## 5. 三个领域的提交行为

### 玩家沿用 PlayerInputApply

包 13 的位置、移动和选槽继续由现有玩家路径处理，包 5 继续经该节点提交库存槽变更。改造前适配器在入队后立即用客户端 payload 回显、修订恒为 `Initial`：被库存规则拒绝的写入也会得到一份"成功"回显。现在该节点对每次请求写一条 **`PlayerInputCommitFact`**（操作种类、玩家、来源入站序号、提交 tick、成功与否、失败原因、提交后的槽值与位置），`PlayerInputProjection` 在屏障后只读事实：成功的 `SetInventorySlot` 才生成回显，载荷取事实里的权威槽值，修订取来源入站序号；拒绝零回显。适配器的立即回显路径已删除。包 13 触发的移动补区段同样读取已提交位置。[玩法适配器](../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs) · [玩家输入提交](../../src/NSSLC/Player/PlayerInputRequestSystem.cs) · [协议与区段处理](../../src/NSSLC.Network/Communication/Protocol/TerrariaProtocolAdmissionHandler.cs)

### 世界新增 WorldInputApply

改造前，包 17 连续两次写入同一玩家的 `WorldInteractionRequestComponent` 会覆盖前一条，而 `WorldInteractionCommit` 又晚于本轮碰撞。现在 `ServerCoordinationIngress` 把每条包 17 写成一条 `WorldInputRequest`（玩家、操作、坐标、目标 tick、来源序号、epoch），`WorldInputApplySystem` 在 `PlayerInputApply` 之后、任何依赖地块的模拟之前逐条消费，复用 `WorldInteractionSystem` 的权限校验与拆放实现。同格两条命令各自得到 `WorldInputResult`，第二条以第一条成功后的地块为输入。不同会话争用同格按 `IngressSequence` 裁决——已用两个会话各发一条放块请求验证：先到者成功、后到者被拒，反转到达顺序后赢家随之改变。请求的 `Tick` 不等执行 tick 时直接拒绝，延期后的重交必须用新 tick 构造请求。

队列有界并整批入队：`WorldInputRequestQueueComponent.TryEnqueueAll` 要么全部收下、要么一条不收，容量不足时协作层返回 `Deferred`，消息留在候选序里的原位置。

地块快照按坐标合并，操作收据与掉落逐条保留。待投影变更在地块恢复原值时会抵消，因此**掉落不再从合并结果推导**：`WorldInteractionResult` 随成功操作返回 `DropItemType`/`DropStack`，两个提交点（`WorldInputApply` 与 `WorldInteractionCommit`）都写 `WorldDropFactQueueComponent`，世界投影每 tick 消费一次并各派发一次，仍走原有的后置 Item 提交路径，维持最早 T+1 的消费时机。同格"拆后放"恢复原值时合并表会抵消那次变更，但掉落只由操作产生，因此既不丢也不重。[地块变更合并规则](../../src/NSSLC/World/System/WorldMutationRules.cs) · [现有世界投影](../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs)

### 世界物品新增 ItemInputApply

改造前 `ItemTick` 先取物品快照，包 21、39、151 的世界槽请求在之后的 `ItemRequestCommit` 执行，模拟因此晚一轮看到结果。现在 `ItemInputApply` 是 Item 域的前置调度节点，绑定 `ItemSystem.ApplyExternal`——与 `ItemRequestCommit` 共用同一个 `ItemSystem` 实例与同一份 `ItemStore`，两处各写一份就变成两个写者，所以只构造一次。它只消费 `ItemInputRequestQueueComponent`；`ItemRequestCommit` 继续消费原内部队列，模拟自身产生的请求仍在原提交点执行。

每条外部请求带可信玩家句柄与来源入站序号。**距离一律按"截至该序号时玩家提交的位置"判定**：本批里更晚的位置提交不能反向让一条先到的请求变得合法，否则到达顺序会悄悄改写结果。若本批所有位置提交都晚于该请求，取最早那条的提交前坐标作为本批开始值。创建与更新比请求自带的位置，释放/移除/消费比槽位当前记录的位置。逐条结果写入 `ItemInputResult`，含拒绝原因。[Item 请求提交](../../src/NSSLC/Share/Item/ItemSystem.cs) · [Item 模拟取快照](../../src/NSSLC/Share/Item/ItemTickSystem.cs)

**约束变更已按建议落地**：INV-3 原文是"只有 `ItemSystem` 在 Commit 阶段写 `ItemStore`"。本轮把外部世界物品请求的提交点扩展到 `ItemTick` 之前，**仍是同一个 `ItemSystem`**，因此"单一写者"这一条不变量没有被削弱——扩展的是这个唯一写者的调用时机，不是写者的数量。物品快照仍按 `mutation.Item.Revision` 区分同一世界修订内的不同物品变更。[物品载荷与单一物品系统设计约束](物品载荷与单一物品系统设计约束.md)

玩家与物品之间的包序依赖已实现：`PlayerInputApply` 为每次位置提交写一条事实（提交后的坐标、提交前坐标、来源入站序号），`ItemInputApply` 读这份只读快照。因此"先移动再操作"和"先操作再移动"得到不同的合法结果，且两者都可复现。

## 6. 兼容范围与验收依据

包 82 文本继续经过 Chat 提交和受众投影。包 28 的生产组合目前缺少 NPC 槽位与攻击定义解析器，首版上行名录保持关闭，包 27、29 上行也默认拒绝。握手与初始区段保留原阶段顺序，同一会话的 129 及所需同步数据完成写出后才放行依赖 Active 的实时包 23。服务器本地写出与客户端应用分别取证。[服务器组合入口](../../src/NSSLC.Server/Program.cs) · [网络注册](../../src/NSSLC.Server/Registration/CommunicationSystemRegistration.cs) · [玩法解析选项](../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationOptions.cs)

参考客户端本地快照位于 `D:\TRbackup\最新的客户端`。其中 `Terraria/Main.cs` 第 17092 行先调用 `Netplay.UpdateInMainThread()`，`Terraria/Netplay.cs` 第 100 行对连接调用 `CheckBytes`，`Terraria/MessageBuffer.cs` 第 1124 行处理包 17。NLTX 的验收观察点选在本 tick 首个读取新状态的模拟系统。具体输入、期望值与运行入口见[执行文档的验收场景](../plans/2026-12-01-server-ingress-domain-input-execution-plan.md#验收场景)。
## 7. 已落地代码与实测证据

| 事实 | 落点 |
| --- | --- |
| 网关输入、结果、原因码 | `src/NSSLC.Network/Communication/Gateway/GatewayFilterInput.cs`、`GatewayFilterResult.cs`、`GatewayRejectionReason.cs` |
| 封存路由目录与网关实现 | `Communication/Gateway/CommunicationIngressRouteCatalog.cs`、`GatewayRoute.cs`、`CommunicationIngressGateway.cs` |
| 路由清单由准入状态机导出 | `TerrariaProtocolAdmissionHandler.DescribeEnabledInboundRoutes()` |
| 有序候选与截止上界 | `Communication/Ingress/CommunicationIngressCandidate.cs`、`CommunicationIngressCandidateBufferComponent.cs`，上界取自 `CommunicationSessionIngress.CutoffIngressSequence()` |
| `Evaluate → Accept` 驱动点 | `Communication/Session/CommunicationSessionTickSystem.cs` |
| 协作层与包 17 解码 | `Communication/Coordination/ServerCoordinationIngress.cs`、`ServerCoordinationInput.cs`、`TileManipulationMessage.cs` |
| World 外部队列与提交节点 | `src/NSSLC/World/Component/WorldInputRequestQueueComponent.cs`、`Command/WorldInputRequest.cs`、`Command/WorldInputResult.cs`、`WorldInputApplySystem.cs` |
| 玩家提交事实与权威回显 | `src/NSSLC/Player/System/PlayerInputCommitFact.cs`、`Component/PlayerInputCommitFactQueueComponent.cs`、`src/NSSLC.Network/PlayerInputNetworkProjectionSystem.cs` |
| 包 13 / 5 / 21 / 39 / 151 的 wire 解码 | `Communication/Coordination/PlayerControlsMessage.cs`、`InventorySlotMessage.cs`、`WorldItemMessage.cs`、`WorldItemReleaseMessage.cs`、`WorldItemRetirementMessage.cs` |
| 物品外部队列与提交节点 | `src/NSSLC/Share/Item/Command/ItemInputRequest.cs`、`Command/ItemInputRequestQueue.cs`、`Component/ItemInputRequestQueueComponent.cs`、`System/ItemInputResult.cs`、`ItemInputApplySystem.cs` |
| 调度声明 | `WorldInputApply = 53`、`PlayerInputProjection = 54`、`ItemInputApply = 55`；`EcsServerRegistrationOrder` 50 键、`DataFlow` 里 `Preparation`/`SessionTick`/`PlayerInputApply`/`WorldInputApply`/`ItemInputApply`/`PlayerInputProjection` 六条成对声明 |
| 网络节点与锚点 | `src/NSSLC.Server/Registration/IngressNetworkNodes.cs`；`SegmentPlanProjection` 的显式筛选重载让网络节点不进入只跑逻辑键的段计划 |
| 掉落事实 | `src/NSSLC/World/Command/WorldDropFact.cs`、`Component/WorldDropFactQueueComponent.cs`、`Command/WorldDropFactQueue.cs`；`WorldInteractionResult` 携带 `DropItemType`/`DropStack` |
| 隔离重放 | `Test/NSSLC.Server/Terraria.Server.IngressReplay/`：两套世界、同一脚本、17 条观测逐项比对 |

实测（`Test/NSSLC.Server/Terraria.Server.IngressApply/`，21 项断言全通过；`Terraria.Server.NetworkMixed` 8 项含生产桥接）：包 17 经真实入站队列 → 准备 → 会话 → 网关 → 协作层写入 World 队列；同一 tick 的消费者读到已提交地块；未登记路由与阶段不符的包在网关处结束（零交接、零域请求）；同格"拆后再放"产生两条独立成功结果；队列满时整批延期、恢复后只交接一次；跨 tick 请求被拒绝。

包 13、5、17、21、39、151 已由协作层接管。包 28（NPC 伤害）与 82（聊天）仍由原包处理器处理：网关路由表登记了它们，但协作层路由目录没有，于是走 `ICommunicationPacketHandler` 回退，行为与改造前一致。

隔离重放（`Terraria.Server.IngressReplay`）已证明：同一输入脚本在冻结段表与段图计划下产生逐项相同的领域提交、首读者读值、掉落与出站序列。**仍未做**：出站阶段闸门（普通队列受压时实时包 23 仍让区段与 129 先完成本地写出）与 R4/R5 取证——后者需要真实客户端，仓库内没有客户端项目。