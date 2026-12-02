# BasicAtom

本目录按能力分组管理可组合的基础实体状态。

| 能力 | 类型 | 职责 |
| --- | --- | --- |
| [`Cooldown`](Cooldown/README.md) | `CooldownComponent`、`CooldownKind`、`CooldownTickSystem` | 保存并逐 tick 推进实体冷却 |
| [`Lifetime`](Lifetime/README.md) | `LifetimeStateComponent`、`EntityLifetimeTickSystem` | 保存并逐 tick 推进有限实体寿命，到期时提交终止请求 |

相关类型继续使用 `Terraria.Share.Entities` 命名空间，目录调整不改变现有 API。
