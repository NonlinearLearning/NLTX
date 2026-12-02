# Scheduling 组件协作子 DAG 与运行时读写端口设计

| 项目 | 值 |
| --- | --- |
| 文档 ID | `ARCH-2026-11-27-SCHEDULING-COMPONENT-COLLABORATION-DAG-RUNTIME-ACCESS` |
| 状态 | 组件协作与运行时读写端口已实现（`implemented`）。第 15 节通信接口段已完成原型验证，待接入生产执行计划 |
| 日期 | 2026-11-27 |
| 关联 CR | [CR-2026-11-27 组件复合数据与意图融合](../cr/CR-2026-11-27-component-data-transfer-boundary.md) |
| 执行计划 | [运行时读写端口与 Movement 单一 owner 执行计划](../plans/2026-11-27-scheduling-runtime-access-movement-owner-execution-plan.md) |
| 适用范围 | Scheduling、组件协作、动态系统激活、运行时组件访问、Movement owner、通信接口段 |
| 设计扩展 | 2026-11-30 通信 `Receive` / `Forward` / `Send` 函数级执行计划与三种调度模型的时机对照 |

## 1. 设计目标

当前系统把组件类型、系统注册、读写声明、执行顺序和运行时写权限分别维护。这样会产生几类
不稳定关系：系统声明与真实访问脱节；动态启用时只启用半条链；同一组件出现多个隐式写者；
删除组件后留下孤儿节点、边或测试；运行时只能依赖 `World.Get<T>` 和约定顺序判断谁最后写入。

本设计把以下对象收进同一个模型：

```text
ComponentCatalog
  → CollaborationGroupCatalog
  → StaticDAG
  → DynamicDAG
  → RuntimeAccessFrame
  → typed Read / Write ports
```

设计目标是：

- 每个组件有稳定身份；
- 组件、节点、边和 owner 通过协作子 DAG 绑定；
- 静态 DAG 是所有已注册协作组的闭合并集；
- 动态 DAG 只能由完整协作组选择形成；
- 运行时访问权限从当前动态 DAG 派生；
- Movement 只有一个逻辑写 owner；
- 多个 Movement 生产者按确定性优先级裁决；
- 结构变更仍由结构命令负责；运行时 Read/Write 只访问已有值组件。

本设计不把组件索引当作执行顺序，也不把 Scheduling 的运行时访问端口当作新的实体模型。

## 2. 术语和身份

四种身份必须分开：

| 身份 | 含义 | 是否表示执行顺序 |
| --- | --- | --- |
| `ComponentId` | 一个组件语义/存储槽的稳定身份 | 否 |
| `NodeId` | 一个系统或运行时处理节点的稳定身份 | 否；顺序由边和计划决定 |
| `CollaborationGroupId` | 一个原子协作子 DAG 的稳定身份 | 否 |
| `PlanVersion` / `GraphHash` | 一份静态或动态计划的身份 | 否；用于绑定、诊断和缓存 |

`ComponentId` 不等于 Arch 的运行时 `ComponentType`，也不等于实体 ID。Arch 的运行时类型由
当前 World 建立映射；`ComponentId` 是仓库协作模型的稳定身份。

组件身份采用 append-only 规则：

- 新组件只追加新身份；
- 删除组件后保留 tombstone，不复用旧 ID；
- 组件语义发生破坏性变化时分配新版本或新身份；
- ComponentId 不能按文件顺序、枚举顺序或当前加载顺序生成；
- 如果 ComponentId 不进入存档、网络或回放，必须明确标记为进程内身份；如果进入这些载体，必须治理版本和未知值。

同一个组件可以被多个协作组引用，但只能在 `ComponentCatalog` 中登记一次：

```text
MovementIntent
  ├─ PlayerMovementGroup
  ├─ NpcMovementGroup
  ├─ ProjectileMovementGroup
  └─ CombatExternalForceGroup
```

四个组引用同一个 `ComponentId.MovementIntent`，不能为同一语义分配四个索引。

## 3. 组件目录

组件目录是协作图的基础目录，不代表所有实体都挂载该组件：

```csharp
public sealed record ComponentDescriptor(
    ComponentId Id,
    Type RuntimeType,
    string Name,
    int SchemaVersion,
    ComponentStorageKind Storage,
    ComponentOwner Owner,
    bool IsTombstone);
```

目录需要回答：

- 组件的稳定身份是什么；
- 运行时 C# 类型是什么；
- 组件由哪个 owner 负责最终写入；
- 组件是实体值、世界值、请求值还是结果值；
- 组件是否可以被运行时访问端口读取/写入；
- 组件删除后如何保留历史解释能力。

“组件进入目录”和“组件装配到实体”是两件事：

```text
ComponentCatalog registration
  = 声明组件身份和访问契约

Entity composition
  = 决定某个实体是否实际拥有该组件
```

运行时访问 `Read/Write` 不负责 Add/Remove 组件。结构变更继续由 `EcsServerCommandBuffer` 处理。

## 4. 协作子 DAG

协作子 DAG 是一个原子协作单元。它不是一个普通的节点集合，而是组件、节点、边、访问权限和
owner 的完整 manifest：

```csharp
public sealed record CollaborationGroupManifest(
    CollaborationGroupId Id,
    int Version,
    IReadOnlyList<ComponentId> Components,
    IReadOnlyList<NodeId> Nodes,
    IReadOnlyList<DagEdge<NodeId>> Edges,
    IReadOnlyList<CollaborationGroupId> Dependencies,
    IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> FreshReads,
    IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> ProducedWrites,
    IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> RuntimeReads,
    IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> RuntimeWrites);
```

协作组至少必须满足：

- 所有组件 ID 已存在于 `ComponentCatalog`；
- 所有节点 ID 在当前组内唯一；
- 每条边的两个端点属于当前组或明确声明的依赖组；
- 组内边不能成环；
- `FreshReads/ProducedWrites` 中的组件必须属于当前组的组件集合；
- `RuntimeReads/RuntimeWrites` 中的组件必须属于当前组的访问集合；
- 每个写组件都有唯一 owner，或显式声明一个 owner 内的裁决策略；
- 组的依赖闭包可以完整解析；
- 组的版本和 manifest hash 可用于启动诊断和缓存失效。

协作组是原子激活单元。运行时不能只激活组内部分节点或边：

```text
允许：Activate(GroupA)
禁止：Activate(GroupA.Node1, GroupA.Node2)
禁止：Activate(GroupA.Edge1)
```

如果一个功能确实需要分阶段激活，应把它拆成多个有明确接口的协作组，而不是在运行时切割一个组。

## 5. 静态 DAG

静态 DAG 是所有已注册协作组及其依赖闭包的合并结果：

```text
StaticDAG.Nodes = Union(all registered group nodes)
StaticDAG.Edges = Union(all registered group edges)
StaticDAG.Components = Union(all referenced ComponentIds)
```

编译静态 DAG 时必须检查：

- 节点身份冲突；
- 重复或反向冲突边；
- 未注册组件；
- 未注册节点；
- 环；
- 读写组件不存在；
- 多 owner 写同一组件；
- 组依赖无法闭包；
- 运行时访问声明与组件 owner 不一致；
- 组之间的跨组边没有被两侧同时声明。

静态 DAG 的 hash 应覆盖：

```text
ComponentId + ComponentVersion
NodeId
GroupId + GroupVersion
Edges
FreshReads / ProducedWrites
RuntimeReads / RuntimeWrites
Owner / ArbitrationPolicy
```

静态 DAG 一旦进入运行时，不能在 tick 中途修改。修改 manifest 后必须重新编译、重新生成 hash，
并在新的 tick 边界替换计划。

## 6. 动态 DAG

动态 DAG 只能由完整协作组选择形成：

```text
SelectedGroups ⊆ RegisteredGroups
DynamicDAG = Union(SelectedGroups + dependency closure)
```

动态 DAG 必须满足“组闭合”：

- 选择组的所有依赖组都自动加入或被明确拒绝；
- 运行时不能产生静态 DAG 没有的节点；
- 运行时不能产生静态 DAG 没有的边；
- 每条激活边的两个端点都已激活；
- 每个激活节点的运行时访问集合都已绑定；
- 每个激活写组件都有 owner；
- 激活和停用只在 tick 边界切换；
- 当前 tick 使用一份不可变 `DynamicPlan` 和一个 `RuntimeAccessFrame`；
- 旧计划的访问端口在计划切换后立即失效。

动态选择不能通过实体遍历、组件存在性或系统文件顺序隐式完成。启用条件属于组 manifest 或
组合根配置，必须能在启动日志中打印：

```text
planVersion
graphHash
activeGroups
dependencyClosure
barrierPosition
```

## 7. Scheduling 读写声明与运行时访问

当前 `EcsServerSystemRegistration.Reads/Writes` 的语义保持不变：

```text
Reads  = 要求同 tick 更早节点刚写出的值
Writes = 为同 tick 更晚节点产出的值
```

运行时访问权限新增独立声明：

```csharp
public IReadOnlyList<ComponentId> RuntimeReads { get; }
public IReadOnlyList<ComponentId> RuntimeWrites { get; }
```

不能把所有 `RuntimeReads` 都复制进 DAG `Reads`。例如 NPC Movement 读取当前 Velocity，通常容忍
上一 tick 的值，因此它需要 RuntimeRead，但不一定需要同 tick FreshRead。

每个 tick 创建一个访问帧：

```csharp
public interface IEcsRuntimeAccess
{
  T Read<T>(ArchEntity entity) where T : unmanaged;

  bool TryRead<T>(ArchEntity entity, out T value) where T : unmanaged;

  void Write<T>(ArchEntity entity, in T value) where T : unmanaged;
}
```

访问帧绑定：

```text
World
Tick
PlanVersion
GraphHash
NodeId
GroupId
RuntimeReads
RuntimeWrites
AccessSequence
```

运行时必须检查：

- 系统是否声明了该组件的 RuntimeRead/RuntimeWrite；
- Entity 是否属于当前 World 且仍然存活；
- 组件是否实际装配；
- 访问是否发生在当前 tick 和当前计划；
- 写入是否违反组件 owner；
- 结构变更是否错误地经过值访问端口。

权限错误属于系统缺陷，抛带有 NodeId、GroupId、ComponentId、Entity 和 Tick 的诊断异常。实体无效、
组件缺失、过期 tick 等业务/运行时拒绝返回类型化结果。

## 8. Movement 单一 owner 与运行时读写

MovementAccess 是 `MovementIntent` 的唯一逻辑写 owner：

```text
Player / NPC / Projectile / Combat effect
        ↓ IMovementAccess.Write
MovementAccess arbitration
        ↓
MovementIntent
        ↓
SpatialSimulationCoordinatorSystem
```

MovementAccess 不是一个可以被多个系统保存的可变服务。它是当前 `RuntimeAccessFrame` 绑定到
Movement 组的类型化端口。

```csharp
public interface IMovementAccess
{
  MovementIntent Read(ArchEntity entity);

  bool TryRead(ArchEntity entity, out MovementIntent intent);

  MovementWriteResult Write(ArchEntity entity, in MovementIntent intent);
}
```

`Write` 直接进入 Movement owner 的裁决；`MovementIntentRequestQueueComponent` 已删除。
`Read` 读取当前已安装的 `MovementIntent`；它不读取成功位置或速度，后者仍归 Spatial owner。

### 写入裁决

所有写入按同一个可重复键比较：

```text
(Intent.Priority,
 SourceRank(Intent.Source),
 StableNodeOrder,
 AccessSequence)
```

来源等级：

| 来源 | Rank |
| --- | ---: |
| `Input` | 10 |
| `Ai` | 20 |
| `Mount` | 30 |
| `ExternalForce` | 40 |
| `Teleport` | 50 |

显式 `Priority` 优先于来源等级。`StableNodeOrder` 来自静态注册身份，不使用 Dictionary 或 Arch
查询顺序。`AccessSequence` 只作为同一节点同一 tick 多次写入的稳定局部序号；跨节点不能用调用先后
作为隐式裁决。

写结果至少区分：

```csharp
Applied
RejectedByPriority
StaleTick
InvalidEntity
MissingMovementIntent
```

权限未声明、World 不匹配、访问帧失效属于缺陷异常；写入被优先级淘汰属于可处理结果。

## 9. 当前代码到目标模型的映射

| 当前代码 | 目标模型 | 迁移动作 |
| --- | --- | --- |
| `EcsServerRegistration.Reads/Writes` | DAG FreshReads/ProducedWrites | 保留现有语义，不扩大解释 |
| `MovementIntentRequestQueueComponent` | 已删除；裁决状态属于当前 RuntimeAccessFrame | B7 已完成 |
| `MovementIntentRequest` | 已删除；生产者直接传入 `IMovementAccess.Write` | B7 已完成 |
| `MovementIntentRequestSystem` | 已删除；MovementAccess 是唯一逻辑 owner | B7 已完成 |
| `MovementIntent` | Movement owner 当前 tick 值 | 先保留，B2 直接写入；是否最终内化到 Spatial 另立决定 |
| `ProjectileAiMovementSystem` | Projectile 组中的 Movement producer | 改为调用 MovementAccess |
| `NpcMovementIntentSystem` | NPC 组中的 Movement producer | 改为调用 MovementAccess |
| `PlayerInputApply` | Player 组中的 Movement producer | 改为调用 MovementAccess |
| `SpatialSimulationCoordinatorSystem` | Movement read consumer + Location/Velocity owner | 读取最终裁决值，继续写空间结果 |
| `ProjectileBehaviorStateComponent` | 已删除的无消费者心跳状态 | 不恢复 |
| `NpcBehaviorStateComponent` | AI 域唯一读模型：单一 AI 写者，Movement 与网络投影两个读者 | 保留；2026-11-29 审查确认整体删除不成立 → [审查](../reviews/audits/2026-11-29-npc-unclosed-items-review.md) |

## 10. 协作组示例：A → B → C

假设已有组件索引：

```text
ComponentId n     = A
ComponentId n + 1 = B
ComponentId n + 2 = C
```

创建一个协作组时登记：

```text
GroupId: ExampleCollaboration

Components:
  A = ComponentId n
  B = ComponentId n + 1
  C = ComponentId n + 2

Nodes:
  NodeA
  NodeB
  NodeC

Edges:
  NodeA -> NodeB
  NodeB -> NodeC

FreshReads / ProducedWrites:
  NodeA: writes A
  NodeB: reads A, writes B
  NodeC: reads B, writes C

RuntimeReads / RuntimeWrites:
  NodeA: RuntimeWrites A
  NodeB: RuntimeReads A, RuntimeWrites B
  NodeC: RuntimeReads B, RuntimeWrites C
```

如果运行时激活 `ExampleCollaboration`，完整的 A/B/C 组和两条边一起激活。不能只激活 `NodeA`、
`NodeB` 或只激活 `NodeA -> NodeB`。如果 A、B、C 的某个组合需要独立启用，就把它注册成另一个
明确的协作组，而不是切割现有组。

## 11. 生命周期、动态切换和并发

动态 DAG 的切换只能发生在 tick 边界：

```text
Tick N: 使用 DynamicPlan v1 + RuntimeAccessFrame v1
边界：校验并编译 DynamicPlan v2
Tick N+1: 使用 DynamicPlan v2 + RuntimeAccessFrame v2
```

访问帧不能跨 tick 保存。实体的组件 Add/Remove 仍走结构命令，并且必须在下一次合法访问前
完成屏障播放。

当前执行器按段顺序运行；如果未来同一段允许并行执行，MovementAccess 必须提供线程安全裁决或
明确禁止同一实体被同段多个节点写入。不能依赖“当前实现恰好串行”作为一致性规则。

## 12. 验证和删除门禁

实现前需要验证：

- 组件目录 ID 分配、重复注册、tombstone 和版本冲突；
- 协作组内节点/边/组件闭合；
- 静态 DAG 合并和环检测；
- 动态组依赖闭包和非法子集拒绝；
- RuntimeReads/RuntimeWrites 权限拒绝；
- 死实体、缺组件、过期 tick 和旧计划访问；
- Movement 多写者优先级、来源等级、节点顺序和重复写入；
- Read 是否能看到当前 tick 已裁决值；
- 动态计划切换前后访问帧失效；
- Player/NPC/Projectile/Combat 同 tick 行为保持。

删除旧 Movement 请求链前必须满足：

- 全仓生产代码没有 `MovementIntentRequest` 构造和 `MovementIntentRequestQueue.Require`；
- 没有系统直接写 `MovementIntent`；
- 所有 Movement 生产者拥有 RuntimeWrite 声明；
- `MovementIntentRequestSystem` 已从注册表、DataFlow、段计划和测试删除；
- GoldenProbe 和真实服务器启动通过。

## 13. 回滚

迁移按 B0–B4 分批。每批保留上一批可运行组合。若 RuntimeAccess 权限或裁决结果改变行为，恢复
生产者到旧请求队列，但禁止旧队列和新 MovementAccess 同时写入同一实体；否则会产生两个逻辑 owner。

## 14. 决策总结

本设计最终选择：

1. `ComponentId`、`NodeId`、`CollaborationGroupId`、`PlanVersion` 分离；
2. 组件通过协作组引用，不在每个组重复分配身份；
3. 静态 DAG 是所有注册协作组的并集；
4. 动态 DAG 只能通过完整协作组闭包形成；
5. DAG FreshReads/ProducedWrites 与运行时 RuntimeReads/RuntimeWrites 分离；
6. Scheduling 在每个 tick 提供绑定 Node/Group/Plan 的运行时 Read/Write 访问帧；
7. Movement 只有一个逻辑写 owner；
8. Movement 写入使用 Priority、SourceRank、StableNodeOrder、AccessSequence 的确定性裁决；
9. 结构变更和运行时值写入分离；
10. 没有消费者的 Projectile AI 心跳组件直接删除，不为它创建替代组件。

## 15. 通信接口段与函数级执行计划

本节是对系统级 DAG 的通信时机扩展。它不替换 `DagNode`、`DagLayerPlan`、`EcsSegmentPlan` 或唯一结构屏障，
而是在系统节点已经分层之后，把需要独立声明时机的通信函数细化为执行单元。

### 15.1 两层模型

当前生产模型的粒度是系统：

```text
系统节点
  → DAG 层
  → EcsSegmentPlan
  → EcsBarrierExecutor
```

通信扩展增加函数级细化：

```text
系统节点
  → DAG 层
  → 通信接口函数展开
  → 函数级依赖重新分层
  → 通信执行段
  → 唯一结构屏障
```

`Receive`、`Forward` 和 `Send` 是三种通信接口段，不是新的领域阶段枚举：

| 接口段 | 语义 | 允许的权威状态行为 | 时机 |
|---|---|---|---|
| `Receive` | 接收网络模块已经形成的对象，执行路由/准入并生成领域输入 | 只能交给协调 API 或 owner 请求，不能直接把客户端字段写成权威状态 | R0/R1，通常位于 Preparation 或输入提交窗口 |
| `Forward` | 使用 owner 已提交的事实生成转发计划、受众和提交修订 | 只能产生权威转发计划，不能绕过 owner 广播原始输入 | R2 之后，通常位于屏障后 Projection |
| `Send` | 把转发计划或控制对象提交给出站队列/传输适配器 | 不写 ECS 权威状态；socket 写出属于宿主传输层 | `Forward` 之后，R4 可在 ECS tick 外完成 |

系统自己的普通计算仍然属于父节点的实现，不把它伪装成第四种通信接口段。三类接口段只描述通信函数。

### 15.2 函数级描述

协作组 manifest 需要增加稳定的函数描述。图中保存函数身份和契约，不保存闭包、delegate 或运行时对象实例：

```text
CommunicationInterfaceFunction
  FunctionId
  ParentNodeId
  Kind: Receive | Forward | Send
  TimingContract
  FreshReads
  ProducedWrites
  RuntimeReads
  RuntimeWrites
  ParallelSafety
  OrderingClass
```

`FunctionId` 应由父 `NodeId` 和稳定函数键组成，例如 `communication.session.receive`；它不能由方法地址、
反射顺序或文件遍历顺序生成。组合根在执行时把 `FunctionId` 绑定到实现适配器，静态图和动态计划只依赖稳定描述。

函数描述纳入协作组版本和 `GraphHash`。增加、删除、移动函数或修改其读写/时机契约都必须产生新的 manifest 版本，
并在 tick 边界替换动态计划。

### 15.3 从系统 DAG 展开函数 DAG

函数展开不能只把函数附加到段列表；附加列表不会参与依赖计算。编译顺序应为：

```text
系统节点和系统边
  → 校验每个函数的父节点和接口类型
  → 为每个函数建立函数节点
  → 加入同一父节点内的显式函数边
  → 把系统级读写边投影到实际读写函数
  → 加入 Receive / Forward / Send 的时机边
  → 对函数 DAG 重新分层
  → 重新计算结构屏障
  → 生成通信执行段
```

至少需要以下边：

```text
Receive
  → 同一输入的协调/owner 提交函数

owner commit
  → 本 tick 依赖该提交的模拟消费者（包括其他系统的消费者）

owner commit
  → Forward

产生投影所需事实的模拟函数
  → 使用该事实的 Forward

Forward
  → Send

结构写函数
  → 唯一屏障
  → 需要同 tick 新实体的函数
```

系统边不能简单展开成两个系统的所有函数全连接。边应落在产生数据的最后函数和消费数据的第一个函数之间，
否则会无故压缩并行度，或者把一个不相关的发送函数错误地推迟到下一层。

### 15.4 A/B 示例

假设 DAG 层 `A` 有两个可以候选并行的系统 `a`、`b`，它们各自有三个和四个通信接口函数：

```text
Layer A
  a: Receive [w], Forward [e], Send [x]
  b: Receive [c], Forward [r], Send [t, y]
```

这不是七个无序函数。函数级计划至少包含：

```text
a.w → a.e → a.x
b.c → b.r → b.t
b.c → b.y
owner commit → a.e / b.r
a.e → a.x
b.r → b.t / b.y
```

如果 `a` 和 `b` 之间没有共享数据、没有共享会话顺序、没有相同 owner 的冲突写入，
它们的对应函数才可以进入同一并行批次。当前 `EcsDagExecutor` 是逐系统串行执行器；因此在实现并行执行器之前，
这些批次只能作为“可并行候选”记录，不能把层内列表顺序误称为已经并行。

如果 `a.w` 产生的数据被 `b.c` 读取，必须增加 `a.w → b.c`；如果 `a.x` 和 `b.y` 发送到同一会话，
必须使用出站序列建立顺序，不能依赖线程完成先后。

### 15.5 同一层同时存在接收和发送

同一 DAG 层可以同时出现 `Receive` 和 `Send`，但二者不能依靠“同层”表达时机：

- `Send` 只读取上一 tick 已提交事实时，可以与独立来源的 `Receive` 并行；
- `Send` 依赖当前 tick 的 `Receive` 结果时，必须有 `Receive → Send` 边；
- `Forward` 永远不能读取尚未完成 owner 提交的状态；
- 同一会话的接收必须保持 `PacketSequence` 顺序；同一领域的发送必须保持 `CommitVersion`/出站序列顺序；
- 控制握手包不能被 realtime gameplay 输出超前，阶段闸门属于 `Send` 的时机契约。

因此，接口段列表是确定性执行单元的容器，不是隐藏顺序的替代品。没有边的函数只有在读写、会话顺序和副作用都证明独立时才可以并行。

### 15.6 与现有执行器的关系

当前 `EcsSegmentPlan<TKey>` 的元素是系统键，`EcsBarrierExecutor` 也按系统实例调用生命周期和 `Update`。
通信函数级扩展不能直接把普通 delegate 塞进这份计划。建议新增一个函数级执行计划/适配层：

```text
SystemSegmentPlan<ComponentSystemType>
  → InterfaceExecutionPlan<InterfaceFunctionId>
  → InterfaceSliceExecutor
```

兼容迁移期间，系统级计划仍是结构屏障和系统生命周期的权威计划；函数级计划只在通信节点内部细化调用。
当函数级单元需要跨系统读写或影响屏障位置时，必须升级为正式 DAG 节点，并由 `EcsSegmentCompiler` 重新计算段。

`StaticDAG/DynamicPlan` 当前主要承载协作组、组件访问和运行时权限；生产 `EcsSegmentPlan` 仍由组合根的
`BuildDefaultSegments/SelectScheduling` 生成。接口段扩展必须建立这两者之间的明确桥接，不能让动态计划中的函数列表
悄悄改变生产执行顺序。

### 15.7 当前通信代码的映射

| 当前代码 | 接口段角色 | 约束 |
|---|---|---|
| `CommunicationIngressPreparationSystem` / `CommunicationSessionTickSystem` | `Receive` | 保留 cutoff、epoch 和会话内序列；只生成协调输入 |
| `GameCommunicationAdapter` | `Receive` 到 owner 请求的适配 | 不直接生成已提交成功的广播 |
| `ChatNetworkProjectionSystem` / `WorldNetworkProjectionSystem` / `NpcNetworkProjectionSystem` | `Forward` | 只能读取已提交事实并生成受众明确的输出对象 |
| `CommunicationOutboundProjectionSystem` | `Send` 提交段 | 受会话阶段、优先级和出站队列容量约束 |
| `CommunicationOutboundDeliveryPump` / transport | `Send` 的宿主适配 | R4 收据不等于客户端已应用 |

`Forward` 和 `Send` 的输出不能写回领域 owner；否则会形成通信函数反向修改权威状态的环，必须在启动时拒绝。

### 15.8 验证门禁

函数级通信计划在启动或计划替换时至少检查：

- `FunctionId` 唯一，父节点处于当前动态计划；
- 每个函数的接口类型、时机契约和 owner 访问集合一致；
- `Receive` 没有绕过协调 API 的权威写入；
- `Forward` 有明确的 owner 提交前置边和 `CommitVersion` 来源；
- `Send` 有明确的 forward/control 输入、阶段闸门和容量策略；
- 同一会话的接收/发送顺序没有同层冲突；
- 同层候选并行函数的组件、队列、会话和 transport 副作用无冲突；
- 函数级结构写者和新实体读者满足唯一屏障约束；
- 删除或替换函数后，静态/动态计划 hash、运行时访问帧和诊断报告同步变化。

建议增加的稳定诊断类别包括 `UnknownInterfaceFunction`、`InterfaceTimingViolation`、
`CrossLayerFunctionDependency`、`SameSessionOrderConflict` 和 `UnsafeParallelInterface`。

### 15.9 本扩展的决策

1. 三类通信接口段固定为 `Receive`、`Forward`、`Send`；普通系统计算不伪装成通信接口段。
2. 函数级接口使用稳定 `FunctionId` 和 manifest，不把 delegate 或对象实例放入 DAG 计划。
3. 系统 DAG 先分层，再展开函数 DAG；函数依赖必须参与重新分层和屏障计算。
4. `Receive → owner commit → Forward → Send` 是默认因果链，跨 tick 延期必须显式声明。
5. 当前执行器仍按系统串行；同层函数仅标记为并行候选，满足冲突、队列、会话顺序和确定性条件后才能启用并行。
6. 当前唯一结构屏障保留；通信接口段不能通过增加隐式播放点改变 ECS 结构可见性。
7. `StaticDAG/DynamicPlan` 与生产 `EcsSegmentPlan` 必须通过显式桥接连接，不能由接口函数列表旁路改变生产调度。

### 15.10 时机等价与冗余机制退出

第 15.11 节的函数级原型满足参考模型的同 tick 依赖。生产 tick 的系统顺序仍由 `SelectScheduling`
选出的 `EcsSegmentPlan` 决定，`StaticDAG/DynamicPlan` 提供运行时访问元数据。生产时机等价尚待实际包验证。

只有同时满足下面关系，新的函数级计划才与原版时机等价：

```text
原版在 tick T 的输入可见点
  = Receive cutoff(T) 后、所有依赖消费者之前的 owner commit

新计划在 tick T 的输入可见点
  = Receive function(T) → owner commit function
    且 owner commit function 早于同一事实的第一个消费者

原版的权威发送点
  = 状态提交之后

新计划的权威发送点
  = owner commit → Forward → Send
    且 Send 不早于 Forward，不绕过提交结果
```

当前分段路径把包 17、21/39/151、28 的 owner 提交排在相关模拟消费者之后。提交可以发生在 T 的末段，
已经执行的消费者最早到 T+1 才能看到结果。包 27/29 的上行处理待接通，通信 `DataFlow` 须对齐 handler
的实际写入集合，握手控制包先于 realtime 输出也须在同一会话中验证。逐包观察点见[通信时机验收矩阵](../../src/NSSLC.Infrastructure/Network/Design/2026-11-29-nltx-communication-ingress-gateway-contracts.md#117-时机验收矩阵)。

冗余机制的退出边界如下：

| 当前机制 | 退出方式 | 退出前提 |
|---|---|---|
| `EcsSegmentPlan` 的手工四段表 | 由函数级执行计划生成的系统/接口段计划替代 | 所有系统、函数、结构写者和新实体读者已覆盖 |
| segmented/compiled 双路径 | 收敛为一个执行计划入口，移除环境变量选择和 fallback 顺序真源 | 新计划与原版时序及现有验证结果一致 |
| 手工 `DataFlow` 复制表 | 由 manifest/函数级读写描述生成或校验 | 读写覆盖完整，未声明数据边为零 |
| `StaticDAG/DynamicPlan` 与生产执行顺序分离 | 增加显式桥接，使动态计划参与执行计划生成 | 计划版本、访问帧和执行段使用同一 graph hash |
| 通信系统实现 | 保留为 `Receive`/`Forward`/`Send` 的函数适配器 | 不再承担第二套排序或隐式时机 |
| `EcsBarrierExecutor` | 保留唯一结构屏障行为 | 新执行计划仍满足结构写者/新实体读者断言 |

在关闭条件全部通过前，不能删除当前生产调度路径。删除旧机制的顺序必须是：

```text
函数级计划桥接
  → 双跑/差异报告
  → 时机验收和客户端联调
  → 单路径切换
  → 删除旧路径与重复声明
```

双跑时从相同的初始状态分别回放同一批入站对象，比较 owner 提交、首个消费者读值和出站顺序。
对于已知的晚提交路径，以参考时机判定新计划是否修正了差异。退出步骤详见工作区变更草稿
`.agent-workplace/docs/change/2026-11-30-remove-redundant-update-mechanisms.md`。

### 15.11 三种调度模型的时机验证

原型给 A、B、C 三个系统各设五个操作 `Receive → Commit → Simulate → Forward → Send`。
`Commit` 是领域 owner 对本次输入的提交，`Simulate` 是读取状态的领域计算。B 的模拟还读取 A 的状态，
C 的模拟还读取 B 的状态，因此需要跨系统边 `A.Commit → B.Simulate` 和 `B.Commit → C.Simulate`。
独立输出按这些边和各系统内部顺序判定。同会话输出另加已约定的发送顺序 `A.Send → B.Send → C.Send`。

**三系统按调度模型计数。** 每个模型固定阶段块的先后，枚举块内所有函数顺序。表中两种输出条件使用同一批候选。

| 调度模型 | 候选顺序 | 独立输出通过 | 独立输出失败 | 同会话通过 | 同会话失败 |
|---|---:|---:|---:|---:|---:|
| 原版基线 | 7,776 | 7,776 | 0 | 1,296 | 6,480 |
| 当前 ECS 代表路径 | 2,592 | 0 | 2,592 | 0 | 2,592 |
| 函数级接口段方案 | 7,776 | 7,776 | 0 | 1,296 | 6,480 |

- **原版基线与函数级接口段方案**采用相同的阶段块。`Receive(ABC) → Commit(ABC) → Simulate(ABC) → Forward(ABC) → Send(ABC)` 产生 `(3!)⁵ = 7,776` 个顺序。同会话的发送块只有 A、B、C 一种顺序满足约束，前四块仍可排列，故有 `(3!)⁴ = 1,296` 个通过。
- **当前 ECS 代表路径**采用 `Receive(ABC) → Commit(A) → Simulate(ABC) → Commit(BC) → Forward(ABC) → Send(ABC)`，产生 `(3!)⁴ × 2! = 2,592` 个顺序。每一个都把 B、C 自己的提交放在自己的模拟之后，也让 C 在 B 提交之前读取 B。调整块内顺序无法修复这三条依赖。

双系统状态回放中，A、B 初始值均为 0，本 tick 分别收到 10 和 20。
B 在模拟时读取“自身值、A 的值”，原版基线和函数级方案读到 `(20, 10)`，当前 ECS 代表路径读到 `(0, 10)`。
三者在 tick 末都发送了 B 的值 20，仅对比出站值会漏掉这次模拟差异。

**放开阶段块后的合法顺序。** 双系统只使用 A、B 及其依赖。每个合法顺序都保持各系统内部的五步顺序，
因此从全排列或从保留内部顺序的交错开始筛选，得到的合法数相同。

| 系统 | 全排列数 | 保留系统内部顺序的交错数 | 独立输出合法数 | 同会话发送合法数 |
|---|---:|---:|---:|---:|
| A、B | 3,628,800 | 252 | 186 | 105 |
| A、B、C | 1,307,674,368,000 | 756,756 | 383,706 | 81,459 |

双系统逐一检查了 `10!` 个排列。三系统以位掩码动态规划精确计算 `15!` 个排列中的合法数，
再逐一枚举 756,756 个交错进行核对。模型中的 `Send` 只检验函数调用顺序。
生产验收还要观察唯一结构屏障的可见性、同会话的实际写出顺序，以及客户端在下次模拟前应用了哪次提交。

会话 `01a227fb-1686-71e2-851f-20f633c0ab44` 的工作区原型可在仓库根目录复算。

```powershell
python -B .agent-workplace/scripts/prototype-communication-timing.py
python -B .agent-workplace/scripts/prototype-communication-combinatorial.py
python -B .agent-workplace/scripts/prototype-communication-three-system-combinatorial.py
```
