# CR-2026-11-26 分段屏障与层级调度（P1–P7）

**文档 ID**：CR-2026-11-26-segmented-barrier-p1-p7
**逻辑域**：cr
**产物类型**：cr
**日期**：2026-11-26
**上游**：[计划](../plans/2026-11-26-segmented-barrier-and-layering-execution-plan.md)、
[分段屏障设计](../architecture/2026-11-26-segmented-barrier-execution-design.md)、
[分层 DAG 设计](../architecture/2026-11-26-layered-dag-execution-design.md)

## 1. 一句话

一个 tick 的顺序不再由「阶段枚举 + 文件行位置」决定，而是由**一份段计划 + 一个屏障位**决定；
阶段枚举、阶段字段、阶段规则、按阶段计时与三处播放调用点全部删除，屏障收敛为一处，
并由两条构造期断言把"写者放到屏障后"这类错法变成启动失败。

## 2. 改了什么

| 批次 | 落点 | 变化 |
| --- | --- | --- |
| P1 | `src/NSSLC.Infrastructure/Scheduling/Dag/EcsSegmentPlan.cs`、`EcsBarrierExecutor.cs` | 新增段计划与段执行器（泛型，不认识领域类型）；`EcsServer` 改为持有它们 |
| P1 | `EcsServer.cs` | `PhaseGroup` → `EcsBarrierExecutor`；`OrderedRegistrationKeys` 报"段优先 + 段内声明序" |
| P2 | `EcsServer.Update` | 三处 `Playback` 收敛为屏障回调一处；tick 结束仍未播放 → 抛 `InvalidOperationException` |
| P3 | `EcsServerPhase.cs`（删除）、`EcsServerSystemRegistration`、`EcsCoordinationRule` | 阶段枚举、`Phase` 字段、`RequiresPhase` 规则、`Last*Milliseconds` 四个属性、`orderByPhase` 重载全部删除 |
| P3 | `Program.cs`、两个 `*SystemRegistration.cs` | 33 处阶段实参删除；组合根用 `BuildDefaultSegments()` 给四段 |
| P4 | `src/NSSLC.Infrastructure/Scheduling/Dag/EcsSegmentCompiler.cs` | 纯函数：波次 + 写者集合 → 段计划；`CompileAndCompare` 产出 48 行位移报告 |
| P5 | `EcsServerRegistrationOrder.DataFlow` | 决策 B（全量推导）：48 份读写声明写进表，注册调用点的内联声明全部删除，表成唯一真源；`ValidateDataFlow` 拒绝残留声明 |
| P6 | `Program.SelectScheduling` | 环境变量 `NSSLC_ECS_SCHEDULING` 取 segmented 或 compiled；门禁（覆盖率 ≥ 90% 且无序边 = 0）通过后 `compiled` 接管执行序 |
| P7 | `EcsBarrierContract.cs`、`EcsServerSchedulingException` | A1/A2 构造期断言；`BarrierViolation=6`、`EdgeViolatesSegment=7`（append-only） |
| P7+ | `EcsServerSystemRegistration`、`Program.PartitionRoles` | 角色改成注册声明位 `structurallyWrites` / `readsFreshEntities`，两份手写名单删除 |
| P7+ | `EcsBarrierExecutor`、`EcsServer`、`Program` | 按段计时（`SegmentMilliseconds` + `DescribeSlowestSegments`）；失败归因写进异常消息 |
| P7+ | `EcsBarrierExecutor.Run` | 修掉一个真 bug：失败键原先在**成功路径**上读取，抛出的系统永远读不到自己 |

## 3. 判据与证据

| 判据 | 结果 | 证据 |
| --- | --- | --- |
| 48 键执行序与 P0 逐项相同 | 成立 | `Terraria.Server.GoldenProbe` 4/4 PASS；`ordered-keys-golden` 全程绿 |
| 屏障恰好一次 | 成立 | `playback-exactly-once`：`playbacks=1`；兜底播放删除后 `characterization-barrier-at-the-end-still-plays-once` 仍为 1 |
| 越界立即失败 | 成立 | `structural-write-after-barrier-is-rejected`：`already been played back` + `faulted=True` |
| 阶段退出调度路径 | 成立 | `grep -r "EcsServerPhase" src/ Test/` = 0 命中 |
| 有证据 | 成立 | 17 个验证项目全 exit 0；`dotnet build` 0 警告 0 错误；两种模式各真实启动 22 s、stderr 0 行 |

## 4. 过程中被纠正的两件事

1. **协作规则检查的顺序对象错了**。原先在"注册书写序"上检查 `Before` 规则，而执行序来自计划；
   两者一旦不同，规则就在检查一个永远不会跑的序列。改为在计划排出的顺序上检查。
2. **分层设计 §6.1 第 2 条与实现矛盾**。原文写"层内顺序不再固定"，而 `DagLayering` 按下标填桶，
   层内顺序恒为声明序。已按计划 D-4 修正该条。

## 5. 一个被这批挖出来的真 bug

`EcsBarrierExecutor.Run` 原先在**三个钩子都跑完之后**才读 `segment.LastFailureKey`。
异常从 `segment.Update` 抛出时，这一行永远到不了，于是 `LastFailureKey` 留在上一个段的值上——
失败归因会指向前一个段里某个无辜的系统。改成 `try/catch` 里读之后，断言
`failed-system-is-named-in-the-exception` 才能过。

这个 bug 在"没有人读 `LastFailureKey`"时完全不可见：属性写错了，没有消费者，就永远不报错。
本批给它接上消费者，它立刻暴露。

## 6. 未闭合

- 结构写者 / 新实体读者仍是 `Program.cs` 里的两份手写数组（8 + 4 个键），尚未变成注册声明位。
- ~~结构写者 / 新实体读者仍是两份手写数组~~（已关闭）：改为注册声明位，组合根从注册派生角色集合。
- 4 个键没有组件级读写声明（世界时钟与三个投影），覆盖率停在 92% 而非 100%；
  这不是漏写，是它们确实没有同 tick 组件数据流。
- `compiled` 模式下金表不再适用，改为打印 `golden_skipped` + 位移报告；
  金表本身只描述 `segmented` 基线。
- ~~`EcsDagExecutor.LastFailureKey` 仍无消费者~~（已关闭）：`EcsServer.Update` 的 catch 把它写进异常消息。
- ~~按段计时仍未设计~~（已关闭）：`EcsBarrierExecutor` 记每段耗时，慢 tick 告警打印最慢三段。
