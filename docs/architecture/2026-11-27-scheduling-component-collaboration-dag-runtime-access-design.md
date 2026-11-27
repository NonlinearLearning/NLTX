# Scheduling 组件协作子 DAG 与运行时读写端口设计

| 项目 | 值 |
| --- | --- |
| 文档 ID | `ARCH-2026-11-27-SCHEDULING-COMPONENT-COLLABORATION-DAG-RUNTIME-ACCESS` |
| 状态 | `implemented` |
| 日期 | 2026-11-27 |
| 关联 CR | [CR-2026-11-27 组件复合数据与意图融合](../cr/CR-2026-11-27-component-data-transfer-boundary.md) |
| 执行计划 | [运行时读写端口与 Movement 单一 owner 执行计划](../plans/2026-11-27-scheduling-runtime-access-movement-owner-execution-plan.md) |
| 适用范围 | Scheduling、组件协作、动态系统激活、运行时组件访问、Movement owner |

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
| `NpcBehaviorStateComponent` | AI runtime/行为反馈的候选状态 | 另立删除计划，不由本设计自动删除 |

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
