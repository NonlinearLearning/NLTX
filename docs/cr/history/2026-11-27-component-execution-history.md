# 历史执行与变更汇总：component-decomposition

> 本文件是 2026-11-27 文档整理后的系列历史事实源。原路径已随服务器初期拆分目录移除，表中保留原始路径、状态和关键结论；当前架构文档与未闭合记录继续保留原文。

## 使用口径

- 每条记录保留原文件路径、日期、原状态和一条关键结论。
- `partial`、`failed`、`blocked`、`not-run` 等状态按原文保留，不因压缩而升级为完成。
- 需要恢复原正文时，从 Git 历史取回对应原路径；本文件不替代当前设计文档。

## 记录

| 日期 | 原文件 | 原状态 | 关键结论 |
| --- | --- | --- | --- |
| 2026-09-02 | `plans/component-decomposition/2026-09-02-project-code-standards-implementation.md` | 文首未声明统一状态字段 | Architecture: 入口文档只保存总原则、加载协议、任务映射、优先级和最低门禁；主题文档按边界、纯计算、依赖、状态、ECS、command、一致性、异步和验证拆分。主题文档使用统一结构，并通过相对链接互相引用；不修改源代码。 |
| 2026-09-04 | `plans/component-decomposition/2026-09-04-all-component-split-implementation.md` | 文首未声明统一状态字段 | 目标： 按已批准的全量 ECS 组件拆分设计，收敛 Simulation 中的重复/混合状态，补齐 Player、NPC、Projectile、Input/Movement、Item 和关系边界，并保持现有行为与协议兼容。 |
| 2026-09-04 | `plans/component-decomposition/2026-09-04-component-field-inventory.md` | 文首未声明统一状态字段 | 本清单是 2026-09-04-all-component-split-implementation.md 的 Task 1 证据。 |
| 2026-09-04 | `plans/component-decomposition/2026-09-04-root-src-component-split-implementation.md` | 文首未声明统一状态字段 | Architecture: 每个有独立状态所有权的领域拥有一个非空 net10.0 类库；跨实体引用统一由 |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-fishing-and-catch-simulation-component-code-draft.md` | 所有新增 Component 和未确认支撑类型均标注 status: proposed；当前已有类型只在映射说明中复用，不在本文重复定义。 | 本文件把既有 Component-only Design 转换为接近实际 C 文件的声明草案。本文档中的代码块只用于评审字段形状、访问修饰符、默认值、只读派生属性和不变量边界；它们不是已经创建的 .cs 文件，也不是可直接替换当前实现的完整代码。 |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-leashed-entity-simulation-component-code-draft.md` | /// status: proposed | 本文件只描述 Component 的代码形状、字段、派生属性和类型引用，不是实现提交，也不替换原 Component Design。代码块中的 status: proposed 是每个类型的强制状态标签：在 owner、类型边界和恢复/网络语义完成整合前，不得把它们视为已建立的 authoritative component。 |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-liquid-simulation-component-code-draft.md` | not-run | subsystemId: LiquidSimulation |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-npc-and-town-simulation-component-code-draft.md` | // status: proposed | 本文件是面向 C 实现者的组件代码草案。代码块尽量采用接近实际项目的命名空间、类型和字段形式，但不是可直接编译的提交物；所有 status: proposed 或 status: partial 的类型都必须经过 owner、值对象和项目引用裁决后才能落入 .cs 文件。 |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-player-gameplay-component-code-draft.md` | 文首未声明统一状态字段 | 本文档把 Component-only Design 转换成面向 C 实现的最小数据结构草案。每个代码块对应一个候选 .cs 文件和一个核心公共类型，代码块只保存组件状态，不实现行为。 |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-spatial-simulation-component-code-draft.md` | created-under-src | subsystemId: SpatialSimulation |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-spawn-lifecycle-and-loot-component-code-draft.md` | 8 个 canonical Component 都以 status: proposed 对待；代码中的 proposed 注释是设计状态，不是运行时标记。 | 本文件把 Version4 Spawn Lifecycle and Loot Component-only Design 收敛为可落地的 C 组件代码草案。 |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-world-calendar-and-event-orchestration-component-code-draft.md` | build-passed-no-tests | draftStatus: implemented-code-contract |
| 2026-09-05 | `component-decomposition/archive/review-round-1/design/2026-09-05-version4-world-interaction-and-structures-component-code-draft.md` | not-run | subsystemId: WorldInteractionAndStructures |
| 2026-09-05 | `plans/component-decomposition/2026-09-05-item-container-commerce-components-implementation.md` | 文首未声明统一状态字段 | docs/Version4物品容器与经济事务组件设计.md in src/Items. |
| 2026-09-05 | `plans/component-decomposition/2026-09-05-player-gameplay-components-implementation.md` | 文首未声明统一状态字段 | 本次将《Version4 玩家玩法与能力系统组件字段设计》 |
| 2026-09-05 | `plans/component-decomposition/2026-09-05-spatial-motion-contact-components-implementation.md` | 文首未声明统一状态字段 | collision, and liquid decomposition without duplicating existing authoritative |
| 2026-09-05 | `plans/component-decomposition/2026-09-05-version4-all-subsystem-discovery-new-session-guide.md` | ／ NLTX 状态 ／ confirmed 要求当前 NLTX 有权威状态、执行链和 focused verifier；partial 为模型或局部路径存在但未闭合；missing 为无权威模型或仅内容/表现元数据；excluded 必须写明所属或排除原因。旧报告状态不可直接沿用。 ／ | 完成一份以 D:\TRbackup\Version4 为唯一全量覆盖基线的子系统审查。交付物不是把 |
| 2026-09-05 | `plans/component-decomposition/2026-09-05-world-generation-biome-ecology-components-implementation.md` | 文首未声明统一状态字段 | Architecture: Keep persistent world identity, world rules, generation lifecycle, ecology scheduling, and town housing state in separate mutable component types. Keep SceneSnapshot out of this implementation because the approved design expli |
| 2026-09-06 | `component-decomposition/archive/review-round-1/design/2026-09-06-version4-combat-and-status-component-code-draft.md` | proposed-evolution | 本文件把现存的 Component-only Design 转换为接近实际 C 文件的代码组件草案。本轮已将对应的组件骨架写入 src/，但代码块和源码都只表达字段/值对象边界，不表示可以直接替换当前实现或已经完成运行时迁移。 |
| 2026-09-06 | `component-decomposition/archive/review-round-1/design/2026-09-06-version4-death-penalty-and-revenge-component-code-draft.md` | implemented | subsystemId: DeathPenaltyAndRevenge |
| 2026-09-06 | `component-decomposition/archive/review-round-1/design/2026-09-06-version4-item-container-and-economy-component-code-draft.md` | ／ implementationStatus ／ not-created ／ | 路径组织，但本文件没有创建任何 .cs 文件，也没有声明这些片段已经通过编译。 |
| 2026-09-06 | `component-decomposition/archive/review-round-1/design/2026-09-06-version4-world-generation-and-ecology-component-code-draft.md` | not-run | 本文把 WorldGenerationAndEcology Component Design 转换为接近实际 C 源码的组件草案。 |
| 2026-09-06 | `component-decomposition/archive/review-round-1/design/2026-09-06-version4-world-session-component-code-draft.md` | partial | designId: WS.CODE-DRAFT.2026-09-06 |
| 2026-09-06 | `plans/component-decomposition/2026-09-06-version4-member-migration-ledger-implementation.md` | 文首未声明统一状态字段 | 状态：已被当前设计和工具实现取代。 本文保留原实施推演作为历史记录；当前执行入口是 |
| 2026-09-06 | `plans/component-decomposition/2026-09-06-version4-world-session-component-implementation.md` | 文首未声明统一状态字段 | Architecture: 采用用户选择的方案 A：不迁移 dome、不重构全部 WorldSession 领域，保留现有 WorldSessionComponents.cs 中非目标的事件进度和刷怪压力类型。由于仓库要求一个核心公开类型对应一个同名文件，6 个实际 Component 和新增值类型落在 src/WorldSession/ 的同名文件中；WorldSessionComponents.cs 只保留兼容性 legacy 类型，移除会与 canonical 类型重复 |
| 2026-09-06 | `plans/component-decomposition/2026-09-06-world-generation-ecology-code-components-implementation.md` | 文首未声明统一状态字段 | 来源变更：CR-2026-09-06-world-generation-ecology-code-implementation |
| 2026-09-07 | `plans/component-decomposition/2026-09-07-version4-field-property-inventory-tool-implementation.md` | 文首未声明统一状态字段 | Architecture: Keep Roslyn scanning and Markdown projection separate. The existing Version4MemberMigrationScanner produces the source snapshot; a new PowerShell generator validates that snapshot, excludes files whose stem ends in uppercase I |
| 2026-09-09 | `plans/component-decomposition/2026-09-09-non-authoritative-fine-subsystem-split-implementation.md` | 文首未声明统一状态字段 | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-09 | `plans/component-decomposition/2026-09-09-version4-authoritative-fine-subsystem-split-implementation.md` | 文首未声明统一状态字段 | Architecture: Add a dedicated authoritative PowerShell generator and verifier. The generator reads the authoritative inventory, uses the current authoritative fine report as a membership seed for unchanged groups, and applies deterministic  |
| 2026-09-09 | `plans/component-decomposition/2026-09-09-version4-non-authoritative-top12-peer-refinement-implementation.md` | 文首未声明统一状态字段 | Architecture: Keep the existing baseline/second/third/fourth lineage and add a narrow fifth-level mapping layer. Retire exactly 12 fourth-level peers, map each member to one of two path/type/family children, and render nested lineage explic |
| 2026-09-09 | `plans/component-decomposition/2026-09-09-version4-non-authoritative-top30-full-refinement-implementation.md` | 文首未声明统一状态字段 | Preserve unrelated worktree changes. This change updates the deterministic report pipeline and |
| 2026-09-09 | `plans/component-decomposition/2026-09-09-version4-non-authoritative-top30-peer-refinement-implementation.md` | 文首未声明统一状态字段 | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-10 | `plans/component-decomposition/2026-09-10-version4-non-authoritative-top13-peer-refinement-implementation.md` | 文首未声明统一状态字段 | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P01-liquid-wiring-spatial-death-teleport-component-execution.md` | in-progress | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P02-leashed-entity-component-execution.md` | in-progress | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P03-mount-vehicle-component-execution.md` | failed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P04-player-lifecycle-interaction-component-execution.md` | in-progress | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P05-player-progression-pets-minions-component-execution.md` | failed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P06-player-combat-status-component-execution.md` | failed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P07-player-mobility-component-execution.md` | failed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P08-player-environment-armor-component-execution.md` | in-progress | 本文档描述 P08 的组件拆分实施顺序、路径、依赖、迁移兼容和验证计划。System、Query、Command、Adapter 和 Projection 仍不在本任务范围内；C01 组件源码已保存，其余组件按 checkpoint 顺序实施。本执行记录必须与设计文档的 checkpoint metadata 同步保存；完成一个检查点前不得开始下一个。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P09-player-inventory-equipment-component-execution.md` | failed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P10-player-input-control-component-execution.md` | blocked | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P12-npc-combat-network-damage-component-execution.md` | in-progress | 当前会话 dec7d02830c14d7bbba328dc0317cef3 已将以下纯状态单元写入 src/Npc： |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P15-projectile-component-execution.md` | in-progress | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P16-world-lifecycle-housing-metrics-component-execution.md` | failed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-P19-world-generation-execution-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-p11-player-presentation-derived-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-p13-npc-town-progression-component-execution.md` | in-progress | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-p14-npc-spawn-eligibility-component-execution.md` | planned | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-p17-world-terrain-biomes-genvars-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-p18-world-seeds-skyblock-definitions-component-execution.md` | in-progress | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/2026-09-11-version4-p20-world-generation-actions-shapes-component-execution.md` | blocked | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P01-world-session-runtime-component-execution.md` | completed (src2-only implementation checkpoint) | 原计划目标按领域优先和一文件一个核心公开类型落地到 src2；下表保留角色、边界和兼容意图，实际文件清单见“当前执行状态”： |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P02-world-environment-events-component-execution.md` | completed (src2-only Component implementation checkpoint) | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P03-world-generation-dungeons-component-execution.md` | planned | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P04-world-tiles-storage-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P05-spatial-motion-physics-component-execution.md` | completed (src2-only implementation checkpoint) | 输入报告包含 119 条成员（99 field、20 property），SHA-256 为 b944441d92d5103f218b766a3e354200794528a19e65a862e44c2b40a36f1196。以下嵌套目录和文件仍是 proposed 生产边界，不应视为生产 src 已存在；本轮实际 src2 文件集中在后面的 implementation record。生产接入仍需先由 integration-review 解决 owner/blocking- |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P06-entity-lifecycle-attribution-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P07-combat-status-effects-component-execution.md` | planned | 本文记录非权威实施会话的增量 checkpoint。尚未完成的目标文件和类型仍为 proposed；已记录的 src2 文件仅表示本会话已保存的 focused implementation slice，不表示当前 NLTX 已完成迁移、行为等价、网络闭合、持久化闭合或跨分区 owner 裁决。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P08-player-input-gameplay-component-execution.md` | planned | 本文是 P08 的实施记录与后续计划。剩余目标文件、类型、System、Query、Command、Adapter 和 Projection 均为 proposed；全部 26 个组件单元已保存到 src2。生产项目和 verifier 项目已完成串行构建，但现有 verifier 在 Equipment 非 Component 断言处失败，尚未完成行为等价验证。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P09-item-inventory-containers-component-execution.md` | completed (src2-only implementation checkpoint) | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P10-economy-crafting-fishing-loot-component-execution.md` | completed (Component-only scope correction) | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P11-npc-town-bestiary-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P12-content-definitions-catalogs-component-execution.md` | planned | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P13-network-protocol-session-component-execution.md` | completed (src2-only Component implementation checkpoint) | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P14-persistence-recovery-configuration-component-execution.md` | completed | 本文件源自后续实施计划；当前 checkpoint 记录本 session 已实际完成的 Component 落地和构建结果。除明确列出的 Component 外，其他 proposed 文件未创建，迁移整体、行为等价及最终跨分区 owner 裁决均未完成。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P15-external-platform-boundaries-component-execution.md` | completed | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `component-decomposition/review-round-2/non-authoritative/2026-09-11-version4-non-authoritative-P18-map-camera-rendering-component-execution.md` | planned | 保留该历史条目的主题与原状态，详细执行过程见 Git 历史。 |
| 2026-09-11 | `plans/component-decomposition/2026-09-11-version4-authoritative-partition-session-implementation.md` | 文首未声明统一状态字段 | authoritative partition report, executes a caller-supplied command, and records a recoverable result. |
| 2026-09-11 | `plans/component-decomposition/2026-09-11-version4-authoritative-partition-session-lock-semantics-change.md` | 文首未声明统一状态字段 | runner 新增 Claim、ClaimNext、Complete、Fail、Abandon 动作； |
| 2026-09-12 | `plans/component-decomposition/2026-09-12-version4-authoritative-partition-session-cleanup-implementation.md` | 文首未声明统一状态字段 | for a known authoritative partition and makes it claimable again. |
| 2026-09-16 | `plans/component-decomposition/2026-09-16-roslyn-called-functions-implementation.md` | 文首未声明统一状态字段 | splitting skill for the complete Version4 source tree. |
| 2026-09-16 | `plans/component-decomposition/2026-09-16-roslyn-function-body-cleanup-implementation.md` | 文首未声明统一状态字段 | Architecture: A net10.0 class library owns deterministic snapshotting, syntax rewriting, parallel file processing, atomic writes, and manifest records. A thin CLI and PowerShell launcher provide safe execution defaults for the skill. A stan |
| 2026-09-16 | `plans/component-decomposition/2026-09-16-roslyn-project-variable-dataflow-implementation.md` | 文首未声明统一状态字段 | Architecture: A standalone console project under the skill's scripts/ProjectDataflowAnalyzer directory uses MSBuildLocator and MSBuildWorkspace to preserve the Version4 net40 project context. It enables Roslyn concurrent compilation, indexe |

记录数：**75**。
