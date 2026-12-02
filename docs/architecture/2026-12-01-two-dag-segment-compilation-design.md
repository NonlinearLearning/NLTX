# 双 DAG 与统一段图编译设计

| 项目 | 值 |
| --- | --- |
| 文档 ID | `ARCH-2026-12-01-TWO-DAG-SEGMENT-COMPILATION` |
| 状态 | B0–B5 已全部实施并验证；设计已实现、已双跑验收，生产切换待变更评审（见 §11.1） |
| 日期 | 2026-12-01 |
| 适用范围 | 逻辑更新调度、网络处理调度、网络位置绑定、段图编译与执行 |
| 执行计划 | [双 DAG 段图编译执行计划](../plans/2026-12-01-two-dag-segment-compilation-execution-plan.md) |
| 术语表 | [Scheduling 领域词汇](../../src/NSSLC.Infrastructure/Scheduling/CONTEXT.md) |
| 相关设计 | [Scheduling 组件协作与运行时读写端口设计](2026-11-27-scheduling-component-collaboration-dag-runtime-access-design.md) |
| 相关通信契约 | [NLTX 通信入站网关与包时机分类设计](../../src/NSSLC.Infrastructure/Network/Design/2026-11-29-nltx-communication-ingress-gateway-contracts.md) |

## 1. 目标与非目标

最终模型有两张作为事实来源的 DAG：逻辑更新 DAG 与网络 DAG。网络节点通过独立的位置绑定关系落在逻辑边上，或落在逻辑更新的全局开始/结束边界。编译器把两张图与绑定约束编译成统一段 DAG，交给执行器。

```text
逻辑更新 DAG ─┐
网络 DAG ──────┼─ 编译 + 位置绑定 → 统一 SegmentDag → 执行器
Placement ────┘
```

`SegmentDag` 是编译产物，不是第三份需要人工维护的源图。它必须保留依赖边所表达的偏序；执行层可以由此派生并行层或就绪集，但不得把编译时的列表顺序伪装成图依赖。

本设计规定图之间的关系、绑定、编译和执行契约；不定义各领域函数内部的业务逻辑，也不规定网络协议编解码和 socket 生命周期。

与 2026-11-27 设计第 15 节的关系：本文把“系统 DAG 后再展开函数 DAG”的原型目标收敛为两张源 DAG 加独立位置绑定的统一编译模型。`Receive`、`Forward`、`Send` 的职责边界和通信时机验收仍适用；某个通信函数只有在被选为独立调度单元时才成为 `NetworkDag` 节点，函数清单本身不再构成第二个排序来源。既有原型和生产代码不因本提案自动改变。

## 2. 模型与身份

### 2.1 两张源 DAG 与一个编译产物

| 模型 | 内容 | 关系职责 |
| --- | --- | --- |
| `LogicalUpdateDag` | 逻辑更新节点与逻辑依赖边 | 决定逻辑更新之间的偏序 |
| `NetworkDag` | 网络处理节点与网络依赖边 | 决定网络处理之间的偏序 |
| `NetworkPlacement` | 网络节点到逻辑边/边界的绑定 | 决定网络工作相对逻辑更新的位置 |
| `SegmentDag` | 编译后的混合节点、依赖边和边界约束 | 作为执行器唯一的排序输入 |
| `NodeImplementationBinding` | 编译节点到运行时适配器的映射 | 提供调用实现，不增加或推断依赖 |

节点 ID 应使用不同类型，例如 `LogicalNodeId` 与 `NetworkNodeId`，避免身份碰撞。编译后的图通过带类型的节点引用表示两种节点；运行时实现对象、delegate、连接和 World 不进入图定义。

### 2.2 逻辑 `Start` 与 `End`

逻辑 DAG 在语义上包含保留边界节点 `Start` 与 `End`：

```text
Start → 每个逻辑入口节点
每个逻辑出口节点 → End
```

它们是图节点，但不是可执行系统，不要求运行时实现。`Start` 表示所有逻辑更新之前的全局边界，`End` 表示所有逻辑更新之后的全局边界。编译器负责维护这些边界关系。

源 API 中的 `LogicalNodeId` 只标识普通逻辑更新。为使网络位置可以引用合成的 `Start→入口` 与 `出口→End` 边，边端点使用带类型的 `LogicalEndpointRef`（普通更新节点、`Start` 或 `End`）；保留边界不会与用户节点 ID 冲突。

绑定“全局开始之前”与绑定某个 `Start→A` 边不是同一语义：前者保证早于所有入口，后者只保证早于 `A`。多入口/多出口图尤其需要保留这一区别。

## 3. API 形状

### 3.1 推荐模型

源图只声明节点和自身依赖；placement 独立声明网络节点落点；编译器负责合并。以下为概念 API，不是当前生产代码签名：

```csharp
public abstract record LogicalEndpointRef
{
  public sealed record Update(LogicalNodeId Id) : LogicalEndpointRef;
  public sealed record Start : LogicalEndpointRef;
  public sealed record End : LogicalEndpointRef;
}

public sealed class LogicalUpdateDag
{
  public static LogicalUpdateDag Create(
      IEnumerable<LogicalNodeId> nodes,
      IEnumerable<DagEdge<LogicalNodeId>> edges);

  public IReadOnlyList<LogicalNodeId> Nodes { get; }
  public IReadOnlyList<DagEdge<LogicalNodeId>> Edges { get; }
}

public sealed class NetworkDag
{
  public static NetworkDag Create(
      IEnumerable<NetworkNodeId> nodes,
      IEnumerable<DagEdge<NetworkNodeId>> edges);

  public IReadOnlyList<NetworkNodeId> Nodes { get; }
  public IReadOnlyList<DagEdge<NetworkNodeId>> Edges { get; }
}

public abstract record NetworkAnchor
{
  public sealed record OnLogicalEdge(
      LogicalEndpointRef From,
      LogicalEndpointRef To) : NetworkAnchor;

  public sealed record BeforeLogicalStart : NetworkAnchor;

  public sealed record AfterLogicalEnd : NetworkAnchor;
}

public sealed record NetworkPlacement(
    NetworkNodeId Node,
    NetworkAnchor Anchor);

public abstract record SegmentNodeRef
{
  public sealed record Logical(LogicalNodeId Id) : SegmentNodeRef;
  public sealed record Network(NetworkNodeId Id) : SegmentNodeRef;
  public sealed record Boundary(LogicalBoundaryKind Kind) : SegmentNodeRef;
}

public enum LogicalBoundaryKind { Start, End }

public sealed class SegmentDag
{
  public IReadOnlyList<SegmentNodeRef> Nodes { get; }
  public IReadOnlyList<DagEdge<SegmentNodeRef>> Edges { get; }
  public string GraphHash { get; }
}

public abstract record SegmentCompilationResult
{
  public sealed record Success(SegmentDag Dag) : SegmentCompilationResult;
  public sealed record Rejected : SegmentCompilationResult
  {
    public IReadOnlyList<SegmentCompileDiagnostic> Diagnostics { get; }
    public static Rejected Create(IEnumerable<SegmentCompileDiagnostic> diagnostics);
  }
}

public static class SegmentDagCompiler
{
  public static SegmentCompilationResult Compile(
      LogicalUpdateDag logical,
      NetworkDag network,
      IEnumerable<NetworkPlacement> placements);
}
```

唯一的依赖边写法是 `From→To`，意为 `From` 必须先于 `To`。不同时提供方向相反、容易读错的 `Before`、`After`、`DependsOn` 变体。

`LogicalUpdateDag.Create` 与 `NetworkDag.Create` 防御性复制输入并公开只读集合；`Compile` 也会复制其绑定输入。源图工厂只封装声明，不把语义校验错误改成异常。传入 `Compile` 的 `NetworkDag` 是本次编译的确切网络节点集合，因此其中每个网络节点都必须恰有一个 placement。动态选择若存在，必须形成显式的所选 DAG 或节点闭合的执行子计划；选择在编译前还是编译后仍属 B0 待决项，不能靠缺少 placement 暗中停用节点。

`SegmentDag` 以带判别类型的 `SegmentNodeRef` 区分逻辑节点、网络节点和虚拟边界；其不可变 `Nodes` / `Edges` 是执行器读取的完整偏序，节点不携带实现对象。`Compile` 返回封闭的 `SegmentCompilationResult`：成功时只有 `Success(Dag)`，输入图无效或合并成环时返回 `Rejected` 和聚合诊断，不附带可执行 DAG。`Rejected.Create` 防御性复制非空诊断；每条诊断以封闭码标识类别，并携带相关类型化节点、边和锚点。预期的声明错误走结果值；编译器自身不变量破坏才属于异常。

### 3.2 为什么 placement 独立于网络节点声明

把锚点直接嵌入网络节点声明，常见用法会短一些，但会耦合网络拓扑和逻辑位置，降低拓扑复用以及绑定关系的独立审查能力。

把整张网络子图作为一个整体挂在逻辑边上，也无法直接表达网络节点分别处在不同逻辑边的常见情况。推荐模型因此采用独立的逐节点 `NetworkPlacement`；本次编译图中的每个网络节点恰好一个位置。若未来证明“整组网络子图共用一个锚点”是主要模式，可增加有验证规则的便捷构造，不改变编译语义。

逻辑边以带类型端点对 `(From, To)` 引用。绑定必须引用源逻辑 DAG 中真实存在的直接边，或由 `Start`/`End` 规则生成的真实边；不能引用某条传递路径或由节点注册序号推测出来的边。`OnLogicalEdge(Start, A)` 仅表示位于逻辑入口 `A` 之前，不会自动约束其他入口。

## 4. 位置绑定与编译语义

### 4.1 绑定到逻辑边

把网络节点 `R` 绑定到逻辑边 `A→B`，编译器加入：

```text
A → R
R → B
```

这只约束 `R` 在 `A` 之后、`B` 之前。它不规定 `R` 与其他绑定在同一边的网络节点之间的顺序。

若 `R1`、`R2` 都绑定到 `A→B` 且网络 DAG 中没有两者之间的依赖，合并图包含：

```text
A → R1 → B
A → R2 → B
```

`R1`、`R2` 之间没有路径关系，因此属于可并行候选。绑定列表顺序、节点注册顺序、字典枚举顺序均不得补出 `R1→R2` 或 `R2→R1`。

### 4.2 网络 DAG 显式依赖

网络 DAG 的边表示网络执行单元之间的依赖；编译时原样并入段图，不因节点是否绑定到相同逻辑边而改变边的方向。

```text
逻辑 DAG： A → B → C
网络 DAG： R1 → R2
绑定：    R1 在 A→B，R2 在 B→C
```

编译后的必要路径是：

```text
A → R1 → B → R2 → C
```

如果 `R1`、`R2` 都绑定在 `A→B`，同一网络依赖会产生：

```text
A → R1 → R2 → B
```

所以，“两个网络节点都绑定某条逻辑边”本身不串行化；“网络 DAG 声明二者依赖”才串行化。网络 DAG 边所产生的关系属于编译后段图的偏序。

网络 DAG 不含隐式的全局 `Start` / `End` 节点，也不推导全局前置/后置操作；节点的入口/出口只由网络 DAG 自身的入边/出边确定。若需要网络侧准备或收尾工作，必须将其声明为网络节点，并用网络边连接到相应入口/出口。节点被称为 `Receive`、`Forward` 或 `Send` 也不会自动建立阶段顺序；每个节点相对逻辑更新的位置仍由自己的 `NetworkPlacement` 决定。

### 4.3 全局开始与结束绑定

`BeforeLogicalStart(R)` 把 `R` 放在所有逻辑入口之前；`AfterLogicalEnd(R)` 把 `R` 放在所有逻辑出口之后。其语义为：

```text
BeforeLogicalStart(R): Start → R → 每个逻辑入口节点
AfterLogicalEnd(R):    每个逻辑出口节点 → R → End
```

多个网络节点绑定到同一边界仍不互相排序，除非网络 DAG 显式声明依赖。局部 `Start→A` 锚点与 `BeforeLogicalStart` 不同：前者只约束入口 `A`，后者约束所有逻辑入口。相应地，局部 `A→End` 只约束 `A` 这个出口；`AfterLogicalEnd` 才约束全部出口。若全局开始前的网络节点依赖于逻辑更新输出，编译会形成环并拒绝；若它实际只需在某个逻辑消费者前运行，应绑定到相应逻辑边，而不是使用全局开始锚点。

### 4.4 编译出的图

```text
SegmentDag.Nodes = LogicalUpdateDag 节点 ∪ NetworkDag 节点 ∪ 虚拟边界节点
SegmentDag.Edges = 逻辑边 ∪ 网络边 ∪ 边界边 ∪ placement 约束边
```

虚拟 `Start`、`End` 留在图/诊断模型中，但没有运行时实现，不交给执行器调用。执行器准备阶段必须对 `SegmentDag` 中每个非边界节点提供且只提供一个实现；缺失或额外绑定拒绝生成可运行计划。这项校验属于实现绑定，不属于纯图编译。

## 5. 编译流程与规则

编译是纯计划构造，不读取 World、不调用系统、不发送网络消息：

1. 校验两张源图的 ID 唯一性、边端点、重复边、自环和源图环路。
2. 创建逻辑 `Start`、`End`，将 `Start` 连接所有逻辑入口，将所有逻辑出口连接 `End`。
3. 校验 `NetworkDag` 中每个节点恰有一个位置；校验 placement 引用的网络节点和逻辑边/边界有效。
4. 合并逻辑边、网络边和由 placement 生成的约束边。
5. 对合并图执行拓扑/环检测。合并产生的环属于设计冲突，编译不得返回可执行计划。
6. 保留完整的合并节点及边；从依赖偏序派生执行器所需的就绪集、层或其他调度结构。
7. 为源图与 placement 生成 `SegmentDag` 拓扑 hash，并返回成功图或聚合拒绝诊断。

遇到位置与依赖冲突时，应报告冲突路径而不只报“有环”。例如：

```text
NetworkDag: R2 → R1
Placement: R1 在 A→B；R2 在 B→C
冲突路径: B → R2 → R1 → B
结果: 拒绝编译
```

诊断至少包含错误类别及涉及的逻辑/网络节点、边和锚点。不得通过删除显式依赖边、移动用户绑定或以声明顺序打破环来自动修复。
运行时实现覆盖、读写契约和结构屏障可满足性在后续执行器准备阶段验证；它们不能由不含这些输入的 `Compile` 偷做检查。

## 6. 并行与确定性

无路径关系表示模型没有规定先后，并且节点可作为并行候选；它不承诺执行器必须启用并发。当前串行执行器即使为可并行节点选定稳定调用顺序，该次序也只能用于稳定运行或诊断，不得变成业务契约。

如果无依赖节点访问共享的非线程安全资源、以不可交换方式写同一状态，或外部观察要求确定顺序，必须显式增加依赖或提供受验证的串行化/合并机制。读写声明可用于发现风险，但编译器不能用注册次序暗中修补图。

`SegmentDag` 的拓扑 hash 覆盖两张源图的节点与边、所有 placement 及图编译语义版本，并以规范化形式编码这些无序声明集合；仅改变输入列表顺序不改变 hash。执行器若再消费读写、并行安全、结构角色或实现绑定，这些输入及其解释版本进入派生的执行计划身份，而不反向改变源图 hash。任何相关语义输入变化都必须使对应计划身份变化；单纯的稳定拓扑排序破平顺序不得改变源图语义。

若实现映射参与派生执行计划身份，必须使用稳定的适配器身份/版本，不使用 delegate、系统对象或内存地址作为 hash 输入。

## 7. 网络节点的时机与职责

`Receive`、`Forward`、`Send` 是网络处理节点可声明的职责类型，不是自动排序的全局阶段，也不因类型名称自动生成依赖边。

| 职责 | 契约 |
| --- | --- |
| `Receive` | 消费网络模块已解码对象，执行路由、准入和输入适配；不能绕过领域 owner 写权威状态 |
| `Forward` | 基于领域 owner 已提交事实形成权威转发计划和受众；不能将原始客户端输入当作权威广播 |
| `Send` | 将权威输出或控制对象提交给出站队列/传输适配；不回写 ECS 权威状态 |

例如，`Forward` 必须依赖它读取的 owner 提交节点；`Send` 必须依赖对应的 `Forward`。同会话的入站顺序、控制消息相对实时消息的出站顺序，也必须由显式 DAG 依赖或有版本化契约的会话序列规则表达。相互独立的会话/请求可以并行。

`Receive` 可以绑定全局开始前，也可以绑定到具体逻辑更新边，取决于它是否是全局准备工作或特定更新窗口的输入；不能一律推定为全局前置。处于 ECS tick 外的传输泵不在本 `SegmentDag` 中，除非作为明确的执行节点纳入模型。

通信契约及已有时点讨论见[通信设计](../../src/NSSLC.Infrastructure/Network/Design/2026-11-29-nltx-communication-ingress-gateway-contracts.md#12-与调度函数级接口段的绑定)。本文补充其网络节点相对逻辑 DAG 的统一位置关系；不把 `Receive→Forward→Send` 扩大为所有请求都必须经过的隐式全序。

## 8. 执行器契约与结构屏障

职责协作：

```text
组合根维护两张 DAG、placement、节点执行契约和实现映射
                         ↓
图编译器校验两张 DAG 与 placement，生成不可变 SegmentDag
                         ↓
执行器准备阶段用 SegmentDag + 执行契约 + 实现映射校验可运行计划
                         ↓
执行器按依赖偏序调度混合逻辑/网络节点
```

执行器不重新推断业务依赖、不从列表顺序增加边、不创建源图未声明的执行节点。执行器准备阶段可以从拓扑和契约派生就绪层/屏障计划，但不得把派生破平序列写回 `SegmentDag` 的边集。计划替换在 tick 边界完成；一个 tick 内所有节点使用同一计划版本。失败时记录节点身份、计划版本、失败路径/边，原异常或类型化错误按执行器约定向上传递。

如果统一计划仍需 ECS 唯一结构屏障，屏障属于段图编译后的执行约束，而不是额外的业务 DAG。结构写节点必须先于屏障；要求本 tick 看见新实体的读取节点必须后于屏障。图依赖、结构写声明和新实体读取声明不能同时满足时必须编译失败。

本设计不预先断言结构屏障一定可由现有 `EcsSegmentCompiler` 直接生成。保留最大并行度时，屏障如何切开合并偏序需要实现批次确定规则，并通过读写/新实体测试证明；网络节点的加入不能偷偷引入额外播放点。

## 9. 当前代码边界

以下是当前工作区源码事实（2026-12-01 实施后更新）：

已实现：

- `Scheduling/Dag/` 下的 `LogicalUpdateDag`、`NetworkDag`、`NetworkPlacement`、`SegmentDag`、
  `SegmentDagCompiler` 就是本文 §2–§5 的模型与编译器；合图、环诊断、拓扑 hash 全部按本文语义实现。
- `SegmentExecutionPlanner` 从 `SegmentDag` + `SegmentExecutionContract` 派生层、唯一屏障位与计划身份，
  对应本文 §6 与 §8 的执行器准备阶段。屏障位由角色集合推出，策略（`Earliest`/`Latest`）进入计划身份。
- `SegmentGraphExecutor` 按层调用混合节点并在派生位置播一次屏障；实现映射缺失、多余、给边界绑定都会
  启动失败。
- `SegmentPlanProjection` 把派生计划投影成 `EcsSegmentPlan`，是通往当前生产执行器的桥。
- `NSSLC.Server/Registration/SegmentGraphScheduling.cs` + `Program.SelectScheduling` 的 `graph` 模式把
  47 个真实注册编译成段图并与冻结基线逐位对照。

仍是目标、尚未实现：

- **网络 DAG 为空**。没有任何网络处理被声明为独立调度单元。placement 的跨图语义已用通信设计 §11.1 的
  真实时点验证（`Terraria.Scheduling.NetworkPlacement`），并在真实 47 键图上验证混入
  （`Terraria.Server.NetworkMixed`：52 节点 / 152 边 / 9 层，逻辑边方向不变）。缺的是"选哪些通信函数
  成为网络节点"这个决定（§11 第 1 条），不是模型能力。
- **生产执行器仍是 `EcsBarrierExecutor`**，但它跑的是 `SegmentPlanProjection` 从统一计划投影出的段计划，
  且投影已验证无损（`Terraria.Server.BridgeFidelity`：48 步调用序、屏障位、失败归因逐项相同）。
  `SegmentGraphExecutor` 直接消费 `SegmentExecutionPlan`，用于混合逻辑/网络节点；当前生产图没有网络
  节点，两者等价。替换执行器类因此是可选取舍，不是功能缺口。
- **`EcsSegmentCompiler` 与 `DagLayering` 仍在**，是旧路径；两者与新规划器并存，新旧计划不得同时执行同一
  写入节点。删除留待独立决定（计划的旧路径退出建议是"现在一项都不删"）。
- ~~动态计划未与统一图对齐~~ **已定案为不在本设计范围**（§11 第 5 条）：本设计只规定 `Compile` 输入的
  网络节点集合就是本次编译的确切集合；动态选择若要做，必须形成节点闭合的执行子计划，不能靠缺 placement
  暗中停用。`DynamicPlan` / `CollaborationGraph` 与本设计的图不共享排序职责。
- **结构屏障切分只有单屏障一种策略**，跨屏障并行（§8 末段）明确不做：唯一屏障位由角色集合推出，
  `Earliest`/`Latest` 只决定在合法区间内选哪个位置。

迁移前应再检查代码与相关文档的最新状态，尤其当前工作树中上述文件已有用户修改。

## 10. API 方案比较与决策

| 方案 | 优点 | 主要代价 | 结论 |
| --- | --- | --- | --- |
| 节点内嵌逻辑边锚点 | 单点声明紧凑 | 耦合网络拓扑和逻辑位置，复用、批量校验和改绑不清晰 | 不作为核心模型；可提供语法糖 |
| 整张网络子图绑定到一个逻辑边 | 同边网络工作声明少 | 无法自然表达不同网络节点位于不同逻辑边 | 不采用 |
| 独立逐节点 `NetworkPlacement` | 源 DAG 各自负责拓扑；绑定单独检查；支持网络节点跨多个逻辑边 | 多一份关系清单，需要校验全覆盖 | 采用 |

## 11. 验收场景与待决事项

编译器实现至少覆盖：

1. 两个无依赖网络节点绑定同一逻辑边：没有彼此方向路径，处于同一并行候选层。
2. 同一绑定边上声明 `R1→R2`：合并图包含该依赖，`R2` 不早于 `R1`。
3. `A→B→C`、`R1→R2`，且分别绑定 `A→B`、`B→C`：结果满足 `A→R1→B→R2→C`。
4. 网络边与 placement 冲突：因合并成环而拒绝，诊断显示环及其来源约束。
5. 全局开始前/结束后绑定：分别约束所有逻辑入口/出口。
6. 多入口/多出口图：`Start→A` / `A→End` 局部边绑定不被错误解释为全局边界绑定；全局前置/后置分别约束所有入口/出口。
7. 缺失、重复、未知或指向非直接逻辑边的 placement：拒绝。
8. 可执行节点与实现映射不完全一一对应：拒绝启动或计划替换。
9. 任意无路径节点的调用先后改变，不影响图合法性或业务结果契约。
10. 单一结构屏障约束与统一段 DAG 的边关系冲突：拒绝，不添加第二播放点。

进入实现时仍需在相应批次敲定。以下为 2026-12-01 的定案，每条都附证据：

| 待决项 | 结论 | 依据 |
| --- | --- | --- |
| 网络节点的生产粒度 | **未定，但不阻塞模型**。`NetworkDag` 保持为空：当前没有网络工作被注册成独立调度单元，虚构一个会改变行为。粒度选择（函数 / 系统内独立段 / 其他处理器）属通信域决定 | placement 的跨图语义已用通信设计 §11.1 的真实时点验证（`Terraria.Scheduling.NetworkPlacement`），并在真实 47 键图上验证混入（`Terraria.Server.NetworkMixed`）。缺的是"选哪些函数"，不是"能不能表达" |
| 串行执行器如何遍历同一就绪集 | **已定案**：层内按 `SegmentDag.Nodes` 的编译顺序（即声明序）破平，该顺序是 `SegmentExecutionPlan.ExecutionOrder` 的派生值，不写入 `SegmentDag.Edges`，不进图 hash | `Terraria.Scheduling.Determinism` 穷举 6 节点图全部 720 种声明排列：边集、图 hash、计划身份三者完全一致，执行序出现 12 种不同结果 |
| 并行安全与资源冲突的表达 | **维持当前范围**：`SegmentExecutionContract` 只有结构写者与新实体读者两个角色，不引入并行安全字段 | 当前执行器是串行的（`Terraria.Server.SchedulingBenchmark`：2 µs/tick），并行安全在真的并发之前无法验证；加字段只会造出没有消费者的声明 |
| 结构屏障的切分算法与跨屏障并行 | **已定案为单屏障**：屏障位由角色集合推出（`Earliest` / `Latest` 策略，默认 `Latest`），两条角色矛盾即拒绝，不新增播放点。跨屏障并行**明确不做** | `Terraria.Scheduling.BarrierConflict` 验证矛盾即拒绝且不返回可执行计划；真实 47 键图上合法区间实测为单点 4..4 |
| 动态计划与网络节点启停 | **本批不做**：`Compile` 的 `NetworkDag` 是本次编译的确切节点集合，每个节点必须恰有一个 placement，不能靠缺 placement 暗中停用。动态选择若要做，必须形成节点闭合的执行子计划 | `MissingPlacement` / `DuplicatePlacement` 两个封闭码；`Terraria.Scheduling.CompileSteps` 逐步核对 |

这些事项必须在相应执行批次中以 API 和测试关闭，不得以实现方便为由默默塞入隐式全序。

### 11.1 本批的采纳状态（2026-12-01）

编译器、规划器、执行器与生产桥接均已实现并验证；生产仍在跑冻结段表。原因不是技术风险，而是变更节奏：

| 判据 | 结果 |
| --- | --- |
| 图计划遵守全部声明边 | 成立（50/50，两套执行器都是 0 违反） |
| 结构写者全在屏障前、新实体读者全在屏障后 | 成立（8 写者 / 4 读者） |
| 3 个战斗结算键的屏障侧 | 影响面实测为零到一类无害场景（两个丢弃结果、第三个在源销毁时干净退出） |
| 调度开销 | 1 626 ns/tick，占 60 Hz 预算 0.010% |
| 真实世界双跑 | 8400×2400 世界，两种模式均无 ERROR、无未知结算 |

`NSSLC_ECS_SCHEDULING=graph` 会编译并对照冻结表；只有逐位一致才自动采纳。`NSSLC_ECS_SCHEDULING_FORCE_ADOPT=1`
是取证用的诊断开关，会打警告。

### 11.2 屏障策略（2026-12-01 补充）

唯一屏障位有两条硬约束：结构写者严格在它之前，新实体读者在它之后。当最后一个写者与第一个读者之间
存在空隙时，两者之间的每一层都是合法位置。本批把这段空隙显式化为 `SegmentBarrierPolicy`：

| 策略 | 语义 | 用途 |
| --- | --- | --- |
| `Earliest` | 播放在最后一个写者之后立刻发生 | 让尽可能多的节点看见本 tick 新建的实体 |
| `Latest` | 播放在第一个新实体读者之前发生（默认） | 替换计划时改变尽可能少的可观察时机 |

策略是执行器契约的一部分：它进入 `SegmentExecutionPlan.PlanIdentity`，不进入 `SegmentDag.GraphHash`。
因此换策略不会让同一张图获得第二个身份，但会让同一张图的执行计划获得第二个身份。

真实 47 键生产图上，合法区间实测为**单点 4..4**（7 个写者最大层 3，4 个读者最小层 4），
两条策略给出同一个屏障位——策略只在区间有宽度时才有区别。
### 11.3 生产逻辑图从哪来（2026-12-01 补充）

本文把 `LogicalUpdateDag` 当作声明输入，没有规定它怎么产生。生产里它由
`EcsServerRegistrationOrder.DataFlow` 推导：每个节点的 `Writes` 与每个读者的 `Reads` 相交即得一条
`writer → reader` 边，再补上"结构写者 → 新实体读者"那一批。这与 `EcsSegmentCompiler` 走的旧路径
**共用同一份声明确认**，所以两条路径不是在推理不同的东西。

这份声明有一个必须写清的前提，本批为此真的改过一次表：

**`Reads` 只装"本 tick 内由更早节点刚写、我必须读到新值"的组件。跨 tick 读旧值不属于这里。**

首批实现时发现冻结段表"违反"7 条推导出来的边。逐条核对代码后确认是声明写多了，不是顺序写错——
这 7 对的消费方在语义上就是读上一 tick 的结果：

| 对 | 共享组件 | 为什么消费方必须先跑 |
| --- | --- | --- |
| `PlayerItemUse` → `ItemUseEmission` | `PlayerItemUseFactQueueComponent` | 排空在 Preparation、入队在 Simulation，队列无 tick 过滤 |
| `AttributeTick` → `LifeAttributeSynchronization` | `AttributeSetComponent` | 容量同步在段首，修饰器时限推进在其后 |
| `BuffTick` → `LifeAttributeSynchronization` | `AttributeSetComponent` | Buff 贡献下一 tick 才被容量同步看到 |
| `BuffTick` → `BuffApply` | `AttributeSetComponent` | 准入读属性集，Buff 推进在其后 |
| `SpatialSimulation` → `PhysicsContactCapture` | `LocationComponent`、`VelocityComponent` | 接触捕获在段前段，位置求解在段末 |
| `SpatialSimulation` → `PhysicsTileResponse` | `TileContactQueueComponent` | `BeginCapture` 清空队列，排空的是上一 tick 的捕获 |
| `CombatLifeRestore` → `CombatPlayerDeathRespawn` | `LifeComponent` | 复活回血必须在死亡结算之后 |

这 7 条同 tick 声明已从 `DataFlow` 删除并逐条留注释。删掉之后分层从 11 层降到 7 层、声明边从 96 条
降到 50 条，7 对全部恢复"消费者先跑"，屏障位落到与冻结表一致的 3。

**教训**：一张图能推导出边，不代表每条推导出来的边都该存在。声明写多会凭空造出依赖，把本该跨 tick
的关系压成同 tick，而且完全不报错——只有"边与已知执行序矛盾"这件事把它暴露出来。

### 11.4 结构写者与屏障的耦合（2026-12-01 补充）

同一轮还发现一处同类问题：`CommunicationSessionCommit` 经 `CommitPendingClosures(commands)` 往命令缓冲
写 `Destroy`，是结构写者，但注册上没有 `structurallyWrites: true`。

它在冻结段表里侥幸正确——Commit 段整体排在屏障之前。但任何把它放到屏障之后的计划都会让销毁永不播放：
会话关闭后实体泄漏，**且不抛任何异常**。

补上申报后屏障位从层 4 移到层 5，它也回到屏障之前。这说明结构写者清单和屏障位是一对耦合声明：
漏报一个写者，屏障就可能落在它之后，而后果是静默的。清单仍然是手写的，这是已知技术债。
