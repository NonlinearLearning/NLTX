# 历史执行与变更汇总：system-decomposition

> 本文件是 2026-11-27 文档整理后的系列历史事实源。原路径已随服务器初期拆分目录移除，表中保留原始路径、状态和关键结论；当前架构文档与未闭合记录继续保留原文。

## 使用口径

- 每条记录保留原文件路径、日期、原状态和一条关键结论。
- `partial`、`failed`、`blocked`、`not-run` 等状态按原文保留，不因压缩而升级为完成。
- 需要恢复原正文时，从 Git 历史取回对应原路径；本文件不替代当前设计文档。

## 记录

| 日期 | 原文件 | 原状态 | 关键结论 |
| --- | --- | --- | --- |
| 2026-09-17 | `plans/system-decomposition/2026-09-17-npc-damage-tracking-system-experiment-implementation-plan.md` | 文首未声明统一状态字段 | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-17 | `plans/system-decomposition/2026-09-17-player-combat-proc-domain-split-implementation-plan.md` | 文首未声明统一状态字段 | Architecture: PlayerCombatProcTickQuery receives an immutable value input and returns an immutable value result. PlayerCombatProcSystem.AdvanceTick is still the only component writer: it builds the input, calls the query, and commits every  |
| 2026-09-19 | `plans/system-decomposition/2026-09-19-system-decomposition-analysis-models-and-ai-tools-implementation-plan.md` | 文首未声明统一状态字段 | Architecture: 共享不可变模型和 provenance 继续位于 AnalysisEvidenceCatalog，Roslyn 静态事实分析位于新的 SystemDecomposition.Analysis，AI 工具位于 provider-neutral 的 SystemDecomposition.Ai，统一 CLI 负责显式范围、阶段 DAG、artifact 导入和报告发布。AI 只消费有界证据并输出带引用的候选设计，不直接修改源码、关系事实或最终验收状态。 |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-P05-player-progression-pets-minions-system-execution-plan.md` | draft | 围绕 P05 的可观察行为，在生产 System/API 组合中明确唯一状态 owner、调用/调度边界、失败与重复语义以及 persistence/network 适配。目标目录为 src/NSSLC。完成条件是对应行为测试经生产 owner 与完整组合运行并通过；组件文件存在、文档完成、局部 verifier 通过或编译成功不构成迁移成功。 |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-p06-player-combat-status-system-execution.md` | 文首未声明统一状态字段 | Execution state: partial-core-slice-verified |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-p07-player-mobility-system-implementation-plan.md` | ／ 验证状态 ／ not-run ／ | 目标是在保留旧行为与调用顺序的前提下，把 P07 行为逐步交给 proposed 的 PlayerArmorSetSystem 与 PlayerMobilitySystem，并为每个跨域状态指定唯一 writer 和明确的外部提交 owner。 |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-p13-npc-town-progression-system-execution.md` | partial-core-slice | designDocument: D:\\TRbackup\\NLTX\\docs\\plans\\system-decomposition\\2026-09-30-p13-npc-town-progression-system-design.md |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-p16-world-lifecycle-housing-metrics-execution-plan.md` | partial | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-version4-P12-npc-combat-network-damage-system-execution.md` | partial | designDocument: D:\TRbackup\NLTX\docs\plans\system-decomposition\2026-09-30-version4-P12-npc-combat-network-damage-system-design.md |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-version4-authoritative-P20-world-generation-actions-shapes-system-execution.md` | partial | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-30 | `plans/system-decomposition/2026-09-30-version4-p02-leashed-entity-system-execution.md` | partial-core-slice | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-30 | `system-decomposition/authoritative/2026-09-30-P14-npc-spawn-system-execution.md` | proposed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-30 | `system-decomposition/authoritative/2026-09-30-version4-authoritative-P10-player-input-control-system-execution.md` | draft | 文档 ID：EXECUTION-2026-09-30-AUTH-SYS-P10 |
| 2026-09-30 | `system-decomposition/execution/2026-09-30-authoritative-P03-mount-vehicle-system-execution.md` | 文首未声明统一状态字段 | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-30 | `system-decomposition/execution/2026-09-30-authoritative-P18-world-seeds-skyblock-system-execution.md` | partial-implementation | 完整 136 成员范围和 Version4 源码 hash 见设计文档及静态报告。CPG 查询基于只读 manifest 6d6bdf09a70e7b9ec3e22e5c4f32aa8d5f447f1a9bde5cd444b9d427a715a364；索引没有源码 snapshot ID，静态 complete 结果只覆盖选定 shard。 |
| 2026-09-30 | `system-decomposition/execution/2026-09-30-authoritative-P19-world-generation-execution-system-execution.md` | partial-core-implementation | 当前代码根为 src/NSSLC/Component/WorldSession/WorldGeneration。P19 state components 位于 Progress、Controller、Persistence、Options 等目录。WorldGenerationPassExecutionSystem 维护 plan/pass state 的开始、完成、失败和控制请求；本轮增加顺序结果提交、一个已激活 pass 的同步执行组合和通用 callback dispa |
| 2026-09-30 | `system-decomposition/execution/2026-09-30-version4-P08-player-environment-armor-system-execution.md` | partial-execution | P08 成员总表、Version4 source hash、CPG manifest 与已知缺口见来源 System 报告。完整参考项目 D:\TRbackup\无任何删减通过编译 的 TerrariaServer.sln 包含 TerrariaServer.csproj；项目 SHA-256 为 5F92BADA8F3774633FAFAB5502EB9EEFC6C7EDBC2F8ED562403574129C96C8C4，目标为 .NET Framework 4.0、x8 |
| 2026-09-30 | `system-decomposition/execution/2026-09-30-version4-P09-player-inventory-equipment-system-execution.md` | partial-loadout-visibility-network-composition | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-30 | `system-decomposition/execution/2026-09-30-version4-authoritative-P17-world-terrain-biomes-genvars-system-execution.md` | not-run | 本计划规定把 P17 的 14 个叶子组、146 个成员按唯一 owner、受控 API 和生成 session |
| 未标日期 | `system-decomposition/execution/authoritative-P04-player-lifecycle-interaction.md` | proposed-plan | evidenceStatus: partial |

记录数：**20**。
