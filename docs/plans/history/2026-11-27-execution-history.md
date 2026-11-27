# 历史执行与变更汇总：plans

> 本文件是 2026-11-27 文档整理后的系列历史事实源。原路径保留精简占位，已有链接继续有效；设计文档、当前进行中的计划与未闭合记录仍保留原文。

## 使用口径

- 每条记录保留原文件路径、日期、原状态和一条关键结论。
- `partial`、`failed`、`blocked`、`not-run` 等状态按原文保留，不因压缩而升级为完成。
- 需要恢复压缩前正文时，从 Git 历史取回对应原路径；本文件不替代当前设计文档。

## 记录

| 日期 | 原文件 | 原状态 | 关键结论 |
| --- | --- | --- | --- |
| 2026-09-17 | `plans/2026-09-17-liquid-flow-domain-split-implementation.md` | 文首未声明统一状态字段 | Architecture: Copy the current untracked liquid-flow source closure into the disposable branch, add a direct-compile executable verifier, and create LiquidFlowStateUpdateQuery. The System will validate input, evaluate the existing budget qu |
| 2026-09-19 | `plans/2026-09-19-evidence-import-relation-materialization-api.md` | 文首未声明统一状态字段 | Architecture: The pipeline is index-driven: each catalog entry is resolved through an explicit reader descriptor and context, never by recursively scanning report directories. A reader result is registered first; a separate relation materia |
| 2026-10-07 | `plans/2026-10-07-custom-ecs-to-arch-execution-plan.md` | draft；迁移尚未实施 | 用户已明确允许采用 Arch 时破坏当前 ECS 的兼容性。因此，本计划以 直接使用 Arch 原生存储与 API，退出自定义 ECS 框架 为目标。旧 C 类型、方法签名、构造参数、泛型编辑委托、查询返回形式及相关测试可以修改或删除。保留旧 EntityRuntime 外观、仿制全部 TryEdit/Match 契约或长期并存两个 ECS 后端，都不是完成条件。 |
| 2026-10-08 | `plans/2026-10-08-arch-l1-basic-game-components-execution-plan.md` | superseded-components-only；第 3.1 节的 68 个组件清单继续有效，其余运行迁移边界已由 2026-10-09 用户要求覆盖 | 用户要求仅保留本文件第 3.1 节的 68 个组件定义，移除清单外组件、全部系统及其他运行 |
| 2026-10-26 | `plans/2026-10-26-hostile-damage-combat-system-plan.md` | implemented；核心代码与本地端到端冒烟已完成，接入边界和剩余限制见文末 | 编写设计计划 完成敌对伤害计算的通用 Combat 系统 |
| 2026-11-08 | `plans/2026-11-08-ecs-command-buffer-commit-plan.md` | completed | 将实体创建、销毁、组件 Add/Remove/结构性 Set 统一表示为 tick 内命令，在明确的 Commit barrier 一次 playback。普通域内值写入仍由组件 owner 直接完成；CommandBuffer 不替代所有字段更新。 |
| 2026-11-08 | `plans/2026-11-08-ecs-entity-lifecycle-network-slot-plan.md` | completed | 让一个实体从 allocate/create 到 destroy/retire 的所有外部绑定具有同一生命周期：runtime handle、Arch entity、AI binding、NPC network slot/generation、session/player 关系和挂起事实都能被同步、幂等清理。 |
| 2026-11-08 | `plans/2026-11-08-ecs-scheduling-dependency-validation-plan.md` | completed | 把当前依赖注册列表位置和中文注释表达的顺序约束，提升为启动时可验证、运行时稳定的 phase 内依赖图。保留现有四 phase 和独立 system 的兼容顺序，不为了形式给所有系统强行声明依赖。 |
| 2026-11-08 | `plans/2026-11-08-ecs-thread-ownership-ingress-plan.md` | completed | 目标是让 Arch World 只有 ECS Tick 线程访问。网络线程只能把不可变原始事件写入线程安全 ingress；连接打开、完整帧、连接关闭都由 Preparation 阶段消费。 |
| 2026-11-22 | `plans/2026-11-22-outbound-tick-batch-execution-plan.md` | ／ 批次 ／ 目标 ／ 触及层 ／ 风险 ／ 状态 ／ | 把出站数据按“客户端是否需要每 tick 看到”分成两类，并让发送侧以 tick 批为切换单位： |
| 2026-11-25 | `plans/2026-11-25-projectile-content-composition-decomposition-plan.md` | ／ 状态 ／ complete（P0–P5 全部交付：快照、骨架与影子装配、单一入口、死值与派生收敛、不变量与错误面、读取器收口。验证：Terraria.Projectile 91 PASS / 0 FAIL、Terraria.Server.Lvcs PASS；五条判据全过。测试口径按用户指令收窄为「只写 10% 测试，正式代码不缩水」，见 §7.2） ／ | 唯一目标：把「一份投射物内容」从一个持有运行时组件实例的聚合改成一组按内容族切分、各自声明自己组件贡献的 section，装配退化为对 section 列表的顺序无关折叠。 |
| 未标日期 | `plans/network-message-registration/01-session-lifecycle.md` | 文首未声明统一状态字段 | 完成本类别 16 个消息的格式方向、会话阶段准入、handler/owner 接口和最小核心验收， |
| 未标日期 | `plans/network-message-registration/02-world-streaming.md` | 文首未声明统一状态字段 | 完成世界初始资料、区段快照、区段请求和加载确认的注册与权威路由。所有输出必须绑定 |
| 未标日期 | `plans/network-message-registration/03-player-state.md` | 文首未声明统一状态字段 | 完成本类别消息的唯一注册 owner、可信 Actor 映射和玩家状态/输入的命令与投影边界。 |
| 未标日期 | `plans/network-message-registration/04-entity-lifecycle.md` | 文首未声明统一状态字段 | 完成 Item/NPC/Projectile 相关 18 个消息的注册与领域 owner 映射。网络槽位、owner+identity、 |
| 未标日期 | `plans/network-message-registration/05-world-modification.md` | 文首未声明统一状态字段 | 把世界修改消息注册为经过权限、距离、边界、资源和版本校验的 Command；把服务端已提交 |
| 未标日期 | `plans/network-message-registration/06-inventory-commerce.md` | 文首未声明统一状态字段 | 完成容器、库存、装备、Buff 和经济消息的注册与权威 owner 边界。所有客户端请求都必须 |
| 未标日期 | `plans/network-message-registration/07-combat-results.md` | 文首未声明统一状态字段 | 执行模型：gpt-6-luna，reasoning=max |
| 未标日期 | `plans/network-message-registration/08-npc-world-events.md` | 文首未声明统一状态字段 | 完成 22 个 NPC/事件相关消息的分类注册和 owner 组合。NPC 快照/战斗由其他类别提供； |
| 未标日期 | `plans/network-message-registration/09-ui-social.md` | 文首未声明统一状态字段 | 完成 UI/社交/音效/调试消息的受控注册，保证表现包不修改权威模拟；调试命令只有显式 |
| 未标日期 | `plans/network-message-registration/10-netmodules-legacy.md` | 文首未声明统一状态字段 | 建立消息 82 NetModules 的唯一中央注册/准入/二级分派，并把未知、废弃和空语义包置于 |

记录数：**21**。
