# CR-2026-12-01 NPC AI 身份路由与禁用状态清理（B1–B3）

| 项 | 内容 |
| --- | --- |
| 文档 ID | `CR-2026-12-01-npc-ai-identity-disable-state-cleanup` |
| 逻辑域 | NPC / 共享 AI / Scheduling |
| 产物类型 | 变更记录 |
| 状态 | 已实施（B1–B3） |
| 日期 | 2026-12-01 |
| canonical 路径 | docs/cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md |
| 上游依据 | [NPC AI 身份路由与禁用状态清理计划](../plans/2026-12-01-npc-ai-identity-disable-state-cleanup-plan.md) |
| 关联记录 | [CR-2026-11-28 NPC 冗余数据模型清理](CR-2026-11-28-npc-redundant-data-model-cleanup.md) |
| 关联审计 | [NSSLC 协作与网关收尾审查](../reviews/audits/2026-12-01-nsslc-coordination-gateway-cleanup.md) |

## 1. 授权与范围

按执行计划 B1–B3 实施，未新增身份数据模型：

- `src/NSSLC/Npc/NpcMovementIntentSystem.cs`
- `src/NSSLC/Npc/NpcBehaviorStateSystem.cs`
- `src/NSSLC/Npc/System/GuideAiBehavior.cs`
- `src/NSSLC.Server/Registration/EcsServerRegistrationOrder.cs`
- `src/NSSLC/Share/AI/README.md`
- `Test/Terraria.Components/Terraria.Npc.Ai/Program.cs`
- `Test/NSSLC.Server/Terraria.Server.GoldenProbe/Program.cs`（新增一条读声明断言，基线数值不变）

`SlimeAiBehavior`、`SlimeAiRules`、`NpcEntityDefinition`、网络投影和 Combat 均未改动。

## 2. 改动清单

### B1 按现有身份键路由移动

1. `NpcMovementIntentSystem` 的查询加入 `AiBehaviorSelectionComponent`，回调读取
   `BehaviorId.Value`。
2. 删除 `Phase is Idle or Wander` 的向导身份推断：`"Guide"` 进入 Idle/Wander 移动与跳跃规则，
   `"Slime"` 进入 Chase 加速/跳跃规则，其余取值不匹配任何分支。
3. 两个 `"Slime"` 分支额外要求 `Phase == Chase`，未识别的 `BehaviorId` 落到 `desiredX = 0`，
   写出零速度、`jumpRequested: false` 的 AI 移动意图。
4. `EcsServerRegistrationOrder.DataFlow[ComponentSystemType.NpcMovementIntent]` 的读集合由
   `[NpcBehaviorStateComponent]` 改为 `[NpcBehaviorStateComponent, AiBehaviorSelectionComponent]`，
   与系统查询的身份部分一致。查询另外两个组件（`GroundingComponent`、`VelocityComponent`）
   由 `SpatialSimulation` 在本 tick 更晚写入，属于跨 tick 读旧值，按 `DataFlow` 语义不声明。
5. 身份常量以私有 `const string` 保留在移动系统内，取 `NpcEntityDefinition` 现有大小写，
   未新增组件、枚举或目录。

### B2 禁用时停止并清空旧状态

1. `NpcBehaviorStateSystem` 的禁用分支不再提前返回：绑定存在时调用 `_ai.Stop(entity)`，
   按 `AiResult` 顺序消费全部意图，随后把 `NpcBehaviorStateComponent` 写成默认值。
2. 无绑定时跳过 `Stop`（该 API 要求绑定存在），同样把组件写成默认值。
3. `GuideAiBehavior.StopCore` 补齐 `_modeTime = 0f`、`_direction = 1`、`_walking = false`、
   `_blockedLastTick = false`，再写出默认意图；`SlimeAiBehavior` 的既有复位保持原样。

禁用期间每 tick 都走这条路径：`AiBinding.StopIfActive` 只在行为活动时回调一次，
因此重复禁用不会产生重复的停止动作，但组件仍被逐 tick 归零。

### B3 验证与文档与调度断言

`Test/Terraria.Components/Terraria.Npc.Ai/Program.cs` 新增五个验证入口，未新建项目：

| 入口 | 覆盖 |
| --- | --- |
| `VerifyIdentityRoutesMovement` | Slime 的 Phase=Wander、Guide 的 Phase=Chase、未知 ID 的 Wander/Chase |
| `VerifyGuideDisableReenable` | Guide 活动中禁用、连续 5 tick 保持默认、移动停止、重新启用从初始周期开始、二次禁用仍归零 |
| `VerifySlimeDisableReenable` | Slime 跳跃计时推进后禁用、槽位归零、重新启用回到 `-99` 初始计时 |
| `VerifyDisableWithoutBinding` | 无绑定禁用不抛异常且状态归零 |
| `VerifyDisabledNpcStopsOnTheWire` | 禁用后 `SyncNpc` 不再携带行为槽位（flags1 位 2/4/5 清零，净荷变短） |

`src/NSSLC/Share/AI/README.md` 记录身份只由 `BehaviorId` 判定、未识别 ID 关闭、
禁用时先 Stop 再归零、`StopCore` 复位私有运行时四条规则。

`Test/NSSLC.Server/Terraria.Server.GoldenProbe/Program.cs` 增加一条断言
`npc-movement-declares-behavior-identity`，把「移动分派必须声明身份组件读取」变成可失败的检查；
冻结的键序、段划分、屏障位、波次与边数保持不变。

## 3. 验证命令与结果

从仓库根目录执行，全部退出码为 0：

```powershell
dotnet build src/NSSLC/Terraria.Components.csproj            # exit 0，0 错误，1 警告（ProjectileCatalog.cs:101 既有 CS8600）
dotnet build src/NSSLC.Server/NSSLC.Server.csproj            # exit 0，0 错误，19 警告（既有）
dotnet build Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj   # exit 0，0 警告 0 错误
dotnet run --project Test/Terraria.Components/Terraria.Npc.Ai/Terraria.Npc.Ai.csproj --no-build --no-restore
dotnet build Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj
dotnet run --project Test/NSSLC.Server/Terraria.Server.GoldenProbe/Terraria.Server.GoldenProbe.csproj --no-build --no-restore
```

验证器输出（节选）：

```text
PASS identity-routes-movement | slimeAsWander=Stop guideAsChase=Stop unknown=Stop
PASS guide-disable-clears-state | before=Wander after=Idle modeTime=0.016666668
PASS slime-disable-clears-state | before=-70 after=-99
PASS disable-without-binding | state=default no-stop-call=True
PASS disabled-npc-stops-on-the-wire | runningBytes=38 disabledBytes=30
PASS: Guide idle/wander/stop, Slime targeting/jump, identity-routed movement, disable-stop-with-state-clear, AI intent, spatial movement and NPC wire projection.
PASS combat-result-drains-without-writing | drained=1 phaseBefore=Chase phaseAfter=Chase
```

GoldenProbe 保持冻结基线通过，无需改基线：

```text
PASS ordered-keys-golden | order matches
PASS segments-form-four-contiguous-runs | seg0=5@0 seg1=26@5 seg2=14@31 seg3=5@45 keys=50
PASS npc-movement-declares-behavior-identity | reads=[NpcBehaviorStateComponent,AiBehaviorSelectionComponent] writes=[]
PASS compiled-baseline-is-frozen | waves=5 segments=5 barrierAfter=3 edges=53
PASS declaration-coverage-is-frozen | undeclared=PhysicsTileResponse,WorldTick,BuffApply,CombatPlayerDeathRespawn,NetworkNpcProjection,NetworkWorldProjection,CommunicationOutboundProjection entries=50
```

`npc-movement-declares-behavior-identity` 是本轮新增的探针断言：把「查询读身份组件」这条要求
钉进冻结基线，以后谁把身份读声明从 `DataFlow` 删掉，探针会先失败。

新增的 `AiBehaviorSelectionComponent` 读取只改变 `DataFlow` 里已存在的一条读声明，
没有改变执行顺序、段划分、波次或编译器产出的边数，因此快照无需更新。

2026-12-02 实启查出，生产运行时组件目录漏登了这个身份组件，服务器会在监听前中断。已补上登记，并用调度探针验证生产读写声明都能解析到组件。两次真实启动均到达就绪并正常退出。[复现、修复与实启](CR-2026-11-28-npc-redundant-data-model-cleanup.md#验证与启动修复)

补充跑过的三个声明敏感探针（均 exit 0）：

```text
Terraria.Scheduling.DoubleRun  | both executors call the same 47 nodes once, 0/53 declared edges violated
Terraria.Server.BarrierSide    | the only barrier-sensitive key remains PhysicsContactReceipt
Terraria.Server.DeclarationConflicts | 49 keys moved, 0 declared edges broken, 7 cross the barrier (既有清单)
```

## 4. 回退点

| 批次 | 回退内容 |
| --- | --- |
| B1 | `NpcMovementIntentSystem` 的身份分支、查询组件、`DataFlow` 读集合与 `VerifyIdentityRoutesMovement` |
| B2 | `NpcBehaviorStateSystem` 禁用分支、`GuideAiBehavior.StopCore` 复位与 `VerifyGuideDisableReenable`、`VerifySlimeDisableReenable`、`VerifyDisableWithoutBinding`、`VerifyDisabledNpcStopsOnTheWire` |
| B3 | `Share/AI/README.md` 的身份与禁用说明、GoldenProbe 的 `npc-movement-declares-behavior-identity` 断言；冻结基线数值未改 |

三批共享同一工作树里的其它未提交修改，回退任一批不覆盖它们。

## 5. 遗留

1. 未知 `BehaviorId` 的关闭策略（零速度、不跳跃）是计划 §7.1 的暂定口径，
   新增 NPC 行为时须复核。
2. `BehaviorId` 仍是普通字符串，两个 `const` 只落在移动系统内；若将来出现第三个读取方，
   再考虑抽取共享常量（计划 §7.2 保持未决）。
3. NPC 定义中 `AiComponent.BehaviorType` 与 `BehaviorId` 的对应关系仍靠手工装配，
   没有注册期校验（计划 §7.3）。
