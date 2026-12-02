# Lifetime

有限寿命能力记录实体还可参与模拟的 tick 数。内容或实体定义提供初始值，
`EntityLifetimeTickSystem` 逐 tick 推进状态；到期时，它向 `Share/Entity` 的统一终止队列
提交 `Expired` 请求，由实体终止提交系统完成销毁。

| 类型 | 路径 | 职责 |
| --- | --- | --- |
| `EntityLifetimeTickSystem` | 本目录 | 推进有限寿命并排队到期终止 |
| `LifetimeStateComponent` | `Component/` | 保存剩余寿命 tick |

这是有限寿命计时能力，与 `Share/Combat` 中 `LifeComponent` 表达的生命值不同；它不定义玩家或 NPC
的生存、死亡与复活状态。相关类型继续使用 `Terraria.Share.Entities` 命名空间。
