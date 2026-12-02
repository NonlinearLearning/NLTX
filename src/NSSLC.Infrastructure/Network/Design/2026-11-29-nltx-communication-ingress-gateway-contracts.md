# NLTX 通信入站网关三契约设计

| 项 | 内容 |
|---|---|
| 日期 | 2026-11-29 |
| 状态 | 提案，待评审修正 |
| 适用范围 | NLTX 服务端的网络模块、独立入站网关 API、服务器协作输入和 tick 内处理预算 |
| 不包含 | 出站发送调度、多人状态整合、快照/增量选择、socket 写入确认 |
| 代码边界 | 网络模块和网关可以位于同一项目，但必须通过独立 API、命名空间、目录和依赖方向隔离 |
| 参考证据 | `D:\TRbackup\最新的客户端` 的协议处理；不作为 NLTX 目标模型 |

## 1. 设计立场

这份设计定义的是 **NLTX 的通信入站网关 API**。网关不接收 socket 字节，也不负责 wire 帧解码。网络模块先完成帧组装、协议解码和对象构造，再通过网关 API 提交已经拥有的、类型明确的网络消息对象。网关负责路由、通用准入、时间片、公平性和结果分类，然后把对象交给服务器协作系统；服务器协作系统定义对象如何转换为 ECS 请求，以及哪些权威状态如何更新。

参考客户端只用于确认协议事实和旧行为，例如长度前缀、packet 13/17/23/82 的字段布局、连接阶段和旧版拒绝条件。参考客户端中的 `NetMessage`、`MessageBuffer`、`RemoteServer`、`NetManager` 和 `NetModule` 不构成 NLTX 的系统边界，也不作为 NLTX 类型命名或所有权的来源。

NLTX 当前已有的网络入口是落位依据。网络模块与网关可以在同一个网络项目中，但它们的关系必须是 API 关系：

```text
CommunicationHostRuntime
  → PacketTcpConnection / PacketFrameAssembler       [Network module]
  → NetworkDecodedMessage                             [Network → Gateway API]
  → CommunicationIngressGateway                      [Gateway]
  → ServerCoordination input API                     [Gateway → Server coordination API]
  → Player / World / Chat / Combat / Inventory owners [ECS domain]
```

这里的 `ServerCoordination` 是服务器协作系统的概念边界；它可以由现有通信系统组合，也可以在后续形成独立的协调入口。本轮不决定它的具体类名、项目名或连接/会话同步实现。

网络模块和网关在同一项目时仍必须遵守以下依赖方向：

```text
Network module → Gateway input contract
Gateway → Server coordination input contract
Server coordination → ECS/domain owners

Gateway 不得 → socket / stream / codec internals
Gateway 不得 → 直接写 ECS
Network module 不得 → 直接调用 ECS owner
```

网关的中心性来自“所有已经解码的入站对象都必须经过同一个 API 和时间片边界”，来自它直接持有所有游戏状态。网关不能访问 socket、重新解码 wire、写 `LocationComponent`、`LifeComponent`、`WorldRuntime`、`ItemStore` 或其他领域权威状态。

## 2. 目标与非目标

本设计固定以下行为：

1. 网络模块只把完整、成功解码的对象提交给网关；半帧和 wire 解码失败不会进入网关 API。
2. 所有解码对象先经过封存的网关路由和通用准入，缺少明确路由的对象默认拒绝。
3. 网关不定义游戏状态更新；它把对象和准入上下文交给服务器协作系统。
4. 网关在 ECS tick 的准备窗口内使用有界预算处理对象，不建立独立模拟时钟。
5. 同一来源的有序对象保持输入序列顺序；不同来源之间只提供公平调度，不制造全局业务顺序。
6. 每个交给网关的对象必须得到 `Processed`、`Deferred`、`Dropped` 或 `Closed` 之一的明确结果。
7. 网络模块、网关和服务器协作系统的失败都使用可判别的稳定结果，不用自由文本或吞掉异常隐藏原因。

本设计不决定：

- 哪些组件合并成一个出站包；
- 哪个 tick 发送某类出站包；
- 出站队列、带宽配额、发送优先级和发送完成收据；
- 连接信息和会话信息如何同步到网关；
- 服务器协作系统具体如何更新 Player、World、Combat 或其他领域状态。

## 3. 领域模型与边界

### 3.1 核心术语

| 术语 | NLTX 定义 |
|---|---|
| 网络模块 | 处理传输、帧组装、wire codec 和对象构造的代码；通过网关 API 交付已拥有对象 |
| 网络解码对象 | 网络模块根据协议 profile 解码出的不可变对象；不等同于已获准执行的服务器命令 |
| 通信入站网关 | 接受解码对象，执行路由、通用准入、时间片、公平性和结果分类，再交给服务器协作 API |
| 网关 API | 网络模块与网关之间唯一需要稳定约定的关系；不规定连接/会话同步实现细节 |
| 服务器协作系统 | 接受网关交付对象，定义它如何映射为 ECS 请求、命令和权威状态更新 |
| 会话准入上下文 | 网关处理消息时使用的阶段、来源和权限上下文；本轮只规定接口位置，不规定同步方式 |
| 已交付入站对象 | 已通过网关通用准入并进入服务器协作 API 的不可变对象 |
| 权威提交 | 服务器协作系统把对象映射为目标领域输入后，由目标 owner 在自己的调度阶段接受状态变化 |
| 输入时间片 | 一个 `EcsServerTickContext.Tick` 内，网关可用于处理解码对象的有界窗口 |
| 延期 | 对象合法但本 tick 没有预算，带明确 deadline 和次数限制进入后续窗口 |
| 丢弃 | 对象已被网关消费且不再交给服务器协作系统，必须带稳定原因码 |
| 关闭 | 网络模块或网关认为来源不再可信时的连接/会话生命周期结果；具体同步方式另行设计 |

### 3.2 责任边界

```text
NetworkModule
  owns: socket adapter, frame assembler, wire codec, decoded object lifetime
  may: decode bytes and report transport/protocol result
  must not: query World, write ECS, define server state updates, bypass GatewayApi

GatewayApi / CommunicationIngressGateway
  owns: route catalog, generic admission, slice budget, source ordering and result ledger
  may: accept decoded objects, defer/drop/close, deliver to ServerCoordinationApi
  must not: know socket internals, decode wire bytes, write ECS, define gameplay updates

CommunicationIngressPreparationSystem
  owns: ECS-side timing boundary and controlled handoff for gateway results
  may: place gateway output into the server coordination input boundary
  must not: become a second decoder or silently drain an unbounded raw object queue

ServerCoordinationApi
  owns: mapping from decoded network object to server collaboration operation
  may: validate current authoritative read-set and create domain requests
  must not: expose socket/codec details to domains

CommunicationSessionComponent
  owns: session state only when the selected integration binds it into ECS
  may: accept ordered sequence and advance legal session stage
  must not: be required by the GatewayApi in this design revision

Domain Owner
  owns: domain state and domain invariant
  may: perform final validation and authoritative commit
  must not: reparse wire bytes or trust packet-declared actor identity
```

服务器协作系统可以把一个网关对象映射成多个不同目标 owner 的请求，但每个请求必须表达单一目标 owner 的语义。网关本身不创建这些请求，也不能创建一个同时承载 Player、World、Inventory、Combat 和生命周期权威状态的复合 ECS 组件。

## 4. FrameContract：网络模块对网关提供的输入保证

### 4.1 归属和 API 结果

FrameContract 属于网络模块，不属于网关本身。它的输入是传输适配器收到的任意字节块，输出是一个已经解码的网络对象，或连接级帧/协议故障。

网络模块内部可以经过：

```text
字节块
  → 帧组装
  → profile/binding 选择
  → wire body 解码
  → 独立拥有的 NetworkDecodedMessage
```

网关 API 不接受 `Socket`、`Stream`、`BinaryReader`、帧租约或 codec 内部对象。它接受网络模块产生的已拥有对象和一个由组合入口定义的最小输入封套。连接、会话和 actor 如何同步到这个封套，本轮不规定。

网络模块输出的对象至少要有：

```text
NetworkMessageType / RouteKey
DecodedPayload
ProtocolProfileKey
WireDirection
NetworkObjectSequence（如果网络模块已经提供）
```

具体 `SessionEpoch`、玩家绑定、world scope 和 actor 是否放入封套，由后续网关适配设计决定；它们不能被网络对象本身伪造为权威身份。

### 4.2 网络模块状态

```text
NeedMoreData
  网络模块内部仍在等待完整帧，不进入网关。

Decoded
  网络模块已经形成完整帧并成功生成 NetworkDecodedMessage，交给 GatewayApi。

ProtocolFault
  长度、边界或 wire codec 无法继续信任，由网络模块按连接 API 报告。
```

`Dropped` 不属于 FrameContract 的普通输出。网络模块只负责报告“无法形成/解码对象”的故障；只有对象进入网关后，ValidationContract 或 SliceContract 才能决定丢弃。

### 4.3 规则

| 情况 | 处理 |
|---|---|
| 长度头不足 2 字节 | 网络模块保留半帧，等待后续字节 |
| `totalLength < 3` | 网络模块产生 `InvalidLengthPrefix`，按连接 API 关闭或报告 |
| `totalLength` 超过 profile/连接最大值 | 网络模块产生 `FrameLengthOutOfRange` |
| body 尚未收齐 | 网络模块保留半帧；无进展超过期限则 `PartialFrameTimeout` |
| 一次收到多个完整帧 | 网络模块按来源内序号逐个解码 |
| packet 82 的 module header 不完整 | 网络模块产生 `TruncatedModuleFrame` |
| 完整帧的 MessageId/格式未登记 | 网络模块不能构造对象，按网络模块错误 API 报告；不能在字节层重同步 |
| 连接正常 EOF 且无半帧 | 网络模块报告正常结束 |
| 连接 EOF 时仍有半帧 | 网络模块产生 `IncompleteFrameAtEof` |
| 解码对象邮箱没有容量 | 网络模块通过 GatewayApi 的 admission/backpressure API 得到结果；不能静默丢有序对象 |

FrameContract 不允许通过扫描后续字节寻找“看起来像下一个长度”的位置恢复。长度前缀一旦失去可信性，网络连接边界已经损坏。

### 4.4 资源所有权

```text
传输回调借用的字节
  → 网络模块半帧/完整帧拥有期
  → 生成独立 NetworkDecodedMessage
  → 释放网络模块帧
  → 网关只拥有 NetworkDecodedMessage
```

packet 对象不能引用已经释放的 frame buffer。`ReadOnlyMemory<byte>` 不自动表示拥有期或不可变性。

### 4.5 NLTX 当前落位

- `PacketFrameAssembler` 继续是网络模块内 FrameContract 的基础设施实现；
- `PacketTcpConnection` 或其他传输连接负责提供来源代次/序号，但具体如何映射到网关封套留待组合入口；
- `InboundRawFrame` 可以继续作为网络模块到通信适配器的内部载体，不是 GatewayApi 的公开输入；
- `CommunicationSessionIngress` 的目标输入应逐步从 raw frame 转为 `NetworkDecodedMessage` 或等价对象；
- `CommunicationIngressPreparationSystem` 不从字节或 raw frame 重新寻找边界，也不承担 wire decode。

## 5. ValidationContract：网关对解码对象做通用准入

### 5.1 封存的网关路由目录

网关在启动阶段建立并封存 `CommunicationIngressRouteCatalog`。它登记的是“网络模块产生的对象类型/路由键如何进入服务器协作 API”，不是 wire codec 的布局目录，也不是每个模块自持的可变注册表。

每条网关路由至少包含：

```text
RouteKey
  NetworkMessageType
  ModuleId / Action（若适用）
  ProtocolProfileKey

Admission
  AllowedSourceKinds
  AllowedStages（若组合入口提供 stage）
  RequiresBoundActor（若组合入口提供 binding）

Limits
  MaximumObjectBytes
  MaximumItems
  MaximumPerWindow
  MaximumBytesPerWindow

Scheduling
  OrderingClass
  CostClass
  CanDefer
  CanDrop
  MaximumDeferrals
  MaximumAge

Behavior
  DecodedObjectType
  GatewayValidator
  ServerCoordinationHandoff
```

目录封存后必须拒绝重复路由、未知对象类型、运行时替换路由，以及网络模块绕过 GatewayApi 直接进入 ECS 的注册。

### 5.2 验证顺序

```text
NetworkDecodedMessage
  → 网关路由查找
  → 对象契约检查
  → 通用来源/阶段/配额准入
  → 网关输入封套检查
  → ServerCoordinationApi
  → ServerCoordinationResult
```

网络模块已经负责 MessageId、Direction、ModuleId、Action、body 长度、flags、字符串/数组上限和 trailing bytes。网关验证对象类型、profile key、方向、路由和通用配额；它不反向调用 decoder，也不从对象重新推导 wire 字段。

连接和会话上下文如何同步到网关，本设计只规定 API 位置，不规定具体实现。如果组合入口提供 `CommunicationSessionComponent` 的只读快照，网关可以使用它；其他网络宿主也可以提供等价的不可变 admission context。网关不能创建第二个会话真源。

网关不能把网络对象里的 Player、Owner、Author 或 Slot 字段直接提升为权威 actor。服务器协作系统根据它获得的可信上下文和领域事实决定目标身份。

涉及游戏状态的空间、权限、generation、revision 和资源检查由服务器协作系统定义。服务器协作系统决定对象应该生成哪个或哪些领域请求；网关不直接查询或写入 ECS，也不重新解析原始 wire 字节。

### 5.3 网关结果和服务器协作结果

网关 API 的结果：

```text
GatewayAdmissionResult
  Accepted(GatewayAcceptedMessage)
  Rejected(GatewayRejection)
  Closed(GatewayCloseReason)
```

`GatewayAcceptedMessage` 是网关交给服务器协作 API 的不可变对象封套：

```text
RouteKey
NetworkDecodedMessage
IngressSequence（若组合入口提供）
SchedulingKey（不透明来源键，语义待后续适配）
AdmissionContext（不透明只读上下文，具体连接/会话同步不在本轮规定）
```

服务器协作 API 的结果：

```text
ServerCoordinationResult
  Accepted(RequestsToDomainOwners)
  Rejected(OwnerRejection)
  Deferred(NeedsLaterCoordination)
  OutcomeUnknown(OwnerExecutionUncertain)
```

网关不把 `ServerCoordinationResult.Accepted` 解释成 ECS 已经完成更新；它只记录对象已经交给服务器协作系统。服务器协作系统再把对象映射为目标领域请求，目标 owner 在自己的调度阶段完成最终校验和权威提交。

### 5.4 失败结果

`Rejected` 表示对象已经消费，来源仍可继续；`Closed` 表示网关认为来源或协议状态不再可信。错误使用稳定内部诊断码和定位载荷：

| Facility | Code 示例 | 默认动作 |
|---|---|---|
| Network module | `InvalidLengthPrefix`、`TruncatedBody`、`CodecInvariantBroken` | 由网络模块按 API 报告 |
| Gateway route | `UnknownRoute`、`ProfileMismatch`、`ObjectTypeMismatch` | 网关拒绝 |
| Gateway budget | `RateLimited`、`GatewayQueueFull`、`ValidationBudgetExceeded` | 延期、拒绝或关闭 |
| Coordination | `OwnerUnavailable`、`StaleRevision`、`Unauthorized`、`TargetUnavailable` | 由服务器协作结果决定 |

内部诊断码不自动成为线路协议码。未来若需要对端看到拒绝原因，必须另行定义版本化协议字段。

### 5.5 API 形状

以下是边界契约的概念形状，不是本轮立即新增的源码。名称可以在实现计划中调整，但三层关系必须保持：

```csharp
namespace Terraria.Network.Gateway;

// Network module owns the payload object. The gateway never receives a socket frame or reader.
public sealed record NetworkDecodedMessage(
    NetworkRouteKey Route,
    string ProfileKey,
    Type PayloadType,
    object Payload,
    long? SourceSequence);

public interface ICommunicationIngressGateway
{
  GatewaySubmitResult Submit(
      NetworkDecodedMessage message,
      GatewaySourceContext source);

  GatewaySliceReceipt ProcessSlice(
      in GatewaySlicePlan slice,
      IServerCoordinationIngress coordination);
}

public interface IServerCoordinationIngress
{
  ServerCoordinationResult Accept(
      GatewayAcceptedMessage message,
      in ServerCoordinationContext context);
}
```

这些 API 有以下硬边界：

- `NetworkDecodedMessage.Payload` 是网络模块创建并交付的独立对象；网关不拥有 wire buffer，也不调用 decoder；
- `GatewaySourceContext` 是组合入口提供的来源封套；连接和会话如何同步进去不在本设计中，网关不自行查询 socket 或复制 ECS session；
- `ICommunicationIngressGateway.Submit` 只接收对象并返回提交结果，不执行游戏状态更新；
- `ProcessSlice` 由服务器 tick 的 Preparation 入口调用，负责预算、公平和把接受对象交给 `IServerCoordinationIngress`；
- `IServerCoordinationIngress.Accept` 才是“对象如何映射为服务器协作操作”的 API；它可以产生 Player/World/Chat/Combat 等独立请求，但网关不看到这些请求的内部结构；
- `GatewayAcceptedMessage` 可以包含 route、payload 和不透明 admission context，但不能包含 socket、`ArchWorld`、`BinaryReader`、`PacketBinding` 或领域组件引用；
- `ServerCoordinationResult` 的成功只表示服务器协作系统接受了对象并完成了自己的交接语义，不代表具体 ECS owner 已经提交状态。

推荐的目录/命名空间边界如下：

```text
src/NSSLC.Network/
  Network/Transport/       # socket、监听、连接生命周期
  Network/Codec/           # profile、binding、wire decoder、NetworkDecodedMessage factory
  Communication/Gateway/   # ICommunicationIngressGateway、route catalog、slice scheduler
  Communication/Session/   # 如果选用 ECS session 绑定，则放会话适配和输入封套

src/NSSLC.Server/ 或通信协调边界/
  Communication/Coordination/  # IServerCoordinationIngress 的服务器组合实现
```

网络模块和网关仍可编译在同一个 `NSSLC.Network` 项目中，但命名空间和引用方向必须保持：

```text
Terraria.Network.Transport / Terraria.Network.Codec
  → Terraria.Network.Gateway.Contracts

Terraria.Network.Gateway
  → Gateway.Contracts + 时间/调度抽象
  → 不引用 Transport、Codec 内部类型

Server coordination
  → Gateway.Contracts
  → ECS request/owner API
  → 不引用 socket、stream、wire decoder
```

如果现有 `PacketGateway` 同时包含 codec 查找、连接读取、会话状态、handler 调用和出站 dispatch，后续应按上述边界拆分或加适配层；不能把现有大类直接当作新的领域模型。

## 6. 转发数据包：权威转发计划

### 6.1 参考客户端揭示的转发类别

`D:\TRbackup\最新的客户端` 中的转发不是一个统一的“把原包广播出去”动作。旧客户端的 `NetMessage.SendData`、`TrySendData` 和 `NetManager.Broadcast` 展示了几种不同语义：

| 参考行为 | 旧代码证据 | NLTX 需要保留的语义 |
|---|---|---|
| 单目标响应 | `remoteClient >= 0`、`SendToClient(packet, playerId)` | 只交给明确目标参与者；目标资格由服务器协作系统确认 |
| 全体活动参与者 | `remoteClient == -1` 的默认循环 | 目标是当前允许接收该事实的参与者集合，不等于所有连接 |
| 除源广播 | `ignoreClient`、packet 13/17/28/29 等调用 | “排除源”是服务器策略，不信任客户端提交的 ignore/remote 参数 |
| 区段/兴趣转发 | packet 20/23/27/28 根据 `TileSections` 或 `SectionRange` 筛选 | 目标集合由世界/实体 owner 提供的 interest 事实决定 |
| 加入/同步单播 | packet 3/7/9/10/12/49/129 等按加入阶段发给单个客户端 | 同步对象必须绑定目标会话阶段和世界修订，不能当普通广播 |
| 模块条件广播 | `NetManager.Broadcast(packet, condition)` | 模块 owner 产生目标条件或已解析目标，不由网络层猜测 |
| 回环 | `BroadcastOrLoopback`、`SendToServerOrLoopback` | 回环归入 `SingleTarget` 的宿主目标上下文，不是用目标编号或空目标表示 |

这些类别的共同点是：目标选择发生在服务器掌握权威状态之后。旧客户端把目标选择、状态修改和编码发送集中在 `MessageBuffer.GetData`/`NetMessage.SendData`，NLTX 必须把它们拆开。旧代码中的 `remoteClient == -1`、`ignoreClient == -1` 等哨兵值只作为兼容证据，不进入 NLTX 的转发模型。

### 6.2 两种转发路由

NLTX 只保留两个顶层转发枚举值：单目标和广播。加入同步、回环、排除源、区段兴趣、模块条件和 owner 已解析的目标集合，都是这两个路由值携带的数据或服务器协作系统已经解析出的受众信息，不再扩展成新的顶层枚举成员。

```csharp
public enum ForwardingRouteKind : byte
{
  SingleTarget = 0,
  Broadcast = 1
}
```

概念上的路由构造只有两种：

```csharp
ForwardingRoute.SingleTarget(targetParticipant, context)
ForwardingRoute.Broadcast(resolvedAudience, context)
```

`SingleTarget` 必须携带一个明确的当前参与者。加入和同步单播属于 `SingleTarget`，同步阶段、世界 revision 等信息放入 `context`，不新增枚举值。回环如果需要存在，也属于宿主提供的一个明确单目标；它不是通过空目标或特殊编号表示的第三种路由。

`Broadcast` 必须携带服务器协作系统已经解析出的受众快照或受众查询上下文。受众可以来自：

- 全体当前符合资格的参与者；
- 符合资格但排除来源参与者；
- 世界区段或实体 interest 订阅者；
- 封存的模块转发策略；
- owner 已经明确解析的参与者集合。

这些是 `Broadcast` 的受众数据和解析策略，不是 `ForwardingRouteKind` 的额外枚举值。网关/网络模块不执行任意客户端 predicate，也不根据 `remoteClient`、`ignoreClient`、Player slot 或空目标猜测受众。

路由构造器必须拒绝错误字段组合：

- `SingleTarget` 没有目标时失败；
- `Broadcast` 没有服务器协作提供的受众快照/解析上下文时失败；
- 显式受众集合为空或含重复/过期参与者时失败；
- 单目标和广播都不能从客户端输入中直接得到目标身份；
- 不得使用 `remoteClient == -1`、`ignoreClient == -1`、`playerSlot = 255` 或空集合代替两个枚举值。

### 6.3 NLTX 的权威转发关系

入站网关只负责把 `NetworkDecodedMessage` 交给服务器协作系统。转发由服务器协作系统在目标领域 owner 提交成功后产生：

```text
Network module
  → NetworkDecodedMessage
  → GatewayApi
  → ServerCoordinationApi
  → domain request(s)
  → authoritative owner commit
  → AuthoritativeForwardingPlan
  → Network output object API
  → network module encode / transport (本设计不展开)
```

`AuthoritativeForwardingPlan` 是状态提交后的应用结果，不是入站网关命令，也不是原始帧副本。它至少表达：

```text
CommittedVersion
CausalInputSequence（若有）
ForwardingObject（类型化、独立拥有）
Audience
SourcePolicy
World/Entity Revision（若适用）
```

网络模块随后可以根据自己的协议 profile 把 `ForwardingObject` 编码为一个出站对象。编码、排队、发送时机、发送失败和本地 socket 收据不在本设计中。

### 6.4 转发计划的目标语义

目标选择不使用客户端提供的 `remoteClient`、`ignoreClient`、Player slot 或 Owner 字段作为权威依据。服务器协作系统根据提交结果和当前参与资格生成 `ForwardingRouteKind.SingleTarget` 或 `ForwardingRouteKind.Broadcast`，并同时提供对应的目标或受众数据：

```text
ForwardingRouteKind.SingleTarget + TargetParticipant
ForwardingRouteKind.Broadcast + ResolvedAudience
```

`Audience` 只描述目标语义，不要求本轮解决连接 epoch 与会话状态如何同步到网关或传输层。目标集合的解析由服务器协作/组合入口完成；网络模块不根据距离、阵营或 packet 内容自行筛选。

### 6.5 转发必须晚于权威提交

服务器协作系统不能在入站对象刚通过网关时就生成权威转发。顺序必须是：

```text
网关准入
  → 服务器协作映射
  → 领域 owner 最终校验
  → 权威状态提交
  → 读取提交结果/修订号
  → 生成 AuthoritativeForwardingPlan
```

因此：

- owner 拒绝时，不生成成功转发；
- 目标状态变化但 owner 没有提交成功时，不把客户端原始对象广播出去；
- 同一入站对象造成多个领域结果时，每个结果产生独立的转发计划，不能把多个 owner 的状态拼成一个未经定义的网络对象；
- 转发计划必须携带提交版本或等价修订，便于后续输出侧判断它对应的权威状态；
- 转发失败不会回滚已提交的领域状态；状态修复依赖后续权威快照或新的领域事实。

### 6.6 禁止原始包透明转发

NLTX 不允许以下行为：

```text
收到客户端 packet 13
  → 不经 Player owner
  → 直接把同一 byte[] 发给其他客户端
```

原因是原始包可能包含：

- 客户端声明的玩家槽位或 owner；
- 只对发送者成立的字段；
- 需要服务器重写的 generation、revision 或目标身份；
- 服务器不应继续传播的非法、过期或未提交状态；
- 只对某些参与者可见的区段和实体内容。

转发必须从权威对象或权威提交结果重新构造。即便输入对象和输出对象在字节布局上相似，也不能把它们视为同一个原始帧。

### 6.7 多参与者目标和部分结果

转发计划可以包含多个参与者，但它不构成“发送原子事务”。本设计只定义计划语义，不定义实际发送：

```text
AuthoritativeForwardingPlan
  表示服务器决定哪些参与者应该得到哪个权威对象。

Network output layer
  后续决定如何逐目标编码、排队和发送。
```

如果未来输出层只能交付部分目标，不能把部分发送伪装成整组成功，也不能回滚领域状态。输出层应保留每个目标的本地处理结果；这属于发送设计，不在本轮展开。

### 6.8 现有 NLTX 类型的定位

当前 [OutboundPacketIntent.cs](../../../../NSSLC.Network/Communication/Session/OutboundPacketIntent.cs) 已携带 `TargetEpochs`、`IgnoreEpoch`、`MessageId`、`Payload`、`CommitVersion` 和优先级。它可以作为现有输出接缝的实现材料，但按本设计应遵守：

- 它由服务器协作系统或提交后的网络投影产生，不由入站网关直接生成；
- `TargetEpochs` 必须来自服务器协作系统根据 `SingleTarget` 或 `Broadcast` 及其目标/受众数据解析出的资格，不来自客户端 packet；
- `IgnoreEpoch` 不能继续作为语义哨兵字段；如果保留在过渡实现中，它只能由 `Broadcast` 的已解析受众策略内部填充，公开契约应改为显式 route/audience；
- `CommitVersion` 必须对应已经提交的领域事实；
- `Payload` 是重新编码前的受控输出对象/字节，不能直接别名入站原始帧；
- 实际发送仍由 `CommunicationOutboundProjectionSystem` 和 host delivery 处理，本设计不改变其调度。

当前 [GameCommunicationAdapter.cs](../../../../NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs) 中部分处理器会在请求入队时直接返回 `OutboundPacketIntent`。这只能视为现有过渡实现；目标设计要求先由服务器协作系统和领域 owner 完成提交，再产生权威转发计划。聊天和世界投影中“先消费已提交事实，再生成 outbound intent”的方向更符合目标边界。

## 7. SliceContract：网关处理解码对象的时间片

SliceContract 不创建第二个网络模拟时钟。它绑定 `EcsServerTickContext.Tick`，在通信准备段运行：

```text
Network module
  → 交付 NetworkDecodedMessage

CommunicationIngressGateway
  → 本 tick 的 route / budget / fairness slice

ServerCoordinationSystem
  → 消费 GatewayAcceptedMessage，定义请求和状态更新
```

每个输入窗口建立 cutoff。窗口开始前已经交给网关 API 的对象可以参加当前 tick；窗口开始后新到达的对象进入下一 tick。连接和会话信息如何让网关获得 cutoff key 留待适配设计。

每个 slice 至少包含：

```text
Tick
CutoffIngressSequence（若来源提供）
MaxObjects
MaxBytes
MaxGatewayValidationWork
MaxCoordinationHandoffWork
MaxWallClock
PerSourceQuantum
```

网关只计量对象处理和交接成本，不计量服务器协作系统内部的 ECS 提交成本；后者由 ECS 调度和各系统的验证负责。

### 7.1 顺序和公平

每条网关路由显式声明顺序类别，默认是 `OrderedCommand`：

| 类别 | 语义 | 规则 |
|---|---|---|
| `Control` | 来源生命周期或协议控制对象 | 优先保持；不静默丢弃 |
| `OrderedCommand` | 会改变服务器协作输入语义的对象 | 同一 `SchedulingKey` 内严格顺序 |
| `CoalescibleState` | 明确允许旧值被新值替代的对象 | 必须有稳定 key；未注册不得合并 |
| `Bulk` | 高成本对象或批量同步对象 | 独立成本预算；可有界延期 |

不同来源之间不建立全局业务顺序。调度器使用稳定轮转或等价公平策略，每个来源受 object、byte 和 work quantum 限制。

这条规则不允许冲突命令被公平轮转改写因果关系。对同一世界坐标、物品槽、实体或生命周期目标等非交换目标，服务器协作系统必须保留网关提供的 `IngressSequence` 作为确定性裁决键；只有彼此独立或已声明可合并的状态对象可以不建立跨来源业务顺序。

### 7.2 结果

每个进入网关的解码对象都得到：

```text
Processed
  网关已把对象交给 ServerCoordinationApi。

Deferred
  对象通过通用准入，但本 tick 没有网关处理预算；带 deadline 和次数限制进入后续窗口。

Dropped
  对象已被网关消费且不再交给 ServerCoordinationApi，带稳定原因。

Closed
  网关或网络模块认为来源不再可信，禁止后续业务输入。
```

`Processed` 不表示服务器协作系统已经完成 ECS 更新，也不表示任何出站消息已经发送。

`Deferred` 必须记录 route、scheduling key、对象序号（若有）、首次观察时间、上次尝试时间、延期次数、deadline 和原因。超过 `MaximumDeferrals` 或 `MaximumAge` 后转为 `Dropped(DeadlineExpired)`，除非路由策略要求关闭来源。

### 7.3 网关与服务器协作超时

服务器协作 API 是网关的下游 API：

```text
服务器协作尚未开始
  → 网关可以 Deferred 或 Dropped

服务器协作已经开始但在期限内没有结果
  → OutcomeUnknown
```

`OutcomeUnknown` 不等于 `Dropped`，也不能自动重试。具体是暂停来源、关闭来源还是交由协调系统恢复，本轮只保留结果语义，不规定连接/会话同步。

## 8. NLTX 代码落位和明确边界

| 当前代码 | 目标角色 | 边界要求 |
|---|---|---|
| `CommunicationHostRuntime` | 网络模块宿主 | 继续处理传输，不调用 ECS owner |
| `PacketTcpConnection` / `PacketFrameAssembler` | 网络模块 FrameContract | 负责帧组装和 wire 边界 |
| `InboundRawFrame` | 网络模块内部载体 | 不作为 GatewayApi 的公开对象输入 |
| `PacketFrameCodec` / `PacketBinding` | 网络模块 codec | 输出独立 `NetworkDecodedMessage` |
| `CommunicationSessionIngress` | 网络模块到网关/ECS 的有界对象邮箱 | 从 raw frame 逐步收敛到解码对象或明确适配封套 |
| `CommunicationIngressPreparationSystem` | ECS tick 适配器 | 执行网关 slice，并向 ServerCoordinationApi 交接 |
| `CommunicationSessionComponent` | 可选 ECS 会话权威 | 不作为 GatewayApi 的内置状态真源 |
| `CommunicationSessionTickSystem` | 服务器协作执行入口 | 消费 `GatewayAcceptedMessage`，定义请求和更新 |
| `TerrariaProtocolAdmissionHandler` | 网络对象到协作输入的协议适配 | 不再同时承担 wire decode、网关调度和领域更新 |
| `GameCommunicationAdapter` | 服务器协作映射 | 把解码对象映射为各领域请求，保留 owner 权威 |
| `PacketGateway` | 网络项目中的现有实现原型 | 后续按 GatewayApi/ServerCoordination 边界拆解；不作为领域模型本身 |
| `CommunicationOutboundProjectionSystem` | 出站投影 | 本设计不改动 |

网络模块和网关代码可以继续在同一项目中，但至少要形成以下代码边界：

```text
Network/Transport
  socket、监听器、连接、帧组装

Network/Codec
  profile、binding、wire decoder、NetworkDecodedMessage

Communication/Gateway
  GatewayApi、route catalog、slice scheduler、gateway results

Communication/Coordination
  ServerCoordinationApi、对象到领域请求的映射

Communication/Session
  可选 ECS session 状态和会话系统
```

目录名可以按当前项目的局部组织调整，但依赖方向和 API 边界必须保持。网关目录不能引用 codec 内部类；协调目录不能引用 socket/stream；领域 owner 不能引用网络模块内部类型。

## 9. 失败、诊断和验证

失败按层转换：

```text
Network module wire failure
  → 网络模块稳定错误结果

Gateway route/budget failure
  → GatewayRejection / Deferred / Closed

ServerCoordination business failure
  → ServerCoordinationResult.Rejected

Owner state failure
  → 领域 Result / Request rejection

Coordination started but result unknown
  → OutcomeUnknown，不自动重试
```

诊断至少记录 route、network message type、来源 key/序号（若组合入口提供）、gateway tick/slice、failure facility/code、queue age 和 object/work cost。不记录密码、HostToken 和完整玩家私有载荷。

验证分成三层：

### 9.1 网络模块验证

- 半帧、粘包、多帧、非法长度、EOF 半帧；
- codec 截断、trailing bytes、module header 截断；
- 网络模块输出对象拥有独立内存；
- 网络模块不调用 ECS 或服务器协作系统的状态写入口。

### 9.2 网关 API 验证

- 已登记对象路由成功；
- 未知对象类型/route 被拒绝；
- profile/direction 不匹配被拒绝；
- route 配额、object bytes、slice budget 生效；
- 来源序列顺序和公平轮转生效；
- `Processed / Deferred / Dropped / Closed` 全部有明确收据；
- 网关不解析 raw wire，不直接修改 ECS。

### 9.3 服务器协作验证

- gateway accepted object 能映射到目标领域请求；
- 一个对象涉及多个 owner 时拆成独立请求；
- owner 根据当前权威状态拒绝过期 generation/revision；
- owner 业务拒绝不会被网关误判为 codec 故障；
- owner 结果未知不会自动重试；
- 服务器协作系统是唯一决定“数据如何更新”的入口。

## 10. 待评审决策

1. `NetworkDecodedMessage` 的最小公共 API 是只包含对象类型与 payload，还是同时带 profile/direction/来源序号？
2. 连接和会话上下文未来由组合入口以 `AdmissionContext`、opaque source key 还是 ECS 查询端口提供？
3. `CommunicationSessionIngress` 是否直接传递 decoded object，还是保留一个网络适配器把 raw frame 转成 object 后再入队？
4. `ServerCoordinationApi` 是否由现有 `CommunicationSessionTickSystem` 承载，还是建立明确的协调器类型？
5. 网关是否允许 `Deferred`，还是第一版只允许 `Processed / Dropped / Closed`？
6. 哪些对象允许 `CoalescibleState`；第一版是否全部关闭合并？
7. 网络模块错误、网关拒绝和服务器协作拒绝的单一码注册表是否在实现前建立？

本设计没有修改生产代码。它只定义网络模块、网关 API 和服务器协作系统之间的边界；连接/会话同步以及出站发送仍留在后续设计。

## 11. 数据包接收、更新与发送时机

本节把“收到”和“发送”拆成可验证的时点。`Network` 线程收到字节、服务器接受一条领域输入、服务器提交权威状态、服务器生成出站对象、socket 完成本地写出，以及客户端应用该对象，不是同一个事件。只有把这些事件分开，才能判断一个包是在当前 tick 生效，还是被推迟到了下一 tick。

### 11.1 六个时点

```text
R0  Transport receive
    网络模块收齐帧、完成 profile/codec 解码并拥有 NetworkDecodedMessage。

R1  Ingress cutoff
    服务器 tick T 的 Preparation 窗口冻结 cutoff；进入窗口的对象参加 T，之后的对象参加 T+1。

R2  Authoritative apply
    目标 owner 在规定的输入提交点接受请求，状态从 State(T-1) 变为 State(T)。

R3  Projection
    屏障后读取已经提交的状态，生成权威出站对象或转发计划；这一步不能读取客户端原始帧来代替提交结果。

R4  Local transport write
    出站对象进入连接队列并完成本机 socket 写出。这个收据只证明本地传输结果，不证明客户端已经应用。

R5  Client apply
    客户端在下一次 Netplay.UpdateInMainThread() 中解码并应用对象，然后才进入该帧的世界模拟。
```

原版客户端和服务端的共同基准是：`Main.DoUpdate` 在世界更新前调用 `Netplay.UpdateInMainThread`；服务端的 `Netplay.UpdateServerInMainThread` 逐连接调用 `NetMessage.CheckBytes`，客户端的对应方法消费自己的连接。之后 `DoUpdateInWorld_Inner` 按玩家、NPC、投射物、物品、时间和世界事件的顺序推进。于是原版的接收语义是 **R1 前完成帧解析，权威效果在世界模拟前可见**，而不是“网络线程什么时候收到就什么时候写任意状态”。证据位于参考客户端的 `Terraria/Main.cs`、`Terraria/Netplay.cs` 和 `Terraria/MessageBuffer.cs`。

### 11.2 按可观察语义分类

| 分类 | 典型消息/事实 | R1 后的权威生效点 | 出站时机 | 客户端一致性要求 |
|---|---|---|---|---|
| `SessionControl` | Hello、PlayerInfo、WorldData、Section、Spawn、FinishedConnecting、关闭/踢出 | Preparation 中按单会话序列推进阶段和绑定 | 同一 tick 的控制队列；必须早于 Active 后的普通状态包 | 阶段包先到，客户端在进入 Active 后才接受 gameplay 流 |
| `PreSimulationCommand` | 玩家控制/位置、装备槽、世界交互、门/机关、物品归属和释放 | 在 T 的第一个依赖该事实的模拟系统之前由 owner 提交 | owner 提交后由 Projection 产生确认或状态差异 | T 的玩家、世界、物品、碰撞和 AI 必须读取 State(T) |
| `CombatCommand` | NPC 伤害、投射物生成/终止等会改变实体战斗状态的输入 | 在 NPC/投射物本 tick 更新之前完成校验和提交 | 伤害、死亡、生成和终止事实提交后投影 | 客户端的生命、实体存在和命中反馈不能稳定晚一个 tick |
| `StateSnapshot` | 玩家、NPC、投射物、物品、生命/蓝量/增益和世界差异 | 不作为服务器输入；只读取已提交状态 | 屏障后的 Projection；按领域修订号产生新快照 | R5 在客户端下一次世界更新前应用，旧修订不能覆盖新修订 |
| `PresentationEvent` | 聊天、战斗文字、音效、表情、状态文本 | 先由 Chat/Combat/Session owner 提交事实 | 提交后的 Projection，可使用独立优先级 | 事件可延迟，但不能在 owner 拒绝前广播 |
| `BulkSnapshot` | 世界头、初始区段、重同步区段 | 只在握手或明确的 section 请求阶段生成 | 有序、可背压的 normal/control 流 | 不得被 realtime gameplay 包插入到会破坏协议阶段的位置 |
| `TransportLifecycle` | 半帧超时、协议故障、连接关闭 | 网络模块或宿主生命周期立即决定 | 关闭/错误收据；不生成伪造的领域成功 | 关闭必须阻止该 epoch 的后续输入和出站发送 |

`SessionControl`、`BulkSnapshot` 和 `PreSimulationCommand` 不能仅因为它们“也是 packet”就共用一个没有时机信息的队列。它们拥有不同的顺序、延期和失败语义。`StateSnapshot` 与 `PresentationEvent` 可以在 R3 统一投影，但仍须保留各自的修订和受众规则。

### 11.3 参考客户端与当前调度器的对照

参考客户端的 `MessageBuffer.GetData` 在世界更新前直接处理关键输入：包 13 写入玩家控制、位置和速度；包 17 调用 `WorldGen` 改变地块、墙、导线或机关并随后发送转发；包 27 创建或更新投射物；包 28 直接调用 NPC 受击逻辑并发送伤害/死亡结果。它们的共同性质是 **输入在本 tick 的实体模拟前可见**。这不是要求 NLTX 复制旧的静态数组写法，而是要求保留可观察的提交时点。

当前 NLTX 默认分段计划中的相关系统顺序为：

```text
Preparation
  CommunicationIngressPreparation
  CommunicationSessionTick
  ItemUseEmission → EmissionDrain → EntitySpawnRequest

Simulation
  PlayerInputApply
  ... 玩家、物理、世界、物品、NPC、战斗输入的消费者 ...

Commit
  ItemRequestCommit
  CommunicationSessionCommit
  ... Combat*、EntityTermination、WorldInteractionCommit ...

Barrier

Projection
  NetworkNpcProjection
  ChatNetworkProjection
  NetworkWorldProjection
  CommunicationOutboundProjection
```

还要区分“实际调用顺序”和“读写声明推导出的顺序”。当前 `EcsServerRegistrationOrder.DataFlow` 把 `CommunicationIngressPreparation` 声明为写入 `PlayerInputRequestQueueComponent`，把 `CommunicationSessionTick` 声明为读取该队列并写入 `ChatMessageRequestQueueComponent`；实际代码却是在 `CommunicationSessionTick` 调用 handler 时同时写入玩家、聊天、物品、战斗和世界交互输入，`CommunicationIngressPreparation` 只把入站帧放入会话缓冲。因而 compiled scheduling 不能从现有声明证明这些通信输入边，下面的时机判定以实际注册序和方法调用为准；在实现网关前必须修正声明，否则计划哈希不能作为时序正确性的证据。

对照判定如下：

| 当前路径 | 判定 | 原因 |
|---|---|---|
| 包 13/5 → `CommunicationSessionTick` → `PlayerInputApply` | 入站时机相符 | 玩家控制与库存槽位更新在相关消费者前提交。包 5 的出站时机见第 11.5 节 |
| 包 82 → `ChatDomain` → `ChatNetworkProjection` | 语义相符 | 聊天不是世界模拟输入，广播在 Chat owner 提交后产生 |
| 包 17 → `WorldInteractionCommit` | 严格模式晚一个 tick | 原版地块/机关在解析时已改变，当前系统在物理、世界和 NPC 模拟之后才写入 |
| 包 21/39/151 → `ItemRequestCommit` | 物品模拟晚一个 tick 看到结果 | 原版物品事实在网络处理点生效，当前 `ItemTick` 先运行，Item owner 随后在 Commit 段提交 |
| 包 28 → `CombatAttackRequest`/`CombatDamageRequest`/`CombatNpcResult` | 严格模式晚一个 tick | 原版 NPC 受击发生在 `UpdateWorld_NPCs` 前，当前伤害结果在实体模拟之后结算 |
| 包 27/29 客户端上行投射物同步 | 当前未形成闭环 | `GameCommunicationAdapter` 没有对应的上行处理分支，不能由已有包 23/27 出站投影推导为已支持 |
| NPC/世界/聊天 Projection → `OutboundPacketIntent` | 基本相符 | 投影位于屏障后，能读取本 tick 已提交的状态；仍需补修订号和阶段顺序约束 |

因此，当前调度器只能证明玩家输入和聊天路径的局部同 tick 语义，不能证明完整的原版客户端行为一致性。若验收目标是严格保持客户端看到的数据和行为时点，必须为世界交互、物品状态和战斗输入增加位于 Simulation 之前的输入提交点，或明确承认它们是 T+1 语义并为客户端增加对应的预测/修正协议。前者是本项目当前目标下的默认选择。

### 11.4 同 tick 提交规则

服务器协作系统应把一个输入对象映射为带目标 tick 的请求，并按以下规则提交：

```text
R1 cutoff(T)
  → 路由、来源、阶段和值域检查
  → 保留 epoch、per-session PacketSequence 和全局 IngressSequence
  → 进入 PreSimulationCommand 或 CombatCommand 队列
  → 在所有依赖该事实的系统之前由 owner 提交
  → 屏障后读取提交结果并生成 R3 出站对象
```

`PlayerInputApply` 只是这个规则的一个实现。世界、物品和战斗不应因为系统名字叫 `Commit` 就被固定到模拟之后；决定位置的是原版可观察的消费者。推荐的调度形状是新增一个明确的 `InputCommit` 段，位于通信 Preparation 和实体 Simulation 之间，或将各 owner 的输入提交系统放入该位置。原有的最终结果结算仍可保留在屏障前的 Commit 段。

同一会话必须保持 `PacketSequence` 严格递增。不同会话的公平调度不能改变存在冲突的命令顺序：网关应使用 `IngressSequence` 作为同一 tick 的确定性裁决键，至少在相同世界坐标、相同物品槽、相同 NPC 或相同实体生命周期目标上保持先后关系。只有声明为可合并的状态快照才能跳过旧值；控制命令和战斗命令不能合并。

### 11.5 出站顺序与客户端应用

出站顺序应按“控制阶段、权威事实、表现事件”的因果关系定义，而不是只按 realtime/normal 两条物理队列定义：

1. `SessionControl` 和 `BulkSnapshot` 必须先于 Active gameplay 状态包。当前 `HandleSpawn` 在 `CommunicationSessionTick` 中把会话推进到 Active，而 `NpcNetworkProjection` 随后可以生成 realtime 包 23；如果包 129 仍在 normal 队列，realtime worker 可能先写包 23，破坏握手顺序。发送层需要控制包闸门、同会话序列或等价的阶段屏障。
2. 同一领域的状态快照必须使用单调 `CommitVersion`。目前握手、聊天、NPC 和部分 gameplay intent 使用 `CommitVersion.Initial`，不能据此证明旧快照不会覆盖新快照；版本必须由对应 owner 的提交修订产生。
3. 服务器只在 R3 产生输出对象，不能在 packet handler 刚入队时把客户端输入原样作为成功广播。当前包 5 路径直接返回一个 outbound intent，需改为库存 owner 提交后的投影，才能满足“转发晚于权威提交”。
4. `CommunicationOutboundProjectionSystem` 的每 tick 批边界只能证明提交批次和连接写出顺序；它不能证明客户端已应用。R4 收据应继续与客户端确认分开，客户端应用证据只能来自下一次 R5 观察或协议层明确的 ack。

### 11.6 一致性判定

对 tick `T` 定义：`I_T` 为 cutoff 前进入的合法输入，`S_T` 为 owner 提交后的权威状态，`O_T` 为屏障后产生的出站对象，则目标关系是：

```text
S_T = Commit(Owners(Validate(I_T), S_(T-1)))
O_T = Project(S_T, audience_T, revision_T)
ClientApply(O_T) happens before the client's next world simulation
```

满足以下条件时，可以证明客户端数据和行为在时序上与参考客户端一致：

- `PreSimulationCommand` 和 `CombatCommand` 在 T 的消费者前提交；
- 同源顺序、冲突目标顺序和会话阶段顺序不被公平调度打乱；
- 输出只来自 `S_T`，携带对应 revision，并按阶段闸门交付；
- 客户端在本地世界更新前应用该输出，旧 revision 不覆盖新 revision；
- 超载、owner 拒绝、结果未知和连接关闭分别产生可观察结果，不把延期伪装成成功。

默认分段路径可以在 T 的 Commit 段完成包 17、21/39/151 和 28 的权威写入。此时相关模拟消费者已经读过旧值，
最早到 T+1 的模拟才能读到这次变更。即使 T 末的投影和出站值与参考相同，T 内的碰撞、物品更新或 NPC 行为也可能已经不同。
验收时须在第一个依赖该输入的消费者处记录实际读值，并在 R5 观察客户端应用结果。

### 11.7 时机验收矩阵

实现阶段至少需要以下可观察场景：

| 场景 | 必须观察的结果 |
|---|---|
| 同一合法模拟命令在两次回放中分别于 T 的 cutoff 前、后到达，处理预算充足 | 窗内命令在 T 对其首个消费者可见，窗外命令在 T+1 提交一次 |
| T 准入包 13/5 | T 的玩家移动和投影读到包 13 已提交的位置和速度。包 5 的槽位消费者和出站对象均使用已提交的库存值 |
| T 准入包 17 | T 的首个物理或世界消费者读到已提交地块或机关。owner 拒绝时没有成功的地块广播 |
| T 准入包 21/39/151 | 分别提交世界物品创建或更新、释放归属、退场。T 的 `ItemTick` 看到对应槽位的新状态，退场物品从本次模拟中消失 |
| T 准入包 28 | T 的 NPC 模拟读到受击后的生命或死亡状态，客户端收到的伤害或死亡对象对应此次提交 |
| 包 27/29 上行（待接通） | 分别用生成或更新、终止输入验证投射物在目标 tick 的可见性，并核对提交后发出的对象 |
| 同一会话连续包 | PacketSequence 顺序不变，任何包不会跨阶段或跨 epoch 生效 |
| 新会话进入 Active | 包 12/129 等控制包先于包 23、13 等 Active 状态包到达客户端 |
| 正常/实时队列并行 | 不同领域可以分优先级，同一会话阶段和同一领域仍保持因果顺序 |
| 客户端收到旧快照 | 旧 revision 被忽略，不回滚已应用的权威状态 |
| 输入队列超载或 owner 超时 | 得到 Deferred/Dropped/Closed/OutcomeUnknown 的明确收据，不重复提交、不伪造成功 |

## 12. 与调度函数级接口段的绑定

网络模块完成 R0 解码，调度器从 R1 准入起约束 owner 提交、R3 投影与出站提交的顺序。
R4 由宿主传输层完成，R5 由客户端在世界更新前应用。接口定义见[通信接口段与函数级执行计划](../../../../docs/architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md#15-通信接口段与函数级执行计划)。

两份设计的绑定关系固定为：

```text
Receive
  网络模块对象 → 网关准入 → ServerCoordination 输入

Forward
  owner 提交结果 → 权威转发计划 → 受众/修订号

Send
  转发计划/控制对象 → 出站队列
```

通信接口函数的列表是函数级执行计划的输入，不是绕过 DAG 的第二套顺序表。函数之间的读写、会话序列、
提交修订和屏障关系必须进入函数级 DAG；没有依赖证明的函数只能作为串行确定性候选，不能因为位于同一系统或同一层就自动并行。

双系统回放在模拟点比较实际读值，三系统枚举分别检验提交与消费的先后、同会话的 `Send` 调用顺序。
握手包 129 与实时包 23 的生产验收还须沿两条出站队列核对 R4 写出次序和 R5 应用次序。
三种模型各自的候选数、通过数与反例见[三种调度模型的时机验证](../../../../docs/architecture/2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md#1511-三种调度模型的时机验证)。
