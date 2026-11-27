# 组件间复合数据与意图融合审计

| 项目 | 值 |
| --- | --- |
| 审计 ID | `AUDIT-2026-11-27-COMPONENT-DATA-TRANSFER-BOUNDARY` |
| 状态 | `closed`（B0–B7 完成；未来 NPC Combat 扩展需遵守独立请求边界） |
| 范围 | Projectile AI、共享 AI 快照、Movement 请求、NPC AI 接缝及服务器注册 |
| 规则来源 | [CR-2026-11-27](../../cr/CR-2026-11-27-component-data-transfer-boundary.md) |
| 证据状态 | 源码静态证据与本轮行为验证为 `confirmed`；未覆盖的未来 Combat AI 扩展保持 `partial` |

## 1. 判定规则

本审计把“组件间传递数据”限定为禁止**复合聚合**：一个入口不得把多个权威组件字段重新打包成
一个跨域复合状态/意图，并让同一结果驱动多个 owner。一次性读取多个组件形成计算局部的不可变事实
仍然允许；跨域变更必须进入明确目标 owner 的请求/命令队列。

判定维度：

1. 输入组件集合及其状态 owner；
2. 输出值是否同时携带多个 owner 的语义；
3. 最终写入者是否唯一；
4. 是否跨 tick 保存或别名权威状态；
5. phase、barrier 和同 tick 可见性是否明确。

## 2. 首批真实入口

| 入口 | 读取/计算 | 输出/写入 | 判定 | 状态 |
| --- | --- | --- | --- | --- |
| `ProjectileAiMovementSystem.Update` | `AiBehaviorSelectionComponent`、`ProjectileDispositionStateComponent`、`AiComponent`、AI 快照（位置/速度/追踪/目标） | 只调用 `IMovementAccess.Write` 提交 `MovementIntent` | **允许：单一 Movement owner 语义；不提交 Projectile 状态或生命周期** | `confirmed` |
| `ProjectileMovementIntent` | AI 输出只包含目标速度 | 唯一消费者通过 `MovementAccess` 写入 Movement owner | **允许：单一 Movement owner 语义；不携带 Projectile 状态或生命周期字段** | `confirmed` |
| `ProjectileAiSnapshotProvider` | 由 contributor 分别读取位置、速度、追踪能力、目标 | 一次性 `AiSnapshot`，不保存到 ECS、不跨 tick | **允许：只读计算输入；不是权威复合组件** | `confirmed` |
| `NpcBehaviorStateSystem` | NPC AI 声明、一次性快照 | 只提交 `NpcBehaviorStateComponent` | **允许：单一 NPC 状态 owner** | `confirmed` |
| `NpcMovementIntentSystem` | 已提交的行为状态、Grounding、Velocity | 只调用 `IMovementAccess.Write` | **允许：单一 Movement owner；不消费复合 AI 输出** | `confirmed` |
| `MovementAccess` | 当前 tick 的运行时访问帧、MovementIntent 组件 | 按确定性裁决写入 `MovementIntent` | **允许：Movement owner 的唯一逻辑写边界** | `confirmed` |
| `ProjectileTargetAcquisitionSystem` | 位置、阵营、生命、owner、目标组件 | 只写 `ProjectileTargetComponent` | **允许：Projectile 目标 owner 的单一提交** | `confirmed` |

## 3. Projectile 当前读写与调度

### 3.1 读写集

`ProjectileAiMovementSystem` 的源码查询过滤只读取 Projectile 的行为选择和活动资格，辅助路径还读取：

- `AiBehaviorSelectionComponent`：行为目录键；
- `ProjectileDispositionStateComponent`：活动资格；
- `AiComponent`：共享 AI 绑定声明；
- `VelocityComponent`：无输出时的速度兜底；
- `IAiSnapshotProvider` 通过 contributors 读取位置、速度、追踪能力和目标事实；
- `IEntityRuntimeHandleResolver`：把实体身份转换为 Movement 请求目标句柄。

写入分为两条独立边界：

1. `ProjectileAiMovementSystem` 通过绑定当前 Node/Group/Plan 的 `MovementAccess` 提交
   `MovementIntent`；Movement owner 按优先级和来源等级裁决写入。

Projectile 只有 Movement 请求写入边界；验证项目固定了同 tick 请求安装和空间提交，当前迁移证据为
`confirmed`。

### 3.2 当前调度

生产服务器把目标获取和 `ProjectileAiMovementSystem` 放在 Preparation；Movement 生产者在各自节点
通过 RuntimeWrite 端口提交，SpatialSimulation 在同一 Simulation 段通过 RuntimeRead 读取最终值。
FreshReads/ProducedWrites 仍只表达同 tick 数据依赖，不因 RuntimeReads/RuntimeWrites 扩大。

## 4. 首批最小迁移组合

B1 采用以下最小边界：

```text
ProjectileAiMovementSystem
  读取：Projectile 活动/行为声明 + 一次性 AI 快照
  计算：共享 AI 行为
  输出：只进入 MovementAccess 的 Movement owner
  不写：MovementIntent、位置、速度、生命周期；不保存 Projectile AI 心跳状态

Projectile 没有额外 AI 心跳组件；AI 计算结果直接进入 Movement owner 的运行时访问端口。
```

这样保留“系统可读取多个组件”的已确认规则，同时删除没有生产消费者的 Projectile AI 心跳组件；
输出值只保留 Movement 目标速度。

该组合不改变以下 owner：

- `MovementAccess` 是 `MovementIntent` 的唯一逻辑写 owner；
- `SpatialSimulationCoordinatorSystem` 仍是位置/速度唯一写者；
- `ProjectileTargetAcquisitionSystem` 仍是目标锁定组件写者；
- Projectile 生命周期仍负责终止请求和实体销毁。

## 5. 不拆分项

- 不把每一个 contributor 拆成独立 ECS 系统。contributors 只产生计算局部事实，已经按来源域隔离，
  没有跨 tick 权威状态，也没有多个 owner 写入。
- 不把通用 `AiSnapshot` 变成 ECS 组件。它是调用内不可变值集合，继续由行为声明驱动。
- Movement 请求包装值和世界级请求队列已删除；生产者通过 `IMovementAccess.Write` 提交单一 Movement
  语义，运行时端口负责权限和确定性裁决。
- Projectile AI 不写 Projectile 状态、位置、速度或生命周期；它只使用 Movement owner 端口。

## 6. 未决风险

1. `ProjectileTargetComponent.Revision` 仍用于 Projectile 目标事实和验证；Movement 安装器不解释
   目标版本，避免把 Projectile 目标语义夹带进 Movement 请求。
3. NPC Combat 当前没有 Guide/Slime 的攻击生产者；未来新增攻击行为必须定义 Combat 请求类型，
   不得把攻击字段重新塞回 `NpcAiIntent`。

## 7. B0–B7 结论

B0 已满足：真实入口、读写集、owner、phase/barrier 和首批最小组合均有源码定位。B1/B2 已完成
Projectile 边界收窄：AI Movement 系统只读取行为选择与活动资格，使用调用内快照并只提交 Movement
请求；无消费者的 Projectile AI 心跳组件已删除；Projectile、NPC、调度和服务器回归均通过。

B3 已完成：`NpcAiIntent` 只携带 kind、phase 和行为状态槽；`NpcBehaviorStateSystem` 只写 NPC 状态，
`NpcMovementIntentSystem` 根据状态和当前运动事实调用 Movement owner。Guide/Slime 的跳跃冲量、追踪、
Idle/Wander 行为和网络投影验证通过。B4–B7 已完成 ComponentCatalog、协作组静态图、动态计划闭包、
RuntimeAccess 访问租约、Movement 优先级裁决和旧队列删除；RuntimeAccess contract、Projectile、NPC、
调度、GoldenProbe 与服务器构建均通过。NPC Combat 目前没有行为输出；后续 Combat AI 应单独产生
Combat owner 请求。
