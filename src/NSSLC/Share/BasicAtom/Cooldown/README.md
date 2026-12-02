# Cooldown

冷却能力按实体组件组合使用，由调用方通过 `CooldownComponent.Start(kind, durationTicks)`
提供时长。`CooldownTickSystem` 每个服务器 tick 推进剩余时间，并移除已到期的计数。

| 类型 | 路径 | 职责 |
| --- | --- | --- |
| `CooldownTickSystem` | 本目录 | 推进冷却计数 |
| `CooldownComponent` | `Component/` | 保存各类冷却剩余 tick |
| `CooldownKind` | `System/` | 标识 `Potion`、`Restoration`、`Mushroom` 冷却类别 |

相关类型继续使用 `Terraria.Share.Entities` 命名空间，目录移动不改变现有 API。
