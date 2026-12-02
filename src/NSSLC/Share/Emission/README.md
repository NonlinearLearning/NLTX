# Emission 发射域

这个目录是共享的**发射意图接缝**：来源域只回答"谁、在哪、射什么内容"，本域只保证
请求按 tick 入队与排空，不解析任何内容族。

## 三层职责

| 层 | 类型 | 职责 |
| --- | --- | --- |
| 意图 | `EmissionRequest` | 发射者句柄、内容 id 文本、绝对世界坐标 |
| 队列 | `EmissionQueueComponent` / `EmissionQueue` | 挂在专职世界级实体上的单例 tick 队列 |
| 排空 | `EmissionDrainSystem<TResult>` / `IEmissionDrainProcessor<TResult>` | 本 tick 按入队顺序排空，逐条保留目标域结果 |
| 落地 | `EmissionSpawnProcessor` / `EmissionDrainStatus` / `EmissionDrainResult` | 意图 → 通用 `EntitySpawnRequest`；逐条给出路由结果 |
| 来源 | `ItemUseEmissionSystem` / `ItemUseEmissionStatus` / `ItemUseEmissionResult` | 物品使用事实 → 发射意图，逐条给出路由结果 |

`EmissionRequest` 的三个字段都是自足的：不含速度（出生速度归内容定义）、不含碰撞体与尺寸
（几何属于实体定义，物理系统只消费）、不含寿命与免疫（属内容定义与属性域）。

## 物品使用接缝

`ItemUseEmissionSystem` 只读共享目录 `ItemUseCatalog` 与 Player 域发布的
`PlayerItemUseFactQueueComponent`，不读玩家状态、不碰库存。每条事实留下一条
`ItemUseEmissionResult`：

| 状态 | 含义 |
| --- | --- |
| `Enqueued` | 已入队，本 tick 由排空方转成生成请求 |
| `NoShootProfile` | 物品可以使用但不射击（内容没有 shoot 配置） |
| `UseUnknown` | 该物品没有使用内容定义（内容侧漏项） |
| `OwnerUnavailable` | 持有者已不在世界或缺少位置 |

被拒的物品使用事实（`PlayerItemUseOutcomeKind` 不等于 `Applied`）不产生任何发射意图，
也不产生结果行：那只是"玩家按了一下"，没有内容语义。

## 相位约束

队列**严格同 tick**：`Drain` 只返回本 tick 入队的请求，跨 tick 未排空的直接丢弃。
因此任何发射者必须与排空方处于同一相位，否则请求会落到一个永远不会被排空的 tick 上。

## 依赖方向

`Terraria.Share.Emission` 不引用任何非共享领域类型：内容 id 是文本，
内容 id → 实体定义 id 的映射由内容域实现只读 `IEmissionContentResolver` 给出。
生产里唯一的处理器 `EmissionSpawnProcessor` 在本域内，它只做三件事：查定义 id、
把发射者当归属、把发射者阵营当生成阵营，然后写通用 `EntitySpawnRequest`。
投射物、NPC 射击和链式弹共用这一条路，没有内容族专属处理器。

## 顺序约束

`EmissionDrain` 必须在同段内排在 `EntitySpawnRequest` 之前。三条队列都是严格本 tick 的：
生成排空先跑会让请求停在 `EntitySpawnQueueComponent` 里，下一次入队时被 `BeginTick` 清掉，
现象是"物品使用不生成弹体"而队列计数看起来正常。`GoldenProbe` 的
`emission-chain-closes-in-one-tick` 与 `Terraria.Projectile` 的
`reversed-order-strands-the-spawn-request` 各锁一半。
