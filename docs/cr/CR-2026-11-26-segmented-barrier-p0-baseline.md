# CR-2026-11-26 分段屏障 P0：48 键金基线与播放契约红/绿

- 状态：已落地（P0 批次）
- 日期：2026-11-26
- 范围：`src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs`（新增）、
  `src/NSSLC.Server/Program.cs`、`src/NSSLC/Share/Entity/System/EcsServer.cs`、
  `src/NSSLC.Infrastructure/Scheduling/EcsServerCommandBuffer.cs`、
  `Test/NSSLC.Server/Terraria.Server.GoldenProbe/Program.cs`（新增）、
  `Test/Terraria.Components/Terraria.Entity.Scheduling/Program.cs`
- 上游：[分段屏障与层级调度执行计划](../plans/2026-11-26-segmented-barrier-and-layering-execution-plan.md) §5

## 1. 目标

把"一个 tick 怎么排"的当前状态先钉死，再动代码：

1. 48 个注册的**执行序**成为可断言的金基线；
2. 单 tick 的结构缓冲播放次数 == 1 成为可断言的事实；
3. 屏障之后再写结构的行为有明确断言（当前是立即失败）。

## 2. 计划与现实的差异（本轮实测）

| 计划原文 | 实测 | 处理 |
| --- | --- | --- |
| P0-2 落点 `Test/Terraria.Components/Terraria.Entity.Scheduling` | 该验证项目只引用 `src/NSSLC`，看不到组合根的 48 个注册；真实注册需要已加载世界、监听端口与内容目录，测试无法离线构造 | 金表落在生产侧 `EcsServerRegistrationOrder`（组合根启动自检），冻结副本断言落在 `Test/NSSLC.Server/Terraria.Server.GoldenProbe`（该边界已引用 `NSSLC.Server`） |
| §5.2 `playback-exactly-once` 期望 FAIL（"当前最多 3 处调用，正常路径 1 次 + 兜底"） | 正常路径**恒为 1 次**：`:288` 在 Projection 段之前无条件先播放，`:297`/`:306` 因 `IsPlayedBack` 恒被跳过 | 改为**必须保持绿**的锁（与金序列同性质），并在计划 §5.2 修正 |
| §5.2 `playback-after-commit-not-before-projection` 期望 FAIL（"兜底播放让越界写入静默通过"） | 越界写入**今天就会抛** `already been played back`：不存在"静默通过" | 改为双断言：`barrier-precedes-the-last-phase`（进入 Projection 时已播放）+ `structural-write-after-barrier-is-rejected`（越界即抛且服务器进入 faulted）；另加一条特征断言 `characterization-late-playback-when-no-commit-or-projection`，把"缺段时屏障静默后移到 tick 末尾"的现状钉住 |

结论：P0 的"两条先红"在旧表述下**不可能红**。真正的缺口不是播放次数，而是
**播放位置由阶段枚举名字决定**、且存在三处调用点与一处兜底。红/绿判据因此改成上述四条。

## 3. 实现

| 文件 | 改动 |
| --- | --- |
| `EcsServerRegistrationOrder.cs`（新增，129 行） | `Declared`：48 条 `(Phase, Key)` 执行序基线；`Validate(orderedRegistrations)`：与服务器实际排定的顺序逐项比对，不一致即启动失败并列出全部差异 |
| `Program.cs` | `EcsServer.Create` 之后、`Initialize` 之前调用 `EcsServerRegistrationOrder.Validate(server.OrderedRegistrations)` |
| `EcsServer.cs` | `OrderedRegistrations` / `OrderedRegistrationKeys` 改为按阶段组顺序展开（**文档不变量**：这两个属性报的是 tick 真正调用的序），`PhaseGroup` 增加 `Keys` / `Registrations` |
| `EcsServerCommandBuffer.cs` | 新增 `PlaybackCount`：记录 `Playback` 被调用次数，含"已播放后再调"的失败尝试 |
| `Terraria.Server.GoldenProbe/Program.cs`（新增） | 3 条断言：`ordered-keys-golden`、`ordered-keys-are-48-defined-and-distinct`、`phases-form-four-contiguous-runs` |
| `Terraria.Entity.Scheduling/Program.cs` | 新增 4 条断言（见 §4），头注释由"五件事"改为"七件事" |

### 3.1 顺带修掉的真缺陷：`OrderedRegistrationKeys` 与执行序不一致

`schedule` 是**组合根的书写序**（混合阶段：Simulation、Projection、Commit 交错），
而 `Update` 按阶段组执行。也就是说改动前 `OrderedRegistrationKeys` 报出的序列
与系统实际执行序**不是同一个序列**（P0 启动自检第一次运行即完整暴露：48 行全部错位）。
现在两者同源：`PhaseGroup` 决定 tick 的调用序，也决定这两个属性的内容。

该缺陷对 P0 的影响是：`ordered-keys-golden` 若不先修它，锁住的是"书写序"而非"执行序"，
P1–P3 的"序列不变"将无从判定。

## 4. 验证（本批次实测）

### 4.1 基线（P0-1）

```
dotnet build src/NSSLC.Server/NSSLC.Server.csproj -v q   → exit 0，0 警告 0 错误
16 个验证项目逐个 dotnet build + dotnet run              → 16/16 exit 0（新增 GoldenProbe 后为 17 项）
真实启动：NSSLC.Server.exe src/World/科研.wld，20 s     → 0 错误、stderr 0 行
```

真实启动输出（`Build/runtime/p0-startup-4.log`）：

```
INFO ecs.world.tile-entities chests=493 signs=0 tileEntities=0 pylons=0
INFO ecs.npc.spawned guide=world-spawn:4195,541 slime=world-spawn+3tiles:4198,541 ...
INFO ecs.protocol.world_cache_ready sections=672 compressedBytes=8402777 elapsedMs=6717
INFO ecs.server.ready listen=127.0.0.1:7777 world=8400x2400 ...
INFO ecs.outbound.batch batchesPerSec=61 ...
WARN ecs.server.tick_slow elapsedMs=172.4 maxMs=172.4 tick=1 prep=17.3 sim=90.6 commit=26.9 proj=12.0 ...
```

20 s 后进程仍在运行（未退出），stderr 0 行。

### 4.2 批次断言

```
dotnet build Test/NSSLC.Server/Terraria.Server.GoldenProbe            → exit 0，0 警告 0 错误
dotnet run   ...Terraria.Server.GoldenProbe --no-build --no-restore   → exit 0，3/3 PASS
  PASS ordered-keys-golden | order matches
  PASS ordered-keys-are-48-defined-and-distinct | count=48 distinct=48
  PASS phases-form-four-contiguous-runs | Preparation=7@0 Simulation=23@7 Commit=14@30 Projection=4@44

dotnet build Test/Terraria.Components/Terraria.Entity.Scheduling       → exit 0，0 警告 0 错误
dotnet run   ...Terraria.Entity.Scheduling --no-build --no-restore    → exit 0，19/19 PASS
  PASS playback-exactly-once | playbacks=1 playedBack=True faulted=False
  PASS barrier-precedes-the-last-phase | prep=False sim=False commit=False proj=True
  PASS structural-write-after-barrier-is-rejected | message=The ECS structural command buffer has already been played back. faulted=True
  PASS characterization-late-playback-when-no-commit-or-projection | playbacks=1 playedBack=True observedBySystem=False
```

全量：17 个项目全部 exit 0（GoldenProbe 为新增的第 17 项）。

## 5. 影响

- 生产行为**不变**：金表是自检，播放语义未改；只有 `OrderedRegistrationKeys` 的内容由
  "书写序"改为"执行序"（该属性在 `src/` 内无消费者，只有验证项目与文档引用）。
- 启动多一次 48 项字符串比对与一次 `Validate` 调用，构建期常量，无运行时开销。

## 6. 回滚

删除 `EcsServerRegistrationOrder.cs`、`Program.cs` 的两行（注释 + `Validate`）、
`PhaseGroup.Keys/Registrations` 与构造函数里的展开逻辑、`PlaybackCount`、
`GoldenProbe/Program.cs`，以及验证项目的 4 条断言。
