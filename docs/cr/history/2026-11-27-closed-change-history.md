# 历史执行与变更汇总：cr

> 本文件是 2026-11-27 文档整理后的系列历史事实源。原路径保留精简占位，已有链接继续有效；设计文档、当前进行中的计划与未闭合记录仍保留原文。

## 使用口径

- 每条记录保留原文件路径、日期、原状态和一条关键结论。
- `partial`、`failed`、`blocked`、`not-run` 等状态按原文保留，不因压缩而升级为完成。
- 需要恢复压缩前正文时，从 Git 历史取回对应原路径；本文件不替代当前设计文档。

## 记录

| 日期 | 原文件 | 原状态 | 关键结论 |
| --- | --- | --- | --- |
| 2026-09-12 | `cr/component-decomposition/CR-2026-09-12-version4-authoritative-partition-session-cleanup.md` | scheduled | 为 Build/Tools/Invoke-Version4AuthoritativePartitionSession.ps1 新增显式 |
| 2026-09-12 | `cr/component-decomposition/CR-2026-09-12-version4-non-authoritative-partition-session-cleanup.md` | scheduled | 为 Build/Tools/Invoke-Version4NonAuthoritativePartitionSession.ps1 增加显式 |
| 2026-09-12 | `cr/component-decomposition/CR-2026-09-12-version4-non-authoritative-session-rebind.md` | scheduled | 允许 P12 非权威组件实施任务在旧 runner session 已失败、且第二轮文档仍绑定旧 session |
| 2026-09-18 | `cr/CR-2026-09-18-docs-md-structure-reorganization.md` | accepted | 不存在实际文件的目录不创建；已有分区目录和审查轮次目录在所属领域下原样保留，以免 |
| 2026-09-19 | `cr/CR-2026-09-19-system-decomposition-partition-task-layout.md` | accepted | 初期 System 分区报告目录已随早期服务器拆分文档移除；历史删除范围见 CR-2026-11-27。 |
| 2026-10-02 | `cr/CR-2026-10-02-world-load-standard-api.md` | accepted（文档范围） | 每个需要从世界存档恢复状态的 System 实现标准加载 API，并声明自己消费的强类型数据 section、版本范围及必需/可选策略。协调器所需的 API 清单在构建阶段自动收集并生成直接调用目录；实际加载时，协调器按生成目录自动调用 API。API 统一生命周期、结果、依赖声明及错误处理语义，但每个 owner 保持自己的强类型输入与权威 Store 写入边界。 |
| 2026-10-05 | `cr/CR-2026-10-05-normal-game-protocol.md` | accepted；已归档并排入下一迭代。尚未实现。 | 目标是在当前 Pocket 协议版本及真实客户端源码 |
| 2026-10-08 | `cr/CR-2026-10-08-arch-a8-old-ecs-cleanup.md` | partial；A8 零引用清理已执行，生产消费者仍存在的 facade 保留 | 静态引用审计确认 ComponentStore<TComponent 与 IComponentStore 没有生产调用者，已从 |
| 2026-10-08 | `cr/CR-2026-10-08-arch-remove-remaining-custom-ecs.md` | completed（源码与受影响生产项目编译闭包已完成；运行验收按用户要求未执行） | 静态审计确认自造 ECS 的通用组件访问层已经删除： |
| 2026-10-09 | `cr/CR-2026-10-09-components-only-cleanup.md` | completed-components-only | 第 3.1 节的 6 个 L0 和 62 个 L1 类型为唯一组件清单，移除清单外组件、删除全部系统、 |
| 2026-10-13 | `cr/CR-2026-10-13-projectile-attributes.md` | 文首未声明统一状态字段 | 按用户要求实现 ProjectileAttributeComponent，合并射弹的附魔限制和已反射标记。 |
| 2026-10-20 | `cr/CR-2026-10-20-ignore-communication-version.md` | completed | 文档 ID：CR-2026-10-20-IGNORE-COMMUNICATION-VERSION |
| 2026-10-21 | `cr/CR-2026-10-21-worldfile-326-write.md` | implemented; acceptance partially verified | Document ID: CR-2026-10-21-WORLDFILE-326-WRITE |
| 2026-10-23 | `cr/CR-2026-10-23-general-inventory.md` | 文首未声明统一状态字段 | 批次：共享状态模型 → Arch 交互系统 → 文档 → 源码交付记录 |
| 2026-10-23 | `cr/CR-2026-10-23-life-component-boundary.md` | 文首未声明统一状态字段 | 提出时间：2026-10-23（Asia/Shanghai） |
| 2026-10-23 | `cr/CR-2026-10-23-world-api-world-system.md` | 文首未声明统一状态字段 | 混合方案的定义：Arch World 管理实体、世界交互能力、交互请求和结果；专用分块世界存储 |
| 2026-10-25 | `cr/CR-2026-10-25-player-state-ownership.md` | 已落实到共享组件设计和 Player Arch 系统 | 范围：NSSLC Player、Inventory、Attributes 和 Combat 的组件边界 |
| 2026-10-26 | `cr/CR-2026-10-26-attribute-combat-effects.md` | implemented | AttributeSetComponent 是 Player、NPC、Projectile 共用的数值来源。新增元素、暴击、护盾、 |
| 2026-10-26 | `cr/CR-2026-10-26-hostile-damage-combat.md` | accepted；用户明确要求执行既有设计计划 | 将当前 Projectile 专用伤害链逐步收敛为 Player、NPC、Projectile 可复用的本地 Combat 伤害 |
| 2026-10-26 | `cr/CR-2026-10-26-projectile-attributes-boundary.md` | 文首未声明统一状态字段 | Projectile 只处理穿透/免疫/终止的边界这些移动到属性系统计算 |
| 2026-11-22 | `cr/CR-2026-11-22-arch-design-only.md` | completed | 用户要求"去掉 architecture 中非设计信息"，并在方案确认中选定"移出而非删除"。 |
| 2026-11-22 | `cr/CR-2026-11-22-diagnostics-to-infrastructure.md` | completed | 用户要求「Diagnostics 移动到 NSSLC.Infrastructure」。本轮把 src/NSSLC/Diagnostics/ 整体 |
| 2026-11-22 | `cr/CR-2026-11-22-docs-cleanup-and-merge.md` | completed | 用户要求"删除一些文档、整理一些文档，将多个文档合并到一个文档保留精简信息"，并从审计给出的 |
| 2026-11-22 | `cr/CR-2026-11-22-npc-sync-outbound-priority.md` | completed | 史莱姆在服务端权威模式下持续抖动。用户给出的判断是：出站队列里 Tile 更新包挤压 NPC 同步包， |
| 2026-11-22 | `cr/CR-2026-11-22-nsslc-domain-directory-flatten.md` | completed | 用户要求把 Share 和 Chat 等域移到 NSSLC 下，并选择「全部领域都上移，删除 |
| 2026-11-22 | `cr/CR-2026-11-22-nsslc-ecs-role-directory-layout.md` | completed | 用户要求：在 src/NSSLC/ 下移除 Model 这类职责文件夹命名风格，忽略 Communication |
| 2026-11-22 | `cr/CR-2026-11-22-project-file-organization-split.md` | completed | 把 Context/架构约束/ECS文件组织设计约束.md 中治理仓库与项目层落位的正文拆到新文件 |
| 2026-11-22 | `cr/CR-2026-11-22-remove-docs-index.md` | completed | 用户直接要求"去掉整个文档的索引""去掉索引 md 文件"，并在范围确认中选定删除全部 5 个索引/管理 |
| 2026-11-23 | `cr/CR-2026-11-23-entity-spawn.md` | completed | 用户要求：把 NpcSpawn 改为 EntitySpawn，同时修改该域下的文件命名和文档相关信息。 |
| 2026-11-23 | `cr/CR-2026-11-23-nsslc-share-layer-restore.md` | completed | 用户要求：检查 git 历史，把「对应 Share 下的文件夹」移动到 |
| 2026-11-23 | `cr/CR-2026-11-23-world-semantic-subdomains.md` | completed | 用户要求：把 NpcSpawn、Session、TileEntity 三个领域移动到 World，并使用组件系统的 |
| 2026-11-24 | `cr/CR-2026-11-24-arch-constraints-dir-rename.md` | completed | 用户要求：把 Context\架构设计 改为架构约束。本轮只改目录名和指向它的路径引用，不新增、 |
| 2026-11-24 | `cr/CR-2026-11-24-broken-folder-path-repair.md` | completed | 用户要求：「修复断裂的文件夹路径」。修复对象是指向已不存在目录或文件的路径引用，即按链接 |
| 2026-11-24 | `cr/CR-2026-11-24-constraints-dir-rename.md` | completed | 用户要求：把 D:\TRbackup\NLTX\Context\约束 改为项目约束。本轮只改目录名和指向它的路径引用， |
| 2026-11-24 | `cr/CR-2026-11-24-constraints-drift-sync.md` | ／ 状态 ／ 已实施 ／ | 覆盖审计中的 A 类（已失效）与 B 类（代码已深化）共 13 条；D 类（需人工确认）一律不动。 |
| 2026-11-24 | `cr/CR-2026-11-24-domain-constraints-to-docs-architecture.md` | completed | 用户要求：把 物品载荷与双宿主设计约束 移到 docs 下的文件夹；随后补充 ECSEntity组织设计约束 |
| 2026-11-24 | `cr/CR-2026-11-24-projectile-docs-consolidation.md` | completed | 用户要求整合 Projectile 设计文档与缺陷记录。本 CR 覆盖三件事： |
| 2026-11-25 | `cr/CR-2026-11-25-lvcs-contract-relocation.md` | completed（源码、消费方与文档同步完成；三个受影响项目与验证项目 0 警告 0 错误） | 文档 ID：CR-2026-11-25-LVCS-CONTRACT-RELOCATION |
| 2026-11-26 | `cr/CR-2026-11-26-dag-graph-file-split.md` | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 原状态：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 原状态：原状态：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见 | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 原状态：- 状态：已作废（2026-11-26 整个 Registration/Dag/ 目录已删除）→ 见；关键结论：- 原状态：原状态：- 状态：已作废（2026-11-26 整个 Regis |
| 2026-11-26 | `cr/CR-2026-11-26-dag-order-dependency-design.md` | 文首未声明统一状态字段 | 关键结论：关键结论：关键结论：关键结论：- 关键结论：- 关键结论：- 原状态：／ 状态 ／ 已作废（2026-11-26 移除：图与接线删除，算法模块保留但零消费者）→ 见 CR-2026-11-26-dag-removal；原状态：已接入生产 ／ |
| 2026-11-26 | `cr/CR-2026-11-26-dag-removal.md` | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已落地；／ 文件 ／ 状态 ／；关键结论：- 原状态：- 状态：已落地；／ 文件 ／ 状态 ／；关键结论：- 原状态：原状态：- 状态：已落地；／ 文件 ／ 状态 ／ | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已落地；／ 文件 ／ 状态 ／；关键结论：- 原状态：- 状态：已落地；／ 文件 ／ 状态 ／；关键结论：- 原状态：原状态：- 状态：已落地；／ 文件 ／ 状态 ／ |
| 2026-11-26 | `cr/CR-2026-11-26-dag-schedule-compiler.md` | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关键结论：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关键结论：- 原状态：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关键结论：- 原状态：原状态：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关键结论：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除， | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关键结论：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关键结论：- 原状态：- 状态：已作废（2026-11-26 按指令移除：Registration/Dag/ 与 Program.cs 接线均已删除，；关 |
| 2026-11-26 | `cr/CR-2026-11-26-ecs-dag-executor-move.md` | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；／ 悬空项 ／ 规模 ／ 状态 ／；关键结论：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；关键结论：- 原状态：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；／ 悬空项 ／ 规模 ／ 状态 ／；关键结论：- 原状态：原状态：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；／ 悬空项 ／ 规模 ／ 状态 ／；关键结论：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6） | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；／ 悬空项 ／ 规模 ／ 状态 ／；关键结论：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；关键结论：- 原状态：- 状态：已落地（依赖该项目可编译；Program.cs 的 DAG 接线未恢复，见 §6）；／ 悬空项 ／ 规模 ／ 状态 ／；关键结论：- 原状态：原状态：- 状态 |
| 2026-11-26 | `cr/CR-2026-11-26-enum-system-keys.md` | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 原状态：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 原状态：原状态：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废） | 原状态：原状态：原状态：原状态：原状态：原状态：原状态：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 原状态：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 原状态：原状态：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废）；关键结论：- 状态：已落地（枚举部分仍然有效；图与接线部分已作废） |

记录数：**44**。
