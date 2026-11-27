# 分段屏障执行模型设计：段 · 单屏障 · 四步落地

- 状态：草案（设计）
- 日期：2026-11-26
- 范围：`src/NSSLC/Share/Entity/System/`（`EcsServer`、`EcsServerSystemRegistration`、`EcsServerPhase`）、
  `src/NSSLC.Infrastructure/Scheduling/`（复用 `EcsDagExecutor`，新增段执行器）、
  `src/NSSLC.Server/`（注册与组合根）、验证项目
- 前置：[CR-2026-11-26-dag-removal](../cr/CR-2026-11-26-dag-removal.md)（图调度已移除，四阶段仍在）、
  [CR-2026-11-26-ecs-dag-executor-move](../cr/CR-2026-11-26-ecs-dag-executor-move.md)（执行器已移入基础设施）
- 相关：[分层 DAG 执行模型设计](2026-11-26-layered-dag-execution-design.md)（本文是它的前置切片，不是替代）、
  [错误处理约束](../../Context/项目约束/错误处理约束.md)、
  [ECS 领域与基础设施架构边界](../../Context/架构约束/ECS领域与基础设施架构边界.md)

## 1. 要解决的问题

当前一个 tick 的执行顺序由两句话决定：

1. `EcsServerPhase` 四阶段决定大顺序（Preparation → Simulation → Commit → Projection）；
2. 阶段内按 `registrations.Add(...)` 的书写位置决定。

而**结构变更的播放点被写死在阶段名上**（`EcsServer.cs:288-300`）：

```csharp
if (phaseGroup.Phase == EcsServerPhase.Projection && !commands.IsPlayedBack)
    commands.Playback(World);
...
if (phaseGroup.Phase == EcsServerPhase.Commit && !commands.IsPlayedBack)
    commands.Playback(World);
```

由此产生三个具体后果：

| 后果 | 证据 | 影响 |
| --- | --- | --- |
| 播放时机与阶段枚举绑死 | 上两行 | 任何"把播放点挪到别处"的设想都要重写这段 |
| 末尾兜底播放掩盖顺序错误 | `EcsServer.cs:306-309` | 屏障位置错了也不报错，只是"播晚了" |
| 领域类型承载排序政策 | `EcsServerPhase` 位于 `Share/Entity/System/` | 换排序模型必须删改领域枚举与 33 处注册实参 |

本文只做一件事：**把播放点从阶段名上摘下来，变成一个显式的、可校验的位置；并把执行拆成"屏障前段 / 屏障后段"两块。**
它不引入层级、不引入读写推导、不要求补 `Reads/Writes`。

## 2. 术语

| 术语 | 定义 |
| --- | --- |
| **段（Segment）** | 一组按序执行的系统键。段内没有屏障，段间只有一处屏障点。 |
| **段内序** | 一个段内多个键的先后。由注册声明序兜底，不由任何算法推导（见 §4.2）。 |
| **屏障（Barrier）** | 唯一一次 `EcsServerCommandBuffer.Playback(World)` 调用。不是阶段、不是枚举值。 |
| **屏障前段 / 屏障后段** | 以屏障为分界的两组段。前段系统写结构但看不见彼此的新实体；后段系统能看见全部新实体。 |
| **可见性边界** | 段的真正语义。跨段 = 结构变更已落地；同段 = 只有先后，没有落地。 |

## 3. 模型

### 3.1 数据形状

```csharp
/// <summary>一条 tick 的段序与屏障位。屏障是结构位，不是偏移量。</summary>
public sealed class EcsSegmentPlan<TKey>
    where TKey : notnull
{
  /// <summary>屏障之前依次执行的段。</summary>
  public IReadOnlyList<IReadOnlyList<TKey>> BeforeBarrier { get; }

  /// <summary>屏障之后依次执行的段。</summary>
  public IReadOnlyList<IReadOnlyList<TKey>> AfterBarrier { get; }

  /// <summary>屏障前段与后段的总段数。</summary>
  public int SegmentCount => BeforeBarrier.Count + AfterBarrier.Count;

  /// <summary>屏障在总段序中的位置：跑完前 N 段后播放，N = BeforeBarrier.Count。</summary>
  public int BarrierAfterSegmentIndex => BeforeBarrier.Count;
}
```

三点必须钉死：

1. **没有 `Order` 字段。** 段在数组里的下标就是它的次序；跳号没有语义，能表达跳号的字段只会被误用。
2. **没有 `Level`、没有 `WaveCount`、没有图。** 这个类型只承载"名单 + 分割线"。
3. **屏障用两个列表表达，不用"第 k 段之后"这一个数字。** 数字会被读成偏移量；两个列表是结构，读不出歧义。

### 3.2 为什么不需要"每段等屏障"

屏障**只有一个**，位于 `BeforeBarrier` 与 `AfterBarrier` 之间：

```text
段0 → 段1 → [Playback] → 段2 → 段3
                 ^
          整个 tick 唯一一次
```

- **段与段之间不需要等待**：执行器是串行 for 循环，天然有序（`Scheduling/Dag/EcsDagExecutor.cs:118-124`）。
- **屏障本身也不需要等待**：`Playback` 是同步方法，调用返回即落地（`EcsServerCommandBuffer.cs:155-201`）。

设计要求的是"**恰好一次**"，不是"每次都等"。若将来开启段内并行，段间需要 `WaitAll`——那属于并行批次的主题，不在本文范围。

### 3.3 执行循环

```csharp
public void Update(long tick, float deltaTime)
{
  using EcsServerCommandBuffer commands = new(World, tick, nameof(EcsServer));
  var context = new EcsServerTickContext(World, tick, deltaTime, commands);

  foreach (SegmentRunner segment in _beforeBarrier)
  {
    segment.Systems.BeforeUpdate(in context);
    segment.Systems.Update(in context);
    segment.Systems.AfterUpdate(in context);
  }

  commands.Playback(World);          // 唯一一次

  foreach (SegmentRunner segment in _afterBarrier)
  {
    segment.Systems.BeforeUpdate(in context);
    segment.Systems.Update(in context);
    segment.Systems.AfterUpdate(in context);
  }

  if (!commands.IsPlayedBack)
  {
    throw new InvalidOperationException("本次 tick 屏障未执行。");
  }

  _lastTick = tick;
}
```

**与现状相比，净删除两处按阶段名的判断与一处末尾兜底播放**（`EcsServer.cs:288-291 / 297-300 / 306-309`）。

末尾那句 `if (!commands.IsPlayedBack)` 保留为**防御**：正常路径下 `Playback` 一定已执行；它只在计划为空或调用被跳过时触发，且**不播放，而是报错**。它不再是兜底。

### 3.4 段执行器

`EcsDagExecutor` 原样复用，不做任何修改。它位于 `Scheduling/Dag/`，契约就是"按给定的已排序列表调用"（`Scheduling/Dag/EcsDagExecutor.cs:11-13`），段恰好是这个形状：

```csharp
Systems = EcsDagExecutor<ComponentSystemType, EcsServerTickContext>.Create(systems, keys);
```

`EcsServer.cs:600` 这行不动，只是外层容器从 `PhaseGroup(phase, ...)` 变成 `SegmentRunner(order, ...)`。

新增的段执行器只做三件事：按 `BeforeBarrier` 顺序跑、调一次屏障回调、按 `AfterBarrier` 顺序跑。它**不认识世界、不认识命令缓冲、不认识 tick**——屏障以回调形式传入：

```csharp
/// <summary>在屏障前段全部跑完后调用，且只调用一次。</summary>
public delegate void BarrierCallback(in TContext context);

public sealed class EcsBarrierExecutor<TKey, TContext>
    where TKey : notnull
{
  public void Update(in TContext context)
  {
    RunSegments(_beforeBarrier, in context);
    _barrier(in context);
    RunSegments(_afterBarrier, in context);
  }
}
```

### 3.5 命名

设计只新增两个类型：

| 类型 | 建议名 | 理由 |
| --- | --- | --- |
| 计划 | `EcsSegmentPlan<TKey>` | 承载"段 + 屏障位"，与 `EcsCoordinationRuleSet` 同属"数据即策略"形态 |
| 执行器 | **`EcsBarrierExecutor<TKey, TContext>`**（首选） | 段只是列表，**唯一新增的行为是屏障**；按行为命名，读者一眼看出它与 `EcsDagExecutor` 的差别 |
| 执行器备选 | `EcsSegmentExecutor<TKey, TContext>` | 若更倾向结构命名，即"段执行器"。缺点："段"本身不构成新行为 |
| 不推荐 | `EcsWaveExecutor` | 暗示并行，当前串行，名实不符 |
| 不推荐 | `EcsStageExecutor` | `stage` 与 `phase` 在中英文里都易混 |

附：`EcsDagExecutor` 已是历史遗留名（不含任何 DAG 逻辑，见 `Scheduling/Dag/EcsDagExecutor.cs:11-13`）。
本批**不**改名（避免扩散到验证项目），但在 `Scheduling/README.md` 标注"名称遗留，语义为按序执行器"。

## 4. 关键论据

### 4.1 段是可见性边界，不是性能优化

反例（同段有序不等于同段可见）：

```text
段2 = [C, Y]
  C: commands.Create(npc)   -> 只记账，世界未变
  Y: World.Query(npc)       -> 查的是播放前的世界，查不到
段2 结束：Playback
```

C 与 Y 之间没有任何依赖关系，但 Y 看不见 C 创建的东西。**"无依赖"回答不了这个问题，只有"谁在屏障前、谁在屏障后"能回答。**

由此得出一条硬规则：

> **任何"我创建、你能看见"的关系，必须跨屏障。**

上例的正确计划是：

```csharp
BeforeBarrier = [ [A], [B], [C] ]
AfterBarrier  = [ [Y] ]
```

C 与 Y 本可同层（都 level 2），是被**可见性**拆开的，不是被依赖拆开的。

### 4.2 段内顺序必须有兜底规则

段内多个键的先后，任何依赖算法都无法规定（它们之间没有边）。必须有确定性兜底，否则执行序列不可复现。

**本设计采用：按注册声明序。** 理由：

- 与现状一致（`EcsServer.DeclareInOrder` 的数组下标，`EcsServer.cs:469-491`）；
- 不需要新增数据；
- `DagLayering` 已实现这个行为（`DagLayering.cs:187-190` 按下标填桶），只是没写进契约。

**该规则必须进术语表，不能只存在于实现里。** 上一版分层设计 §6.1 写"同层顺序不再固定"，与代码的 `PriorityQueue(index, index)` 矛盾；本设计不重复这个矛盾。

### 4.3 计划不能自证：有边时必须在启动期对齐

计划只表达结果，不表达理由。同一个计划可由无数边集推出。因此：

> **计划本身不是唯一真相源。若同时存在边声明，必须建服时对齐。**

最小对齐检查，一次字典查表，**不需要任何读写声明**：

```csharp
foreach ((ComponentSystemType from, ComponentSystemType to) in declaredEdges)
{
    int a = SegmentIndexOf(from);
    int b = SegmentIndexOf(to);

    if (a > b)  // 边被违反：from 排在 to 之后
    if (a == b) // 边落空：同段内只有先后，边约束不到任何东西
}
```

这两条能立刻抓住今天静默发生的错误（`DagDiagnosticCode.OrderConflict = 10` 是同一件事的诊断位）。
**边集合为空时（当前状态）跳过此项检查，计划仍可用。**

### 4.4 屏障恰好一次

`EcsServerCommandBuffer` 已提供两半强制力：

| 行为 | 证据 |
| --- | --- |
| 播放后再写结构抛 `has already been played back` | `EcsServerCommandBuffer.cs:248-258` |
| 未播放即 `Dispose` 走丢弃回调 | `EcsServerCommandBuffer.cs:239-242` |

本文补上第三半：**删除末尾兜底播放**。没有这一半，"屏障在哪"这个问题永远不会暴露。

## 5. 与现状的差异

| 项 | 现状 | 本设计 |
| --- | --- | --- |
| 顺序来源 | 阶段枚举 + 注册声明序 | 段序（外部给）+ 段内声明序 |
| 播放点 | `if (Phase == Commit)` | 结构位：`BeforeBarrier` 之后 |
| 播放次数 | 最多 3 处调用（2 条件 + 1 兜底） | 恰好 1 处 |
| 未播放的处理 | 末尾兜底播放 | 抛异常 |
| `EcsServer` 与阶段的关系 | 强耦合（`Enum.GetValues<EcsServerPhase>()`） | 零依赖 |
| 领域类型承载排序政策 | `EcsServerPhase` | 无 |
| 段内并行 | 无 | 仍无（本文不涉及） |

### 5.1 明确的行为变化

1. **执行序列在来源 A 下逐项不变**（见 §7 S0）；来源 B 下由传入的段决定。
2. **兜底播放消失**：任何"屏障后仍写结构"的代码从静默晚播变成立即抛异常。这是**有意的破坏性变化**。
3. **`EcsServerPhase` 退出调度路径**：`reason:` 文本里"before the Projection phase"这类表述需要改写（见 §6.2）。

## 6. 删改清单

### 6.1 删除

| 项 | 位置 | 规模 |
| --- | --- | --- |
| `EcsServerPhase.cs` | `Share/Entity/System/` | 19 行 |
| `EcsServerPhase` 字段与构造校验 | `EcsServerSystemRegistration.cs:24-40, 59` | 约 10 行 |
| `PhaseGroup` | `EcsServer.cs:579-606` | 28 行 |
| `_lastPhaseMilliseconds[4]` + 4 属性 + `LastPhaseMilliseconds(ref)` | `EcsServer.cs:224-233` | 12 行 |
| `Create(..., orderByPhase, ...)` 5 参重载 | `EcsServer.cs:151-161` | 11 行 |
| 末尾兜底播放 | `EcsServer.cs:306-309` | 4 行 |
| 注册点的阶段实参 | `Program.cs` 33 处 + 两个 Registration 类 | 33 行 |

### 6.2 必须同步（易漏项）

| 项 | 位置 | 说明 |
| --- | --- | --- |
| `EcsCoordinationRuleKind.RequiresPhase` + `ValidatePhase` | `EcsCoordinationRule.cs:75-88`、`EcsServer.cs:431-444` | **约 30 行，不是 8 行**；要么删，要么改成 `RequiresSegment` |
| `Test/Terraria.Components/Terraria.Entity.Scheduling/Program.cs` | 27 处 `EcsServerPhase.*` | 该测试判据之一是"相位是固定契约"，需重写为"段是契约" |
| `src/NSSLC/Share/Entity/README.md:33-36`、`EcsServer.md:25-34` | 文档 | 注册示例含阶段 |
| `src/NSSLC/World/README.md:94,105-106`、`WorldInteractionSystem.cs:36` | 文档与注释 | "注册到 Commit 阶段"的说明 |
| `src/NSSLC.Server/Debugging/ServerDebugTools.cs:46-48` | 注释 | "参加执行图的顶点清单"已失效 |
| `Program.cs:1090-1095` | 4 个 `Last*Milliseconds` 读者 | 改为按段计时或删除 |
| `Scheduling/README.md` §6、§7、§9 | 文档 | 仍描述已删除的接线与 48 顶点 / 25 边 |

### 6.3 保留

| 项 | 理由 |
| --- | --- |
| `EcsDagExecutor` | 段执行器的内层，按序调用，零改动 |
| `EcsServerCommandBuffer` | 结构变更的唯一通道 |
| `DeclareInOrder` 的查重逻辑 | 段内声明序兜底的实现基础 |
| `ComponentSystemType` | 系统身份，48 个成员 |
| `EcsServerSystemRegistration.Key/Reason/Reads/Writes` | 字段保留；`Reads/Writes` 在本设计中仍无消费者，处置留给分层设计 |

## 7. 迁移批次

| 批次 | 内容 | 验证 | 可回退 |
| --- | --- | --- | --- |
| **S0** | 新增 `EcsSegmentPlan`、`EcsBarrierExecutor`，接入 `EcsServer`；来源 A 把四阶段直译为四段（`BeforeBarrier = [Prep, Sim, Commit]`、`AfterBarrier = [Proj]`） | 48 系统执行序列与今天**逐项相同**；15 个验证项目全绿 | 纯增量，删类型即回退 |
| **S1** | 删除末尾兜底播放 + 未播放即抛异常 | 全量验证；启动跑一段 tick 不抛 | 恢复 4 行 |
| **S2** | 删 `EcsServerPhase` / `Phase` 属性 / `RequiresPhase` + §6.2 全部同步项 | 全量验证；`Test/**` 27 处改写通过 | 需恢复 `EcsServerPhase.cs` 与 `PhaseGroup` |
| **S3**（可选） | 边对齐校验（§4.3），边存在时启用 | 故意造一条反向边，建服即失败 | 删检查 |

**S0 是本文的验收点**：它证明"分段 + 单屏障"能在不改任何领域类型的前提下跑通。**S2 之后才轮到分层设计**（那一步才需要 `Reads/Writes` 与层级算法）。

> 注：`layered-dag-execution-design` §9 把 P0 定为"静态分层器读现有 25 条边"。该 25 条边已随 `Registration/Dag/` 删除，**P0 无法按原文执行**。本文 S0–S2 是它的必要前置。

## 8. 失败分类

按 [错误处理约束](../../Context/项目约束/错误处理约束.md) §1：

| 失败 | 分类 | 通道 |
| --- | --- | --- |
| 同一键出现在两段 / 键未注册 / 空段 | 缺陷（调用方写错计划） | 构造期 `EcsServerSchedulingException`，新增 `SegmentConflict` |
| 边被段序违反（§4.3） | 缺陷（声明自相矛盾） | 构造期 `EcsServerSchedulingException`，新增 `EdgeViolatesSegment` |
| 屏障后仍写结构 | 缺陷（系统越界） | 运行期 `InvalidOperationException`（缓冲已提供） |
| 屏障未执行 | 缺陷（计划不完整） | 运行期 `InvalidOperationException`（新增） |

`EcsServerSchedulingFailureKind` 新增两个成员，**append-only**，不复用旧值（现有 0–5，新增 6、7）。

## 9. 未闭合

- ~~**屏障前段的结构写者需要"先绑定后落地"的路径**~~（2026-11-26 已关闭）：`NpcNetworkIdentitySystem.TryBind`
  支持 `entity.Id < 0` 的缓冲实体，要求 `commands` 可写，因此它必须落在屏障**前**的段。
  生产段表把它放在提交段（屏障前最后一段），并由 `EcsBarrierContract` 的写者断言在**构造期**确认：
  把它挪到投影段会立刻抛 `BarrierViolation`（验证项目 `barrier-contract-rejects-a-moved-ingress-preparation`
  覆盖同类错法）。不再是"运行时才发现"。
- **结构写者 / 新实体读者目前只能手工维护**：本文不引入 `structural: true` 声明位，§4.3 的对齐校验也只用边。清单漂移风险留给后续批次。
- **`Reads/Writes` 仍无消费者**：本设计不解决，处置归分层设计。实测覆盖为 2 处 `reads:`、5 处 `writes:`（5 个注册）。
- **按段计时**（2026-11-26 选定"按系统"）：`Last*Milliseconds` 已删除，慢 tick 诊断改由
  `DescribeSlowestSystems` 承担（组合根每系统计时，日志打印 top 5）。按段计时仍未设计，
  关闭条件见计划 §16 第 2 条。
- **段内并行未处理**：`*QueueComponent` 为无锁 `List<T>`，并行前必须分区或加锁。本文全程串行。

## 10. 回滚

- **S0**：纯增量（两个新类型 + `EcsServer` 内部接线），删除即回到现状。
- **S1**：恢复 `EcsServer.cs:306-309` 四行。
- **S2**：需恢复 `EcsServerPhase.cs`（19 行）、`EcsServerSystemRegistration.Phase`、`PhaseGroup`、`RequiresPhase` 与 33 处注册实参；§6.1 与 §6.2 已列全清单，按清单反向执行。
- 删除前的完整状态另见 `CR-2026-11-26-dag-removal` §7 的 patch / stash 快照（该快照早于本文，仅作参考）。
