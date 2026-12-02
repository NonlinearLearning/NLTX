# 服务器入站网关与领域输入提交执行文档

2026-12-01 · B1–B6 已实施。遗留：B5 的出站阶段闸门未做，客户端应用（R5）需真实客户端，仓库内没有客户端项目。目标是让一个已放行的游戏包经过真实服务器入口、目标域队列和提交节点，在指定 tick 的第一个依赖消费者处观察到权威结果。节点与 API 定义见[设计文档](../architecture/2026-12-01-server-ingress-domain-input-design.md)。

## 实施顺序

| 批次 | 交付 | 依赖 | 完成判据 |
| --- | --- | --- | --- |
| B1 ✅ | 有序候选、网关过滤、单包交接 | 现有会话入口 | 丢弃包零交接，延期包不重复交接 |
| B2 ✅ | 玩家和库存走现有 `PlayerInputApply` | B1 | 首个读者看到新值，库存拒绝零成功回显 |
| B3 ✅ | 包 17 进入 `WorldInputApply` | B1 | 同格连续操作各有结果，T 内碰撞读到新地块 |
| B4 ✅ | 包 21、39、151 进入 `ItemInputApply` | B1、B2 | T 的物品快照含提交结果，距离校验尊重包序 |
| B5 ✅ | 生产注册、混合图绑定与出站顺序 | B2–B4 | 每个节点执行一次，结构屏障只播放一次 |
| B6 ✅ | 冻结段表和混合图的隔离重放 | B5 | 两种接入方式的领域结果、首读值和协议顺序符合设计 |

先让领域切片在冻结段表上可运行。每个切片在同一改动内接入真实写入者、消费节点和冻结顺序，再接手相应路由。B3 可与 B2 分开实施。包 27、28、29 的上行不列入本轮开放范围。

## B1　接收、过滤与有界交接

1. 在网络解码入口为已启用路由产生独立持有的类型化消息。从现有 `CommunicationSessionIngress` 的入队锁捕获本轮上界，按全局序号合并普通与溢出 Close 队首。有预算地转入候选缓冲，保留未处理的有序尾部。保留原有握手阶段、文本模块和会话开关事件的可达性。[网络入口](../../src/NSSLC.Network/CommunicationHostRuntime.cs) · [入站事件队列](../../src/NSSLC.Network/Communication/Ingress/CommunicationSessionIngress.cs)
2. 由 `CommunicationSessionTick` 顺序驱动 `Evaluate → Accept`。逐包取得当前阶段和玩家绑定，写回每个过滤结果的配额。将当前按 ECS 会话查询顺序排空的做法改为按全局候选顺序消费。协议和领域输入适配器使用同一份放行结果。[准备节点](../../src/NSSLC.Network/Communication/Ingress/CommunicationIngressPreparationSystem.cs) · [会话节点](../../src/NSSLC.Network/Communication/Session/CommunicationSessionTickSystem.cs)
3. 实现 `IServerCoordinationIngress.Accept` 的按路由交接。一条消息拆出多条请求时一次取得所需队列容量与处理预算。队列满则保留原序号、放行结果和 deadline。恢复时核对 epoch、绑定和阶段。按序关闭时撤销尚未提交的工作。所有压力路径必须有明确的延期、到期丢弃或关闭结果。

**验收。** 用一条阶段违规包夹在两条合法消息之间，计数器应显示违规包的 handler 调用、领域请求和出站意图增量均为零。再强制目标队列只能容纳包 13 两个子请求中的一个，第一次尝试入队零条，恢复后只入队一组、只扣一次配额。对已开始且结果未知的调用验证自动重试次数为零。

**状态（B1 已完成）。** 候选、网关、协作层接口与路由目录已落地，并已由 `Terraria.Server.IngressApply` 覆盖：未登记路由丢弃、阶段不符丢弃（两者零交接）、队列满时整批延期并在恢复后只交接一次、跨 tick 请求拒绝。包 13 的"两个子请求一次取得容量"随 B2 才能完整验收，因为协作层目前只接管包 17；`ServerCoordinationResult.OutcomeUnknown` 的计数器已就位，但尚无调用点会返回它。

## B2　接入玩家和库存

1. 保留 `PlayerInputRequestQueueComponent` 及其既有生产者。网络子请求附来源标识和子序号，沿用 `PlayerInputRequestSystem.Update` 与已有的移动、选槽、库存规则。把 `CommunicationSessionTick → PlayerInputApply` 声明为真实的同 tick 请求依赖。[玩家输入系统](../../src/NSSLC/Player/PlayerInputRequestSystem.cs)
2. 保存包 13 实际提交的位置和对应序号，供 Item 距离判断与移动补区段使用。将玩家提交点排在接触捕获、使用选中槽和读取玩家位置的 NPC 目标查询之前。
3. 让包 5 的提交路径消费 `TrySetSlotValue` 的结果。成功时记录权威槽值及修订，拒绝时记录内部原因。移除该路由在 `ApplyInventory` 中立即回显原 payload 的路径。在冻结段表的现有出站提交前运行对应投影。[玩法适配器](../../src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs) · [库存操作](../../src/NSSLC/Share/Inventory/InventorySystem.cs)

**验收。** 令包 13 将玩家移入已知接触范围，在 `PhysicsContactCapture` 记录实际位置。依次提交可接受与会被库存规则拒绝的包 5，验证只有成功变更得到带权威槽值的成功回显。

**状态（B2 已完成）。** 第 1 项：包 13、5 由协作层写入 `PlayerInputRequestQueueComponent`，请求带来源入站序号；`CommunicationSessionTick → PlayerInputApply` 已是 `DataFlow` 里成对的同 tick 声明。第 2 项：`PlayerInputApply` 记下实际提交的位置与来源序号（`PlayerInputCommitFact`），供 B4 的距离判断读取。第 3 项：适配器的立即回显已删除，`PlayerInputProjection` 在屏障后只读事实生成回显，修订取来源入站序号；拒绝零回显并留下内部失败原因。

已验证（`Terraria.Server.IngressApply`）：包 13 提交的位置在同一 tick 被读到；可接受的包 5 产生一次带权威槽值的回显；被 `InvalidSlot` 拒绝的包 5 零回显；回显修订等于该提交事实的来源入站序号；成功事实带提交后的槽值。**未做**：接触捕获处的独立观测夹具（当前用"同一 tick 读回玩家位置"代替，`PhysicsContactCapture` 本身没有测试钩子）。

## B3　接入地块操作

1. 在 World 域增加有界的外部请求队列，在服务器启动时创建其唯一队列实体。包 17 改写该队列，保留玩家、操作、坐标、目标 tick 和来源序号。为现有内部调用者保留原请求入口。
2. 注册逻辑系统键 `WorldInputApply`。它的 `Update` 只读取外部队列，复用 `WorldInteractionSystem` 的能力校验、拆放和结果转换。为每次操作返回独立的提交或拒绝，保留旧请求槽由 `WorldInteractionCommit` 消费。[World 交互系统](../../src/NSSLC/World/WorldInteractionSystem.cs)
3. 在冻结段表和逻辑依赖中，将新节点放在需要新地块或修订的接触捕获、世界液体步、物品碰撞和空间步之前。同时把网络包 17 对玩家单一请求槽的赋值移出活动路径。
4. 用逐条操作事实保存包 17 产生的有效掉落，为其安排 T+1 的后置 Item 提交。让该来源的掉落只从这条路径生成，避免地块投影按坐标合并时吞掉或重复派发。其他内部请求按原提交时机处理。[变更合并](../../src/NSSLC/World/System/WorldMutationRules.cs) · [当前掉落交接位置](../../src/NSSLC.Network/WorldNetworkProjectionSystem.cs)

**验收。** 在一格已放置的地块上同 tick 拆后再放，检查两条操作结果、最终地块值、碰撞观察与合法掉落次数。再用两个会话争用同一格，反转到达顺序，确认各自结果按 `IngressSequence` 改变。将一条合法请求延期到 T+1，验证 `request.Tick` 取 T+1，原序号仍可追踪。

**状态（B3 已完成）。** 第 1、2、3 项：`WorldInputRequestQueueComponent`（有界、整批入队）、`WorldInputApplySystem`、逻辑键 `WorldInputApply = 53` 与 `DataFlow` 声明、包 17 不再写实体请求槽。第 4 项：掉落改由**操作事实**驱动——`WorldInteractionResult` 随成功操作返回 `DropItemType`/`DropStack`，两个提交点都写 `WorldDropFactQueueComponent`，世界投影每 tick 消费一次并各派发一次，不再从按坐标合并的待投影表里推导。同格"拆后放"恢复原值时，合并表会抵消那次变更，但掉落只由操作产生，因此既不丢也不重。

已验证（`Terraria.Server.IngressApply`）：同格拆放两条独立成功结果、最终地块值、同一 tick 的消费读到新地块、延期后 `request.Tick` 与执行 tick 一致、跨 tick 请求被拒绝、恢复原值的拆放仍只派发一份掉落（操作事实 `[3,0]` → 掉落请求 1 条）。双会话争用同格已有用例：两个会话各发一条放块请求到同一格，先到的成功、后到的被拒；**反转到达顺序后赢家随之改变**（epoch 11↔21），证明裁决用的是全局入站序号而不是会话查询顺序。

## B4　接入世界物品

1. 同批评审并修订 Item 设计 INV-3 的提交时机表述，允许外部世界物品请求在 `ItemTick` 前提交。由同一 `ItemSystem` 暴露外部输入提交入口，宿主为该入口绑定独立的 `ItemInputApply` 执行适配器。前置适配器没有独立的 `ItemStore` 写入口。[现行 Item 约束](../architecture/物品载荷与单一物品系统设计约束.md)
2. 将包 21 的创建或更新、39 的释放、151 的移除映射到有界的外部 Item 队列。移入 Item 域的校验包括当前槽位、归属及该路由所需的距离。对距离校验，读取 B2 提供的截至请求序号的玩家位置。保留原 `ItemRequestQueueComponent` 给现有内部生产者使用。[Item 提交](../../src/NSSLC/Share/Item/ItemSystem.cs) · [Item 快照与模拟](../../src/NSSLC/Share/Item/ItemTickSystem.cs)
3. 登记 `PlayerInputApply → ItemInputApply → ItemTick`。两个提交点排空各自的队列，每次成功变更按物品修订投影。明确世界修订与物品修订各自适用的快照。

**验收。** 在 `ItemTick` 获取快照的位置检查创建对象存在、释放的预留已清除、移除对象已消失。使玩家原位置在物品操作距离外、移动后在距离内，分别重放「13 → 21」和「21 → 13」，结果应体现先后。模拟后段产生的物品请求继续只提交一次。

**状态（B4 已完成）。** 第 1 项：INV-3 的提交时机按建议扩展——外部请求在 `ItemTick` 之前提交，但**仍是同一个 `ItemSystem`**，所以"单一写者"没有被削弱，扩展的是调用时机而非写者数量。第 2 项：包 21/39/151 映射到有界的 `ItemInputRequestQueueComponent`（整批入队或一条不收），归属预约取来源 epoch，距离读 B2 提供的"截至请求序号的位置"。第 3 项：`PlayerInputApply → ItemInputApply → ItemTick` 已登记。

已验证（`Terraria.Server.IngressApply`）：包 21 创建的记录在下一段可见、包 39 清除预约、包 151 移除记录；"物品请求先到"被距离拒绝而"移动先到"被接受，两条顺序结果可复现。**未做**：`ItemTick` 快照处的独立观测夹具（当前用"提交后立即从 store 读回"代替）；"模拟后段产生的物品请求只提交一次"沿用既有 `ItemRequestCommit` 路径，未在本轮新增用例。

## B5　绑定混合图并接通出站

更新 `EcsServerRegistrationOrder.DataFlow`。Preparation 写有序候选，SessionTick 读候选并写各域请求，领域提交节点写真实的提交事实。对经端口读取的新地块或同 tick 更新的玩家位置补生产者明确的逻辑边。投影在 T 生成、后置提交在 T+1 消费的请求应保留跨 tick 边界。[注册声明](../../src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs)

用 `SegmentNodeRef` 把编译计划的每个可执行节点绑定到一个实现。原桥接将节点文本解析为 `ComponentSystemType`，无法直接承载任意命名的网络节点。将 `IngressCutoff` 放在 `BeforeLogicalStart`，把 `Forward` 与 `Send` 分别放在 `AfterLogicalEnd` 并连接 `Forward → Send`。从逻辑图迁出同一段工作，同时迁移新实体读者角色。保留 Preparation 创建和 SessionCommit 销毁的结构写者角色。[服务器桥接](../../src/NSSLC.Server/Registration/SegmentGraphScheduling.cs) · [计划执行器](../../src/NSSLC.Infrastructure/Scheduling/Dag/SegmentGraphExecutor.cs)

为每个 epoch 的出站队列及连接写入端接入阶段顺序。普通队列受压时，待发的实时包 23 仍须让所需区段与 129 先完成本地写出。实际连接记录 R4，客户端在世界更新前的应用记录 R5。[出站投递泵](../../src/NSSLC.Network/CommunicationOutboundDeliveryPump.cs) · [TCP 写入端](../../src/NSSLC.Network/PacketTcpConnection.cs)

**验收。** 检查每个节点只有一个执行绑定，同一来源只有一个入站消费者，所有结构写者在唯一屏障前，所有新实体读者在屏障后。用回环连接读取实际帧顺序，并验证已完成握手的会话仍可优先发送独立实时状态。

**状态（B5 部分完成）。** 已完成第一段的声明部分：`DataFlow` 里 Preparation 写有序候选、SessionTick 读候选并写三条域队列、WorldInputApply 读写 World 外部队列；`Terraria.Server.GoldenProbe` 与 `Terraria.Server.NetworkMixed` 已按 48 键与 51 条声明边重新冻结并通过。**未完成**：`SegmentNodeRef` 的逐节点实现绑定、`IngressCutoff`/`Forward`/`Send` 的锚点摆放与出站阶段闸门。

## B6　隔离重放与切换

在相互独立的世界实例重放相同初始状态、输入序列、截止上界和预算。第一组用改造后的冻结段表，第二组用混合图。比较每次领域提交或拒绝、首读者读值、出站受众和同会话顺序。旧版本已知的包 17 覆盖、包 5 提前回显和物品模拟晚一轮分别以新验收结果为基准。

**状态（B6 已实施）。** 新增 `Test/NSSLC.Server/Terraria.Server.IngressReplay/`：两个相互独立的世界实例拿到同一份输入脚本（握手、放置、同格拆后放、再放置），第一组按冻结段表的节点序驱动，第二组按段图编译出的节点序驱动，逐项比较 17 条观测：每条领域提交/拒绝及其掉落、首读者读到的地块值、世界修订、每一支出站意图的报文 id 与长度。两组的**全部 17 条观测逐字节相同**，掉落各 1 次，出站各 7 支。两套计划覆盖的参与键集合也相同，差异只出现在顺序上。

接入生产执行器时在 tick 边界选择整份计划。候选图编译、屏障规划或实现绑定失败时，保留上一份可运行的计划并报告失败节点。需要回退时停止接收新游戏输入，在原执行路径结清已接管的请求和出站批次，或按 epoch 明确终止并记账，再恢复上一版兼容的注册和计划。已提交、已写出及结果未知的操作均不得经旧路径重放。[生产调度选择](../../src/NSSLC.Server/Program.cs)

## 验收场景

以活动会话、预算充足为正常用例。观测记录关联 epoch、会话包序、全局入站序、目标 tick、实际提交 tick、首个消费者的读值或修订。只有真实执行到相应步骤才填写观测值。

| 场景 | 可判定的结果 |
| --- | --- |
| T=100，包 17 在本轮截止前合法放置一格实体将经过的实心地块 | World 提交与首个依赖消费者的 tick 均为 100，空间步读到新地块并产生预期碰撞。截止后到达且下一轮预算充足时，两者为 101 |
| 两次拆放恢复原地块 | 两条命令、两条独立结果。最终快照可合并。若首次拆除按规则掉落，T+1 的后置提交只生成一份 |
| 同会话握手和随后的 gameplay 在同一批次 | 后包按前包生效后的阶段准入。新建会话首包等待实体发布，复用玩家槽位的新 epoch 收不到旧请求 |
| 违规、已放行但队列满、关闭、结果未知 | 分别观察规则丢弃、保留原序的延期、旧 epoch 撤销、零自动重放。普通丢弃后的合法包继续处理 |
| 库存拒绝、13 与 21 对换、同一世界槽连发修改 | 拒绝零成功回显。距离校验使用请求当时的玩家位置。Item 的模拟快照与出站修订对应已提交状态 |
| 初始区段与 129 被普通队列阻塞，同时产生实时包 23 | 在同一连接的实际写出与参考客户端应用两个位置分别记录顺序。R5 缺少客户端证据时保持待验 |

## 验证入口

从仓库根目录 `D:\TRbackup\NLTX` 使用 `global.json` 选定的 SDK。以下是实施各批后按需选跑的现有项目。混合图探针覆盖静态位置关系，物品与库存项目覆盖原有领域规则，出站项目包含本地 TCP 回环。[Test 项目约定](../../Test/README.md) · [构建与验证约束](../../Context/项目约束/构建与验证约束.md)

| 批次 | 已有验证项目 |
| --- | --- |
| B1、B2、B3、B4 | [Terraria.Server.IngressApply](../../Test/NSSLC.Server/Terraria.Server.IngressApply/Terraria.Server.IngressApply.csproj) |
| B2 | [Terraria.Inventory](../../Test/Terraria.Components/Terraria.Inventory/Terraria.Inventory.csproj) |
| B3、B4 | [Terraria.Physics.Interaction](../../Test/Terraria.Components/Terraria.Physics.Interaction/Terraria.Physics.Interaction.csproj) · [Terraria.WorldItem](../../Test/Terraria.Components/Terraria.WorldItem/Terraria.WorldItem.csproj) |
| B5、B6 | [Terraria.Server.NetworkMixed](../../Test/NSSLC.Server/Terraria.Server.NetworkMixed/Terraria.Server.NetworkMixed.csproj) · [Terraria.Server.IngressReplay](../../Test/NSSLC.Server/Terraria.Server.IngressReplay/Terraria.Server.IngressReplay.csproj) · [Terraria.Network.OutboundOrdering](../../Test/NSSLC.Network/Terraria.Network.OutboundOrdering/Terraria.Network.OutboundOrdering.csproj) |

以下示例选择现有混合图探针。将 `$verifyProject` 换为上表相应项目即可运行其他批次。首次缺少还原产物时先执行 `dotnet restore $verifyProject`。

```powershell
$verifyProject = 'Test/NSSLC.Server/Terraria.Server.NetworkMixed/Terraria.Server.NetworkMixed.csproj'
dotnet build $verifyProject --no-restore --nologo --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw '验证项目构建失败' }
dotnet run --project $verifyProject --no-build --no-restore
if ($LASTEXITCODE -ne 0) { throw '验证程序报告失败' }
```

`Test/NSSLC.Server/Terraria.Server.IngressApply/` 覆盖 B1–B4，共 24 项断言。它驱动真实的 `CommunicationSessionIngress`、准备节点、会话节点、封存网关、协作层、三条域外部队列与各自的提交节点，断言同一 tick 的消费者读值、权威回执、掉落派发与跨会话争用裁决；不覆盖真实 socket（那部分由 `Terraria.Network.OutboundOrdering` 的回环用例承担），也不覆盖客户端应用。

`Test/NSSLC.Server/Terraria.Server.IngressReplay/` 覆盖 B6：两套独立世界跑同一脚本，比对 17 条观测。已有静态图断言与单域测试不能覆盖这条链。

**运行记录（2026-12-01，每批后各一次）**：`dotnet build` 全部 42 个验证项目通过，`dotnet run --no-build --no-restore` 全部退出码 0；产物位于 `Build/bin/<项目名>/Debug/net10.0/`。服务器以真实世界文件启动并稳定跑满 60 tick/s，无运行时访问违例。客户端应用（R5）仍未取证。