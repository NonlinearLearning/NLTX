# CR-2026-11-26 聊天闭环（服务端侧）

## 背景

`Context/progress.md` 里"聊天系统真实客户端输入 → 全服显示未联调"这条长期未闭合，
本轮只做服务端侧：让真实客户端发来的文本模块帧按它**实际携带的语义**进入 Chat 域，并补上缺失的边界。
真实客户端连接与客户端侧改动按用户要求排除在本轮之外。

## 调查结论（源码证据）

客户端 `ChatMessage.Serialize`（`Terraria.Chat/ChatMessage.cs:29`）发送的是
`ChatCommandId`（`ChatCommandAttribute` 名字）加 `ChatMessage.Text`，而
`ChatCommandProcessor.CreateOutgoingMessage`（`ChatCommandProcessor.cs:82`）**已经在客户端剥掉了 `/` 前缀**。
因此 `/help` 到达服务端时是"命令名 `Help`、文本为空"。

改前服务端两处与之不符：

1. `ChatChannelRules` 只认 `Say`/`Party`，`Help`/`Playing`/`Roll` 被整包丢弃；
2. `ChatNetTextFrame.TryDecodeClientMessage` 要求 `text.Length > 0`，把空文本的合法命令帧判成坏帧。

结果是真实客户端的 `/help`、`/playing`、`/roll` 全部无声消失。

## 变更

| 文件 | 变更 | 协议影响 | 调度影响 |
| --- | --- | --- | --- |
| `src/NSSLC/Chat/System/ChatClientCommand.cs`（新） | 封闭枚举 `Say/Party/Help/Playing/Roll` | 无（进程内） | 无 |
| `src/NSSLC/Chat/System/ChatClientCommandRules.cs`（新，替代 `ChatChannelRules.cs`） | 命令名 → 意图；`ComposeLine` 把 `Help/Playing/Roll` 重建为 `/name` | 无 | 无 |
| `src/NSSLC/Chat/System/ChatNetTextFrame.cs` | 分类化解码：UTF-8 合法性、尾部字节、命令名长度、单串 4096 字节上限 | 复用 packet 82 / module 1，不改布局 | 无 |
| `src/NSSLC/Chat/System/ChatFrameRejection.cs`（新） | 8 个帧失败码，内部诊断码 | 无 | 无 |
| `src/NSSLC/Chat/System/ChatTextRules.cs` | 增加 `TryNormalize` 带 `ChatTextFailure`；控制字符数量上限 32 | 无 | 无 |
| `src/NSSLC/Chat/System/ChatRateLimiter.cs`（新） | 60 tick / 5 条，键为完整运行时句柄，有界 1024 发送者 | 无 | 无（域内私有状态，不进 ECS） |
| `src/NSSLC/Chat/System/ChatDiagnostics.cs`（新） | 9 个拒绝桶，逐请求互斥 | 无 | 无 |
| `src/NSSLC/Chat/Command/ChatMessageRequest.cs` | `ChatChannel` → `ChatClientCommand` | 无 | 无 |
| `src/NSSLC/Chat/ChatSystem.cs` | 命令名入口、限流、诊断计数、超长私有回绝 | 无 | 无（读写集未变） |
| `src/NSSLC.Network/Communication/Gameplay/GameCommunicationAdapter.cs` | 分类上报 `ecs.chat.rejected`；未知命令名按默认命令转发 | 无 | 无 |
| `Test/Terraria.Components/Terraria.Chat/Program.cs` | 补客户端命令名、空文本命令帧、坏帧分类、限流、超长 | — | — |
| `Test/NSSLC.Network/Terraria.Network.ChatLoopback/`（新） | 客户端字节 → ingress → 会话 → Chat → 投影 → 会话出站缓冲的闭环验证 | — | — |

`EcsServerRegistrationOrder` 的 48 键执行序与 `DataFlow` 读写声明**未改动**：
限流器与诊断计数是 `ChatSystem` 的私有字段，不引入新组件、不产生新调度边。

## 协议表

| 项 | 值 |
| --- | --- |
| message id | 82 `MessageID.NetModules`（未变） |
| module id | 1 `NetTextModule`（未变） |
| 客户端 → 服务端 | `ChatCommandId` 字符串 + `Text` 字符串，7-bit 长度前缀 + UTF-8 |
| 服务端 → 客户端 | `authorId(byte)` + `NetworkText(Literal)` + `R,G,B`（未变） |
| 兼容策略 | 不改布局；只放宽/收紧服务端对已有字段的解释。未知命令名按参考语义落到默认命令 `Say` |

## 验证

```
dotnet build src/NSSLC/Terraria.Components.csproj                 0 错误
dotnet build src/NSSLC.Network/NSSLC.Network.csproj               0 错误（2 条既有 CS0649 警告）
dotnet build src/NSSLC.Server/NSSLC.Server.csproj                 0 错误（19 条既有警告）
dotnet run --project Test/NSSLC.Network/Terraria.Network.ChatLoopback   29 PASS / 0 FAIL, exit 0
dotnet run --project Test/Terraria.Components/Terraria.Chat             35 PASS / 0 FAIL, exit 0
Test/ 全量 18 个项目                                           全部 exit 0
```

服务端启动冒烟（`src/World/科研.wld`，127.0.0.1:7777）：跑到 `ecs.server.ready` 后正常退出，
聊天接线不影响加载与 tick。

## 未闭合

- 真实客户端"输入 → 全服显示"联调（本轮按用户要求排除）。
- 玩家昵称：packet 4 布局不在参考 dump 内，`ChatSenderComponent.DisplayName` 仍为 `Player`。
- 作者字节恒为 255，需要"实体 → 玩家槽位"映射才能让客户端自己拼名字。
- 队伍频道未建模，`Party` 仍为明确私有回绝。
- 聊天历史未补发给新进服客户端。
