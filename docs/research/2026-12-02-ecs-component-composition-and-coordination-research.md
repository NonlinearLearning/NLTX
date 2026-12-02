# ECS 组件声明、子系统组合与协作方式调研

文档 ID：DOC-2026-12-02-ECS-COMPOSITION-COORDINATION-RESEARCH  
逻辑域：research  
产物类型：evidence 与 proposed 设计建议  
状态：官方资料及本项目源码阅读；未实施迁移  
日期：2026-12-02（Asia/Shanghai）  
范围：Flecs、Bevy、Unity Entities、SS14，以及本项目声明与调度入口。

## 1. 结论与术语

本轮的一手资料支持把问题分成四层，不能只用一个“组件组合”概念包办。

| 层次 | 解决的问题 | 典型机制 |
| --- | --- | --- |
| 实体声明 | 一个实例需要哪些组件及初值 | Bundle、Prefab、Required Components、创建函数 |
| System | 哪些逻辑处理哪些组件组合 | Query 与处理函数 |
| 子系统模块 | 一项能力如何安装、复用并公开入口 | Flecs Module、Bevy Plugin |
| 系统协作 | 数据如何交接、何时执行及可见 | 请求、消息、事件、调度依赖、提交点 |

【官方事实】Bevy 明确把 Bundle 限定为组件集合，并说明不能把 Bundle 当作行为单元；Flecs 则把 Module 定义为组织组件、系统及其他注册项的可复用单元。两者解决不同的问题。[B1][F1]

【工程判断】组件可以组合出一个实体的能力；组件定义、维护它们的系统、对外契约和安装方式共同构成可复用子系统。没有证据支持“把一组组件放在一起，就自动得到完整子系统”。

【proposed】本项目可让一个子系统声明分别投影出实体声明单元、已安装系统、协作及调度契约。这样可以统一注册入口，但各类依赖仍保留自己的含义。

## 2. 官方资料确认的组件声明方式

### 2.1 Bevy 0.20.1：Bundle 与 Required Components

【官方事实】Bundle 表达静态组件类型集合，并承载这些组件的值，可用于对实体批量插入或移除组件。Bundle 可以嵌套，但单个 Bundle 不能重复包含同一组件类型。系统查询针对自己逻辑需要的组件，Bevy 刻意不提供“匹配某个 Bundle”的 Query。[B1]

【官方事实】Required Components 支持声明 A 需要 B：插入 A 时，如果没有显式提供 B，就初始化并插入 B；依赖会递归补齐。初始化可以使用默认值或明确构造器，调用方显式提供的组件值保留。[B2]

【官方事实】多个依赖路径可能提供同一组件的构造器，Bevy 对构造器选择定义了优先规则；依赖树存在循环会导致插入问题。它不是只保存边而不规定初始化语义。[B2]

【工程判断】这与前文的“依赖闭包加局部声明函数”一致。需要存在的组件、组件初值如何产生、重复来源如何处理，是三项独立信息。Bevy 的具体优先规则可作参考，不自动成为本项目的覆盖或合并规则。

### 2.2 Flecs：Prefab 与实体关系

【官方事实】Prefab 支持复用组件配置、继承、实例覆盖和子实体实例化；组件是否继承或覆盖具有明确规则，不能把所有 Prefab 状态都假定为无条件共享或无条件复制。[F3]

【官方事实】Flecs Relationships 用关系与目标组成的 pair 表达实体关系，可以描述层级、库存和其他实体图。它表达实体间结构，不自动等同 System 的执行依赖。[F5]

【工程判断】跨实体关系应保留实体作用域及实例身份，不能把相关实体的全部组件展平到一个实体。两个实体互相引用时，可先分配身份再连接关系；实体引用图有环，并不意味着初始化动作一定无法安排成 DAG。

### 2.3 Unity Entities 1.3：Archetype

【官方事实】Archetype 是唯一的组件类型组合；相同 Archetype 的实体可以具有不同组件值。[U3]

【工程判断】Archetype 说明存储和类型组合，不完整表达出生位置、行为选择等初值，也不表示可复用子系统。携带输入绑定和初始化规则的实体配方，比单独的 Archetype 多一层语义。

## 3. 组件怎样参与构成子系统

### 3.1 Flecs Module 与 Bevy Plugin

【官方事实】Flecs Module 通过一个导入函数组织组件、系统、触发器、观察者、Prefab 等注册项；官方建议模块避免直接依赖其他模块代码，组件定义除外。[F1]

【官方事实】Bevy Plugin 是 App 逻辑与配置的集合，添加插件时执行其 build 过程；插件可以注册系统和应用配置，并具有明确的安装生命周期。[B3]

【工程判断】这两个机制表明，可复用子系统的安装对象不只是组件集合。它还要带来处理逻辑、公开接口或消息类型，以及所需的调度配置。模块注册不自动证明状态 owner 已被正确划分。

【proposed】一个本项目子系统的声明可包含以下信息；这是信息模型，不要求每项新建一层 C# 类型：

```text
子系统声明
  组件定义与各项状态不变量的维护责任
  可供实体选择的局部声明单元及输入
  查询和处理系统
  对外只读入口及目标域请求契约
  安装、启动、停止与清理规则
  更新阶段、先后约束和可见性要求
```

同一子系统可以提供多种实体声明单元；并非启用子系统就让每个实体附着该子系统涉及的全部组件。

### 3.2 调度分组不是实体配方或 owner 的替代物

【官方事实】Bevy SystemSet 是系统分组标签，用于共享执行条件、建立系统组之间的顺序，并向外公开稳定的调度接入点。一个系统可以属于多个集合，集合也可以嵌套。[B4]

【官方事实】Unity ComponentSystemGroup 可以包含系统和其他系统组，按排序结果更新；UpdateInGroup 决定归组，UpdateBefore/UpdateAfter 约束同组直接子节点的更新顺序。系统创建顺序与更新顺序分别定义。[U1]

【工程判断】调度分组不等于状态归属。也不能按组件共现或读写图的连通分量自动划子系统：多个能力都读取位置，并不足以把它们合成一个巨大模块。

## 4. ECS 的协作方式

### 4.1 状态与查询协作

【官方事实】Flecs System 组合查询和处理函数，查询匹配需要的组件，函数处理匹配实体。Bevy 同样要求系统按逻辑需要查询组件组合，而不是依赖 Bundle 的身份。[F2][B1]

【工程判断】组件让生产者和消费者通过显式数据协作，但“能够访问”与“有权修改”是不同问题。ECS 的存储机制不能替代项目的 owner 与提交协议。

### 4.2 请求、消息与事件协作

【官方事实】Bevy 0.20.1 Message 是缓冲的拉取式消息，由系统通过 MessageReader 在调度点消费；消息写入与处理时点分开。[B6]

【官方事实】Bevy Observer 针对 Event 触发运行。World::trigger 会立即触发观察者，Commands::trigger 则在后续同步点处理；观察同一事件的多个观察者之间没有保证的执行顺序。[B7]

【官方事实】Flecs Observer 同样组合查询和回调，但由匹配事件触发。官方指出观察者适合结构变化等场景，不建议为了触发观察者而反复增删组件，也不把观察者视为所有周期性系统的替代物。[F4]

【官方事实】SS14 的 EntitySystem 公开方法供其他系统调用，并通过定向事件及广播事件协作；文档建议通过所属系统维护组件不变量及相关事件、表现等附带效果。[S1]

【工程判断】这些是不同框架的实际协作选择，不意味着本项目必须引入通用消息总线，也不意味着直接调用修改 API 在所有项目都被禁止。选择时要说明请求何时被接受、由谁修改权威状态、消费者看到哪个时点的数据。

### 4.3 调度先后与变更可见性

【官方事实】Flecs Pipeline 使用 DependsOn 关系安排拓扑顺序，并分析系统读写以插入同步点，让同步点之后的系统看见之前排队的变更。[F2]

【官方事实】Bevy Commands 将结构变更等操作排入队列，ApplyDeferred 执行时应用。before、after、chain 默认会在需要时安排延迟操作的应用；对应的 ignore_deferred 变体不提供这项默认处理。[B5][B8]

【官方事实】Unity ECB 记录操作后再 playback。它可延迟增加、移除组件和创建、销毁实体；临时实体并不在命令记录时就完整存在。[U2]

【工程判断】A 在 B 之前运行，并不单独保证 B 已经看见 A 排队的结构变更。协作契约必须包含可见性和提交点；读写冲突本身也不唯一决定业务上应读取本 tick 还是上一 tick 的值。

## 5. 本项目已经确认的约束与承接点

【本项目事实】[ECS 系统输入边界约束](../../Context/项目约束/ECS系统输入边界约束.md) 要求跨域改变状态通过目标域 Request/Intent 组件，由目标域系统消费；跨域不得直接调用修改方法或绕过 owner 写组件。同域 tick 推进允许直接读写自己的组件。

该约束允许只读端口、冻结目录，以及调用内的不可变事实快照；但一个输出值只能表达一个目标 owner 的变更语义，不能把 Movement、Combat 等多个 owner 的变更融合进一个跨域意图。

【本项目事实】[ECS Entity 组织设计约束](../architecture/ECSEntity组织设计约束.md) §4.2 允许一个组件由多个系统按公开协议访问，要求明确不变量的提交责任和顺序，不机械规定“一组件一系统”。§5 则把定义、组件实例化和受控创建提交分别说明。

【本项目事实】[EntityBuilder](../../src/NSSLC/Share/Entity/System/EntityBuilder.cs) 提供组件工厂、组件值和必需组件声明；[EntityDefinition](../../src/NSSLC/Share/Entity/System/Entity.cs) 的 CreateComponents 调用工厂产生组件集合。这是实体声明承接点，不是完整子系统安装器。

【本项目事实】[ProjectileComposition](../../src/NSSLC/Projectile/System/ProjectileComposition.cs) 第 42–58 行已经执行 Collect → Seal → Contribute，再构造 EntityDefinition。局部声明已经可以组合，但尚不能据此称为完整的声明图编译机制。

【本项目事实】[SchedulingRuntimeCatalog](../../src/NSSLC.Server/Registration/SchedulingRuntimeCatalog.cs) 第 122–135 行编译静态图并选择 server.tick，第 138–202 行把系统组件读写与运行时读写填入协作 manifest。这些是协作及调度元数据，不表示所有字段都属于同一实体的必需组件。

【工程判断】SS14 的直接 API 与事件模式仅作为外部参照。本项目应继续遵循已有的更严格跨域输入规则；本研究不是修改该规则或启动迁移的授权。

## 6. proposed：让子系统声明承接两种组合

建议让子系统向外提供局部实体声明与运行时协作契约。两者可以来自同一份注册定义，但分别编译。

```text
子系统注册定义
  ├─ 实体声明投影
  │    局部组件声明 + 输入绑定 + 装配依赖 + 选择/冲突规则
  │      → 组合实体配方
  │      → 接收本次实例参数的声明函数
  │
  └─ 运行时协作投影
       安装的系统 + 读写/请求契约 + 阶段/可见性要求
         → 系统绑定与更新计划
```

实体侧的关系是多对多：一个实体使用多个子系统提供的能力；一个子系统处理多个实体类别；一个组件可以被多个系统按协议访问。无需为每个实体复制一套子系统实例。

例如声明一个由 AI 驱动移动的实体，可以选择空间、移动和 AI 的局部声明，并提供出生位置、初速、行为选择等输入。结构创建由受控宿主提交；AI 运行时只推进自己的行为状态，向 Movement 写入该目标域的移动请求，由 Movement 消费并维护其负责的状态。

若同次决策还要求攻击，则另外输出 Combat 的请求。两项请求可以共享同一调用内事实快照，但不合并成一个同时支配两个 owner 的长期权威组件。

实体配方可以汇总多个 owner 的独立初始组件；它不应成为运行中另一个同时维护这些状态的聚合模型。

## 7. DAG 生成复杂声明函数的准确位置

至少要区分以下依赖语义；可以在统一元数据中标明边类型，不要求一定实现三个独立图框架。

| 边的含义 | 例子 | 能推出的内容 |
| --- | --- | --- |
| 装配需要 | AI 能力需要可移动能力 | 补齐适用作用域的声明 |
| 初始化值依赖 | B 初值需要 A 的计算结果 | 构造先后与输入来源 |
| 更新及可见性 | AI 先提交请求，Movement 后消费 | tick 内先后与提交点 |

【官方反例】Bevy 的 require 关系可以在插入 A 时补齐 B；但 A.after(B) 不会自动把 B 注册进调度。跨不同 schedule 的 before/after/chain 也不建立预期的局部排序。这直接说明装配需要与执行先后不能互相替代。[B2][B5]

【proposed】声明函数的生成应解释结构选择与参数、展开有限实例、补齐装配依赖、检查组件提供者和参数冲突，再形成此次初始化 DAG。它生成声明计划，不在此阶段执行每 tick 的游戏行为。

固定依赖 DAG 配合多入口选择，能覆盖其全部依赖闭合组合；要覆盖可选项、互斥分支、多个插槽、子实体和行为变体，必须把对应规则写入声明模型。子系统只有整体节点而缺少合法的局部声明时，仍会遗漏组合。

初始化可按拓扑顺序进行的前提是值依赖可以无环化。仅要求相互存在的组件可以联合声明；实体互相引用可以通过身份分配与关系连接拆阶段；真正循环依赖的初值计算则需要额外计算规则。

任意回调可以容纳复杂代码，但不等于声明图已经理解或证明该代码的全部语义。未知业务能力也不能只凭 AI 枚举或节点名称自动推断组件需求。

## 8. 证据范围与后续设计入口

- 官方事实来自本轮实际读取的文档正文，未以搜索摘要代替正文；Bevy 固定为 0.20.1，Unity 固定为 1.3 文档线（页面标注 1.3.15），Flecs 页面标注 v4.2。
- 资料只证明这些框架公开的机制，不证明本项目已实现相同行为，也不提供性能结论。
- 本项目事实来自现有源码与已生效约束；proposed 段是后续接口设计建议，未实施迁移。
- 本轮未修改生产源码、未修改 progress，未运行构建、测试或参考项目。
- SS14 候选原型页在直接读取时返回 404，因此本报告不以该候选页为依据。实体配方结论已有 Bevy、Flecs 和本项目约束支持。

下一步设计应先确定一项真实子系统的局部声明、组件 owner 和跨域请求，再用一个实体配方与一条 tick 协作链验证注册形状；不从现有更新 DAG 直接反推实体组件全集。

## 9. 一手来源

以下 URL 均用于定位官方资料；不把文档事实自动升级为运行验证。

| 编号 | 官方资料与定位 |
| --- | --- |
| B1 | Bevy 0.20.1 Bundle：`https://docs.rs/bevy/0.20.1/bevy/ecs/bundle/trait.Bundle.html` |
| B2 | Bevy 0.20.1 Component，Required Components：`https://docs.rs/bevy/0.20.1/bevy/ecs/component/trait.Component.html#required-components` |
| B3 | Bevy 0.20.1 Plugin：`https://docs.rs/bevy/0.20.1/bevy/app/trait.Plugin.html` |
| B4 | Bevy 0.20.1 SystemSet：`https://docs.rs/bevy/0.20.1/bevy/ecs/schedule/trait.SystemSet.html` |
| B5 | Bevy 0.20.1 IntoScheduleConfigs，before/after/chain：`https://docs.rs/bevy/0.20.1/bevy/ecs/schedule/trait.IntoScheduleConfigs.html` |
| B6 | Bevy 0.20.1 Message：`https://docs.rs/bevy/0.20.1/bevy/ecs/message/trait.Message.html` |
| B7 | Bevy 0.20.1 Observer：`https://docs.rs/bevy/0.20.1/bevy/ecs/observer/struct.Observer.html` |
| B8 | Bevy 0.20.1 Commands：`https://docs.rs/bevy/0.20.1/bevy/ecs/system/struct.Commands.html` |
| F1 | Flecs Quickstart，Module：`https://www.flecs.dev/flecs/Quickstart.html` |
| F2 | Flecs Systems，Pipeline 与同步点：`https://www.flecs.dev/flecs/Systems.html` |
| F3 | Flecs Prefabs：`https://www.flecs.dev/flecs/PrefabsManual.html` |
| F4 | Flecs Observers：`https://www.flecs.dev/flecs/ObserversManual.html` |
| F5 | Flecs Relationships：`https://www.flecs.dev/flecs/Relationships.html` |
| U1 | Unity Entities 1.3 System groups：`https://docs.unity3d.com/Packages/com.unity.entities%401.3/manual/systems-update-order.html` |
| U2 | Unity Entities 1.3 ECB overview：`https://docs.unity3d.com/Packages/com.unity.entities%401.3/manual/systems-entity-command-buffers.html` |
| U3 | Unity Entities 1.3 Archetypes：`https://docs.unity3d.com/Packages/com.unity.entities%401.3/manual/concepts-archetypes.html` |
| S1 | SS14 ECS：`https://docs.spacestation14.com/en/robust-toolbox/ecs.html` |
