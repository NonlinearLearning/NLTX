# Physics interaction 接触响应

这个子域把**几何接触事实**变成**物理后果**：反弹、终止请求、Combat 攻击意图与预算结算。
它只消费 `TileContactQueueComponent` 与 `PhysicsContactQueueComponent`，自己不产生几何——
几何归 `ContactFact/`（捕获）、`CollisionGeometry/`（判定）与 `SpatialSimulation/`（推进）。

## 能力组件

| 组件 | 语义 |
| --- | --- |
| `PhysicsInteractionPolicyComponent` | 是否参与瓦片接触、命中是否排除 owner、命中归属哪个攻击定义与归因 |
| `PhysicsBouncePolicyComponent` | 反弹次数、每次反弹的预算代价、速度保留比例、扣费顺序 |
| `InteractionBudgetComponent` | 交互预算账本：剩余额度、按 `(target, requestId)` 记的预扣、累计已确认 |
| `PhysicsContactImmunityStateComponent` | 本实体对某个目标的命中免疫窗口（按句柄 + generation） |

没有 `PhysicsInteractionPolicyComponent` 的实体在接触响应里被**安全旁路**：空间管线照样推进它，
只是不反弹、不终止、不发起攻击。缺 `AttackDefinitionId` 时只做几何响应。

## 三个系统

| 系统 | 输入 | 输出 |
| --- | --- | --- |
| `PhysicsTileResponseSystem` | 瓦片接触事实 | `VelocityComponent` 反射值、`MovementIntent`、终止请求 |
| `PhysicsEntityResponseSystem` | 实体接触事实 | `CombatAttackIntent`、预算预扣 |
| `PhysicsContactReceiptSystem` | `CombatDamageResult` | 预算确认/回滚、免疫窗口、终止请求 |

三者都不写 Life、Shield 或属性集：伤害结算在 Combat，物理只发布意图与请求。

## 预算账本

```text
入队命中   → TryPreview(target, requestId)   → Pending 增加，Remaining 不变
Applied    → Confirm(target, requestId)      → Remaining -1、Consumed +1、Pending -1
Rejected   → Rollback(target, requestId)     → Pending -1，Remaining 不变
找不到预扣 → Unknown                          → 不二次确认、不按拒绝回滚
```

预扣按 `(target, requestId)` 记账，而不是只按实体句柄：同一 tick 多次命中时，只有稳定请求身份
才能区分"哪一笔已确认、哪一笔被拒、哪一笔回执重复或过期"。跨 tick 未结算的预扣**不回滚**——
回执可能已经发出而我们没收到，`PrunePendingBefore` 只把它从待结算清单取出并计入
`UnknownReceipts`，让"回执长期不到"可观测。

`Remaining = -1` 表示无限；`SuppressesDamage` 决定打空后是否哑火——两者都叫"预算 0"，
行为相反，所以必须显式区分。

## 反弹扣费顺序

`PhysicsBounceConsumeOrder` 是内容声明，不是代码分支：

- `BeforeBounce`：先判预算，够了才反弹（脉冲矢：穿完最后一个目标就消失，不会多弹一次）；
- `AfterBounce`：先反弹，扣完再判断存活（宝石法杖：最后一次反弹照做，反弹完才消失）。

## 与 Combat 的分工

- `PhysicsEntityResponseSystem` 的免疫预检只用来**少产生请求**：它在 Simulation 跑，
  看到的是上一 tick 末的窗口；真正的裁决在 Commit 的 `DamageImmunityQuery`。
- 预检放行、裁决拒绝是允许的跨 tick 差额，`PrecheckAdmittedAuthorityRejected` 把它记成可观测数字；
  反向（预检拒绝而裁决会放行）不该发生，因为预检拒绝时压根没有入队。
- 反弹、吸血、击退这类副作用不在这里提交：它们各自进 Life、Movement 的目标 owner。
