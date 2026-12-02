# 顺序依赖 DAG（Scheduling）

> 状态：分段屏障与层级调度已接入生产；声明序回退路径已移除。
> 建立日期：2026-11-26。本目录只承载"顺序依赖"这一件事。
>
> **2026-11-26 回滚说明**：本目录的手写阶段图（`NSSLC.Server/Registration/Dag/`，48 顶点 / 25 边）已按指令删除，`Program.cs` 的 DAG 接线一并摘除。
> **2026-11-26 分段屏障**：阶段枚举已删除，服务器改为按 `EcsSegmentPlan<TKey>`（有序段 + 唯一屏障位）执行，段内按注册声明序；
> `EcsServer.Create` 必须接收计划，没有"无计划"的入口。`EcsBarrierExecutor` 是本目录对 `EcsDagExecutor` 的唯一生产消费者。
> 本 README 第 6、7、9 节描述的是已删除的旧图实现，保留作为历史记录；当前生效的是第 2～5 节（模型与编译算法）、第 8 节（执行器）与第 10 节（段计划与屏障）。
> 接线变更见 [CR-2026-11-26-ecs-dag-executor-move](../../../docs/cr/CR-2026-11-26-ecs-dag-executor-move.md) 与
> [计划-分段屏障与层级调度](../../../docs/plans/2026-11-26-segmented-barrier-and-layering-execution-plan.md)。
>
> **2026-12-01 双 DAG**：本目录新增第二套排序源——逻辑更新 DAG + 网络 DAG + 逐节点 placement 编译成
> `SegmentDag`，再由执行契约派生层与唯一屏障位（第 11 节）。它与第 2～5 节的读写推导图并存但**不是同一条
> 路径**：`DagCompiler`/`DagLayering`/`EcsSegmentCompiler` 仍服务旧的 `segmented`/`compiled` 模式，
> 新路径走 `SegmentDagCompiler` → `SegmentExecutionPlanner` → `SegmentPlanProjection`。
> 两条路径不得同时执行同一写入节点。见
> [CR-2026-12-01-two-dag-segment-compilation](../../../docs/cr/CR-2026-12-01-two-dag-segment-compilation.md)。

## 1. 这一批做什么

把服务器 ECS 现在散在三处的顺序声明收成一套可机检的显式依赖：

| 现有来源 | 位置 | 条数 |
| --- | --- | --- |
| `before:` / `after:` 参数 | 33 个注册构造里 | 22 |
| `.rules` 文本 | `src/NSSLC.Server/Registration/EcsCoordinationRules.rules` | 31 行 |
| 声明锚点生成 | `NpcAiOrdering` / `AiAnchor`（均已于 2026-11-28 删除） | 2 条 |

**本批不引入读写推导。** 读写集只用于产出差分报告，不参与排序。

## 2. 模型

```csharp
// 顶点：身份 + 读什么 + 写什么。没有阶段、没有优先级、没有依赖列表。
public readonly record struct DagNode<TKey>(TKey Key, IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes)
    where TKey : notnull;

// 边：唯一表达顺序的东西。一种方向、一种写法。
public readonly record struct DagEdge<TKey>(TKey From, TKey To)
    where TKey : notnull;
```

两条语义必须钉死：

- `Reads` = **"我要求本图内更早节点刚写的值"**。容忍上一次运行旧值的读**不属于这里**，写进来会要求一条排不出来的边。
- `Writes` = 本节点产出的数据。

**方向不是参数。** 不存在 `Direction` 枚举，也不存在 `DependsOn`/`DependedBy` 两种拼法：
依赖只能由依赖方声明，一条边只有一种写法。

**段不在模型里。** 一次 `Compile` 调用 = 一次分层；分层结果交给段编译器切成段，图不知道段的存在。

## 3. 编译六步

| 步 | 动作 | 产出 |
| --- | --- | --- |
| ① | 建节点索引，声明序即索引序 | `DuplicateNode` |
| ② | 校验声明边（端点存在、非自环、不重复） | `UnknownNode` / `SelfEdge` / `DuplicateEdge` |
| ③ | 由读写集推导"应该有"的边 | — |
| ④ | 差分声明边与推导边 | `DeclaredDataEdge` / `ControlEdge` / `UnorderedDataEdge` |
| ⑤ | 拓扑排序，**只用声明边**，破平用声明索引 | `Cycle` |
| ⑥ | 孤立节点 | `IsolatedNode` |

**破平依据必须是声明索引，不能是 key 的枚举序号。** 枚举成员按域分组，声明顺序按组合根书写顺序，两者不同；用枚举序号破平会改变执行顺序。

## 4. 诊断

| 编码 | Severity | 含义 |
| --- | --- | --- |
| `DuplicateNode` | Error | 同一 key 声明两次，先声明者胜 |
| `UnknownNode` | Error | 边端点不在本次编译的节点集里（跨阶段边也会落到这里） |
| `SelfEdge` | Error | 节点依赖自己 |
| `DuplicateEdge` | Error | 同一有序对声明多次 |
| `Cycle` | Error | 声明边成环 |
| `UnorderedDataEdge` | Warning | 读写集推得出边，但没声明 —— **顺序靠声明索引，是碰巧** |
| `IsolatedNode` | Warning | 节点没有任何声明边，位置完全由声明索引决定 |
| `DeclaredDataEdge` | Info | 声明边有读写依据，后续可改由推导替代 |
| `ControlEdge` | Info | 声明边没有数据依据，是控制依赖 |

`Order` 永远完整：成环时剩余节点按声明序追加到末尾，调用方不需要处理部分结果；是否可信看 `HasErrors`。

## 5. 与 ECS 的边界

**当前状态与原始设计不一致，以本节为准。** 2026-11-26 按指令把 Scheduling 从组件项目移入
Infrastructure 后，通用 DAG 抽象与服务器调度外壳分目录维护：

- `Scheduling/Dag/`：DAG 节点、边、诊断、编译、分层、段计划和通用执行器；
- `Scheduling/` 根目录：`EcsServer`、服务器注册键、屏障契约、Tick Context 和组合入口。

2026-11-26 按指令把 `EcsDagExecutor` 与 `ComponentSystemType` 移入 Infrastructure 后：

| 项 | 状态 |
| --- | --- |
| 引用 `Arch.System` | **有**（执行器需要 `ISystem<TContext>`）——偏离 [ECS 领域层与基础设施六边形架构边界](../../../Context/架构约束/ECS领域与基础设施架构边界.md) §5.1 |
| 引用 `Terraria.Components` 程序集 | **没有**；依赖方向仍是 `Terraria.Components` → 本目录，单向 |
| 承载领域命名空间类型 | `ComponentSystemType` 仍声明在 `Terraria.Share.Entities`（目录与命名空间解耦） |
| 纯算法部分 | `DagNode` / `DagEdge` / `DagSchedule` / `DagDiagnostic` / `DagCompiler` 仍只认识 `System.Type` 与调用方给的 key，不认识组件类型 |

偏离记录见 [CR-2026-11-26-ecs-dag-executor-move](../../../docs/cr/CR-2026-11-26-ecs-dag-executor-move.md)。

原始设计意图（保留）：基础设施可以承载与 ECS 无关的通用算法，归属判据是**依赖**而不是**用途**；
ECS 系统排序的**决策**（阶段划分、破平依据、何时生效）仍属领域与组合根。

**生产调用方现状：`EcsBarrierExecutor` 是 `EcsDagExecutor` 的唯一生产消费者。**
生产 tick 按组合根给出的 `EcsSegmentPlan` 运行；`DagCompiler`、`DagLayering` 和 `EcsSegmentCompiler`
在启动期生成或诊断计划，验证项目复算同一基线。

## 6. 接线位置（2026-11-26 手写；同日删除）

> **本节描述的实现已删除。** 现在没有 `Registration/Dag/`；`EcsServer.Create` 只接收段计划，不接收按阶段的顺序表。保留此节只为记录当时的接线形状。

**图由组合根直接写出来，没有任何东西从注册推导它。**

```
src/NSSLC.Server/Registration/Dag/
  ├── EcsDagPreparation.cs   ┐
  ├── EcsDagSimulation.cs    │ 每个阶段一个文件，各自手写顶点与边
  ├── EcsDagCommit.cs        │
  ├── EcsDagProjection.cs    ┘
  ├── EcsDagDefinition.cs    ← 汇总四个图并编译
  ├── EcsPhaseGraph.cs       ← 一个阶段的顶点与边
  └── EcsDagPlan.cs          ← 编译结果
        │
        ├── EcsDagDefinition.Compile()
        │     └── DagCompiler.Compile(nodes, edges) × 4
        │           └── EcsDagPlan(OrderByPhase, Diagnostics)
        │
        ├── EcsServer.Create(world, registrations, plan.OrderByPhase, rules)   ← 该重载已删除
        │     └── ArrangeSchedule：只校验 plan 覆盖每个注册恰好一次，不推导顺序  ← 已删除
        │
        └── PhaseGroup → EcsDagExecutor.Update                                  ← 现为 SegmentRunner / EcsBarrierExecutor
```

### 顺序只有一个来源

| 曾经 | 现在 |
| --- | --- |
| 注册上的 `before:` / `after:` | **已删除**。`EcsServerSystemRegistration` 只剩 (Phase, Key, System, Reason, Reads, Writes) |
| `EcsCoordinationRules.rules` | **已删除**。25 条规则全部退役：`before` 验的是最终顺序（删边也不会失败，本就不是真探针）、`phase` 由图分组覆盖、`requires-reason` 搬进 `EnsureRequiredReasons` |
| `NpcAiOrdering` 锚点解析 | **已删除**。`AiAnchor`、`AiAnchorBindings` 与 `NpcAiCatalog.EnsureConsistent` 随后于 2026-11-28 一并删除；NPC AI 不再声明任何顺序锚点 |
| `EcsScheduleProjection`（注册→图） | **已删除** |

要改顺序，只改 `Registration/Dag/` 下对应阶段的文件。**注册上已经没有任何可以表达顺序的东西**——这是本轮最重要的结构变化。

文件怎么拆不影响顺序：`EcsDagDefinition.All` 里逐个列出四个 `Build()` 调用，编译顺序由那张表决定，
不由文件名或目录枚举决定。

### 没有图时的退化路径（已随阶段外置删除）

`EcsServer.Create(world, registrations)` 曾经不带图时按**声明顺序**排列（`DeclareInOrder`）。
这条路径在分段屏障批次中删除：现在每个 `EcsServer` 都必须拿到段计划，否则无法确定屏障在哪。

### 跨阶段边

四个阶段各一张图，边从不跨阶段。要表达跨阶段顺序，用阶段边界，不需要写边。
## 7. 历史输出（已失效）

> 以下数字来自已删除的手写图，服务器已不再打印 `[dag]` 诊断。

拿现有 22 条手写边跑一遍，预期：

- `DeclaredDataEdge` **15** 条
- `ControlEdge` **7** 条（其中 2 条是资源依赖，5 条等价于当前声明索引）
- `UnorderedDataEdge` 若干 —— 最典型的是 `spatial.simulation` 写 `TileContactQueue`、
  `combat.projectile.tile-resolution` 读它，但后者排在生产者前面 19 位（跨 tick 读，没有任何声明）

七条控制依赖全部等价于当前声明索引：去掉后执行顺序不变。它们不是"系统需要这个顺序"，
而是"担心以后改顺序"。

---

## 8. 执行器（2026-11-26 补充）

编译出的 `Order` 是一串 key，需要有人把它变成真实调用。执行器已于 2026-11-26 移入本目录：

```
src/NSSLC.Infrastructure/Scheduling/Dag/EcsDagExecutor.cs
```

```csharp
// 顺序由外部算好，执行器只按序调用，不含任何排序逻辑
// 泛型化是为了让本目录不需要引用领域类型：键与 tick 上下文由调用方给定
public sealed class EcsDagExecutor<TKey, TContext>
    where TKey : notnull
{
  public static EcsDagExecutor<TKey, TContext> Create(
      IReadOnlyList<ISystem<TContext>> systemsInOrder,
      IReadOnlyList<TKey> keysInOrder);

  public void Initialize();
  public void BeforeUpdate(in TContext context);
  public void Update(in TContext context);
  public void AfterUpdate(in TContext context);
  public void Dispose();

  public IReadOnlyList<TKey> Keys { get; }
  public TKey? LastFailureKey { get; }
}
```

宿主侧实例化：`EcsDagExecutor<ComponentSystemType, EcsServerTickContext>`（每段一个，由
`EcsBarrierExecutor` 持有；`EcsServer` 只持有那一个执行器）。

`EcsServer` 曾用 `PhaseGroup` 持有它（原先是 Arch 的 `Group<EcsServerTickContext>`），
现在这一层是 `EcsBarrierExecutor`：段数组 + 屏障位 + 三个更新钩子，行为与 `PhaseGroup` 的
段内部分逐项相同，唯一新增的是屏障回调。

`LastFailureKey` 是新增的：某个系统在 48 个系统的 tick 里抛异常时，现在能知道是哪一个。
它不包装异常、不改栈。

### 顺序来源与键类型（2026-11-26 当日闭合）

执行器吃的顺序直接来自 `DagSchedule.Order`，`PhaseGroup` 不再自己排列。键类型也换了：

```
DagNode<ComponentSystemType> / DagEdge<ComponentSystemType>   // 图
DagSchedule<ComponentSystemType>                              // 编译结果
EcsDagExecutor.Create(systems, IReadOnlyList<ComponentSystemType>)
```

注册键只存在于 `Terraria.Share.Entities.ComponentSystemType` 这一个封闭枚举里：没有字符串
构造重载、没有无键注册、没有合成键。`DagNode<TKey>` / `DagEdge<TKey>` 本身仍是泛型，
本目录对"键到底是什么类型"没有任何假设。

---

## 9. 首次真实运行结果（已失效）

> 启动时的 `[dag]` 打印已随接线删除。

启动 `NSSLC.Server` 跑真实世界，输出：

```
[dag] Info  DeclaredDataEdge  'PlayerInputApply -> MovementIntentOwner backed by [MovementIntent]
[dag] Info  DeclaredDataEdge  'NpcMovementIntent -> MovementIntentOwner backed by [MovementIntent]
[dag] Info  DeclaredDataEdge  'GravityTick -> SpatialSimulation         backed by [GravityStateComponent]
[dag] Info  DeclaredDataEdge  'MovementIntentOwner -> SpatialSimulation backed by [MovementIntent]
[dag] data=4 control=21 unordered=0 nodes=48 phases=4
```

| 指标 | 值 | 含义 |
| --- | --- | --- |
| `nodes` | 48 | 四个阶段的注册总数 |
| `data` | 4 | 声明边同时被读写集复现 |
| `control` | 21 | 声明边没有数据依据 |
| `unordered` | 0 | 没有"推得出但没声明"的边 |
| `crossPhase` | 0 | 没有跨阶段边 |
| `orderMatchesLiveSchedule` | True | 图排出的顺序与运行中的调度完全一致 |

**`orderMatchesLiveSchedule=True` 是这一批最重要的数字**：图在只拿到 5 处读写声明的情况下，
排出了与现有 22 条手写边完全相同的顺序。说明推导方向与现有调度自洽。

### 反向验证

临时删掉 `spatial.simulation` 对 `movement.intent.apply` 的 `after` 边：

```
[dag] Warning UnorderedDataEdge  $movement.intent.apply writes $MovementIntent and
       $movement.spatial.simulation reads it, but no edge is declared;
       their order currently comes from declaration index alone
[dag] data=3 control=21 unordered=1 ...
```

**这正是这套机制存在的理由**：删掉一条顺序边，图立刻指出那条顺序原本是有数据依据的，
现在退化成"碰巧"。

### 21 条控制边的清单

已确认其中 7 条等价于当前声明索引（去掉后顺序不变），5 条属于审计判定的"无依据"。
完整清单在启动日志里逐条打印，带 `Reason`。

### 当前边界

- **读写声明只填了 5 / 48 个节点**（`player.input.apply`、`npc.ai.intent`、`movement.gravity.tick`、
  `movement.intent.apply`、`movement.spatial.simulation`），其余 43 个节点两个集合都为空，因此不产生数据边。
- **声明与实现不一致检测不到**。声明了 `Write(X)` 但代码没写，或代码写了没声明，本模块都发现不了。
- **顶点清单与注册清单必须保持一致**。枚举化之后，"图里写了不存在的键"已经是编译错误；
  `ArrangeSchedule` 仍在启动时挡住"注册了但图里没有"和"图里有但没注册"。挡不住的是"某个节点
  的读写集写错了"。
---

## 10. 段计划与屏障（2026-11-26 分段屏障批次）

阶段枚举退役后，"一个 tick 怎么排"只剩两件事：**有序段**和**唯一屏障位**。两者写在同一个
不可变对象里，位置即次序。

```csharp
public sealed class EcsSegmentPlan<TKey>          // 本目录
{
  public static EcsSegmentPlan<TKey> Create(
      IEnumerable<IReadOnlyList<TKey>> beforeBarrier,
      IEnumerable<IReadOnlyList<TKey>> afterBarrier);

  public IReadOnlyList<IReadOnlyList<TKey>> Segments { get; }   // 前段 + 后段，按序
  public int SegmentCount { get; }
  public int BarrierAfterSegmentIndex { get; }                  // == BeforeBarrier.Count
  public IReadOnlyList<string> ValidateCoverage(IReadOnlyCollection<TKey> expectedKeys);
}

public sealed class EcsBarrierExecutor<TKey, TContext>
{
  public static EcsBarrierExecutor<TKey, TContext> Create(
      EcsSegmentPlan<TKey> plan,
      IReadOnlyDictionary<TKey, ISystem<TContext>> systemsByKey);

  public void Update(in TContext context, Action<TContext> barrier);  // 前段 → 屏障一次 → 后段
}
```

四条不变量：

1. **没有 `Order` 字段**。段在列表里的位置就是它的次序；第二个次序字段会与列表本身打架。
2. **屏障位是算出来的，不是传进来的**。`BarrierAfterSegmentIndex` 等于前段数量，因此
   "段在哪分"和"屏障在哪"不可能给出两个互相矛盾的答案（D-2）。
3. **空段被拒绝而不是被丢弃**。写了一个空段，说明写的人想表达一件计划表达不了的事。
4. **覆盖必须正好是全集**。漏一个键、多一个键、同一个键出现在两段，都在建服时失败。

段内顺序仍是注册声明序（D-4）：段只规定段序，段内不再有第二个排序规则。执行器不知道
"结构播放"是什么，只知道某一个位置要调一次回调——这让本目录不认识 `EcsServerCommandBuffer`。

---

## 11. 双 DAG 段图编译（2026-12-01）

第二套排序源。与第 2～10 节的读写推导图**不是同一条路径**：那一套从读写集推边再分层，这一套接受
两张人工声明的源 DAG 加逐节点位置绑定。

```text
LogicalUpdateDag ─┐
NetworkDag ───────┼─ SegmentDagCompiler.Compile → SegmentDag
NetworkPlacement ─┘                                    │
                                                       ↓
          SegmentExecutionPlanner.Plan(SegmentDag, SegmentExecutionContract)
                                                       │
                                                       ↓
                                          SegmentExecutionPlan
                                     （层 + 唯一屏障位 + 计划身份）
                                                       │
                              ┌────────────────────────┴────────────────────┐
                              ↓                                             ↓
                  SegmentGraphExecutor.Update            SegmentPlanProjection.ToSegmentPlan
                  （按层调用 + 屏障一次）                 （投影成 EcsSegmentPlan 给现执行器）
```

| 文件 | 职责 |
| --- | --- |
| `LogicalNodeId` / `NetworkNodeId` | 两类互不混淆的节点身份 |
| `LogicalEndpointRef` | 逻辑边端点：普通节点或保留边界 `Start`/`End` |
| `SegmentNodeRef` | 编译后节点：逻辑、网络或虚拟边界 |
| `LogicalUpdateDag` / `NetworkDag` | 源图声明，拷贝输入，不做校验 |
| `NetworkPlacement` / `NetworkAnchor` | 逐节点位置绑定 |
| `SegmentDagCompiler` | 合图、环诊断（带来源路径）、拓扑 hash |
| `SegmentCompilationResult` / `SegmentCompileDiagnostic` | 封闭结果与封闭码 |
| `SegmentExecutionContract` / `SegmentBarrierPolicy` | 执行角色与屏障策略 |
| `SegmentExecutionPlanner` / `SegmentExecutionPlan` | 层派生、屏障位、计划身份 |
| `SegmentGraphExecutor` | 按层执行混合节点，屏障恰好一次 |
| `SegmentPlanProjection` | 派生计划 → `EcsSegmentPlan` |
| `SegmentDoubleRun` | 新旧计划逐键双跑与分类 |

四条不变量：

1. **同边不隐式串行**。两个网络节点绑同一条逻辑边且网络 DAG 无依赖时，编译产物里它们之间没有边、
   没有路径；绑定列表顺序、声明顺序、字典序都补不出这条边。
2. **冲突是硬错误**。合图成环即拒绝，诊断列出环上每条边及其来源
   （`Logical`/`Boundary`/`Network`/`Placement`），不删边、不移锚点、不按声明序破环。
3. **图 hash 与计划身份分工**。`SegmentDag.GraphHash` 只覆盖两张源图、placement 与编译语义版本，
   重排输入不变；执行契约与屏障策略只进 `SegmentExecutionPlan.PlanIdentity`。
4. **破平不入图**。层内按 `SegmentDag.Nodes` 的编译顺序（声明序）破平，该顺序是派生值，
   不写回边集、不进图 hash。
