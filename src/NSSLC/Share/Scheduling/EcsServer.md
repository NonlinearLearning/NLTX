# NSSLC ECS 服务器组织者

`Terraria.Entity.EcsServer` 是 NSSLC 的 Arch 运行时组织边界。它持有一组已注册的
`ISystem<EcsServerTickContext>` 及其执行顺序，并按该顺序调用每个系统的
`Initialize`、`BeforeUpdate`、`Update` 和 `AfterUpdate`。

顺序由**段计划**（`EcsSegmentPlan<ComponentSystemType>`）唯一决定，不来自依赖图：

1. **段的先后**由计划给出，位置即次序（计划里没有 `Order` 字段）；
2. **段内部按 `EcsServerSystemRegistration` 的注册声明顺序**执行（D-4：无边的两个键只能有
   这一种确定性兜底）；
3. **屏障位**由 `BarrierAfterSegmentIndex` 给出，不是调用方的第二个入参。

要改段内顺序，就改组合根里 `registrations.Add(...)` 的位置；要改段序或屏障位，就换计划。
服务器不接受"既给段又给排序"的双真源写法：带 `orderByPhase` 的重载已删除。

## 注册与键

注册键只有一种写法：`ComponentSystemType` 枚举成员。没有字符串构造重载，没有无键注册，
也没有 `legacy.{phase}.{index}` 这类合成键——枚举之外的身份不存在。

```csharp
EcsServerSystemRegistration simulation = new(
    ComponentSystemType.SpatialSimulation,
    spatialSimulationCoordinatorSystem,
    reason: "Spatial simulation reads the applied movement intent.",
    reads: [typeof(MovementIntent), typeof(GravityStateComponent)],
    writes: [typeof(LocationComponent), typeof(VelocityComponent)]);
EcsSegmentPlan<ComponentSystemType> plan =
    EcsSegmentPlan<ComponentSystemType>.Create([[simulation.Key]], []);
EcsServer server = EcsServer.Create(world, [simulation], plan);
```

`Reads` / `Writes` **不排序**。它们只供图编译器差分：声明边有没有数据依据、
读写集推出了一条没声明的边吗。排序只由 `DagEdge` 决定。

`OrderedRegistrationKeys` 返回 `IReadOnlyList<ComponentSystemType>`，可用于启动日志和
快照验证；它不是第二套调度入口。

## 退化路径

没有"无计划"的入口。一个没有段计划的 tick 不存在：`EcsServer.Create` 的每个重载都要求
`EcsSegmentPlan`，而计划必须覆盖每个注册恰好一次，否则建服即失败。

## 边界

`EcsServer` 拥有传入的 Arch `World` 引用，但默认不负责销毁它。只有创建时传入
`ownsWorld: true`，服务器释放时才会释放该 World。服务器宿主拥有时钟、Tick 频率、
线程和停止流程；调用 `Update` 时传入本轮的 Tick 与 `deltaTime`。

```text
服务器宿主时钟
    ↓ EcsServer.Update(tick, deltaTime)
段计划（有序段 + 唯一屏障位）
    ↓ EcsBarrierExecutor：前段 → 屏障 → 后段
段内按声明顺序
    ↓
EcsDagExecutor
    ↓
NSSLC 领域系统
    ↓ Arch 查询 / 计算 / 提交
Arch World 组件状态
```

段与屏障的关系不是"阶段名的固定合同"，而是计划里写下的一个下标。生产侧的四段仍然是
收包准备、模拟、提交、投影，但这四件事现在由组合根写成段，而不是由枚举成员序决定。
若一轮 Tick 使用 `EcsServerCommandBuffer`，播放只发生在计划给出的屏障位，且恰好一次；
屏障之后写结构会立即抛 `already been played back`，tick 结束时不再有兜底播放。

## 是否需要系统组织层

Arch 的 `World` 不会自动更新组件。组件只是附着在实体上的状态；`World.Query` 只负责按
组件组合找到实体并执行查询回调，也不会替服务器决定执行频率、系统顺序或提交时机。

因此 NSSLC 的权威服务器需要一个**系统组织层**，但不需要一个把所有规则合并在一起的总
系统。当前的 `EcsServer` 使用领域侧的 `EcsDagExecutor` 作为这一层（它只按序调用，不含排序）：

```text
服务器宿主时钟
    ↓
EcsServer.Update(tick, deltaTime)
    ↓
EcsDagExecutor
    ├─ 属性/效果生命周期系统
    ├─ 重力与移动准备系统
    ├─ AI 感知与意图系统
    ├─ 空间模拟与提交系统
    └─ 战斗、物品和同步系统
```

这里的“系统组织”表示注册、生命周期和阶段顺序，不表示每个组件必须拥有一个系统：

- 有规则、持续状态或明确副作用的组件组合，才需要对应系统读取或写入；
- 只保存数据、由其他系统消费的组件不需要单独的更新系统；
- 背包转移、拾取、放置等请求驱动操作可以在请求提交阶段调用领域 API，不必每个 Tick 扫描；
- 一个系统应拥有清晰的组件读写责任，避免多个系统同时成为同一字段的权威写入者。

如果需要更细的阶段，可以把多个官方 `Group<EcsServerTickContext>` 嵌套注册到外层
`EcsServer`；这仍然是同一个组织入口，不会创建第二套服务器时钟或后台循环。

它不会：

- 创建后台循环或定时器；
- 从 Arch World 自动发现并注册系统；
- 处理网络包、世界文件、存档或客户端表现；
- 把所有领域规则合并成一个系统；
- 替代各领域的提交不变量。

## 生命周期

```csharp
using Arch.Core;
using Terraria.Entity;
using Terraria.Attributes;
using Terraria.Movement;

World world = World.Create();
EcsServer server = new(
    world,
    [new AttributeTickSystem(world), new GravityTickSystem(world)]);

server.Initialize();
server.Update(tick: 0, deltaTime: 1f / 60f);
server.Update(tick: 1, deltaTime: 1f / 60f);
server.Dispose();
```

`Initialize` 只能成功调用一次。`Update` 要求 Tick 非负；首次更新后，后续 Tick 必须每次递增
