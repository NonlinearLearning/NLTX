# CR-2026-11-27：docs 设计文档与历史执行记录整合

文档 ID：CR-2026-11-27-DOCS-DESIGN-HISTORY-CONSOLIDATION  
状态：completed（仅文档整理）  
提出方式：用户对话  
提出日期：2026-11-27  
变更级别：moderate（文档结构与历史记录压缩）  
范围：`docs/` 下已完成或已归档的 CR、执行计划和 architecture 执行稿；组件/System 初期拆分目录的最终移除由配套的 [初期拆分文档移除 CR](CR-2026-11-27-remove-initial-server-decomposition.md) 承接。

## 1. 原始需求

> docs在下面只保留设计文档的完成一些过往历史例如执行计划 cr的这一些文件保留几行关键信息合将并系列的cr或执行计划在一起

本轮目标是让 `docs/` 以设计文档作为主要阅读入口，同时保留过去变更的日期、状态、关键结论和可恢复路径。

## 2. 处理口径

- 当前架构正文、当前仍在推进的计划、CR、未闭合缺陷、审计、研究和迁移账本继续保留原文。
- 已完成或已归档的历史记录在原路径改成精简入口，保留日期、原状态、关键结论和系列汇总链接。
- 原 CR 按 `docs/cr/history/2026-11-27-closed-change-history.md` 汇总；已移除的组件/System 初期拆分执行记录分别按 `docs/cr/history/2026-11-27-component-execution-history.md` 和 `docs/cr/history/2026-11-27-system-execution-history.md` 保留历史摘要；计划执行记录按 `docs/plans/history/2026-11-27-execution-history.md` 汇总；architecture 执行记录按 `docs/architecture/history/2026-11-27-execution-history.md` 汇总。
- 组件/System 初期拆分目录已按配套 CR 从工作树移除，历史摘要保留为不可点击的原路径记录；完整正文仍可从 Git 历史恢复。

## 3. 汇总范围

| 系列 | 压缩入口数量 | 汇总文档 |
| --- | ---: | --- |
| CR | 44 | [CR 历史汇总](history/2026-11-27-closed-change-history.md) |
| 组件拆分执行记录与实施计划 | 75 | [组件执行历史汇总](history/2026-11-27-component-execution-history.md) |
| System 分解执行记录与计划 | 20 | [System 执行历史汇总](history/2026-11-27-system-execution-history.md) |
| 通用执行计划与网络消息计划 | 21 | [计划历史汇总](../plans/history/2026-11-27-execution-history.md) |
| architecture 执行稿 | 5 | [architecture 执行历史汇总](../architecture/history/2026-11-27-execution-history.md) |
| **合计** | **165** | — |

## 4. 信息保留与降级规则

- 状态值按原文保留，`partial`、`failed`、`blocked`、`not-run` 不被改写成完成。
- 每条历史入口只保留一条主题结论，详细实现清单和逐命令验证从正文中移除，避免与设计文档重复。
- 当前设计文档不因“已有执行记录”而删除；初期服务器拆分设计的删除范围、原因和恢复方式以配套 CR 为准。
- 本轮只修改文档文件；不修改源码、测试、项目配置或构建输出。

## 5. 验证与回滚

- 已检查仍保留的历史入口、5 个可访问系列汇总文档和当前活动文档均存在；组件/System 初期拆分目录的删除清单与恢复方式见配套 CR。
- 已检查仍保留入口与汇总文档链接可达；已移除目录只在汇总表中保留原始路径文本，不作为当前链接。
- 未运行构建或测试；本轮不涉及可执行代码。
- 若需恢复任一历史正文，可用 `git show HEAD:<path>` 取回整理前版本；若需恢复初期拆分目录，按配套 CR 的回滚说明执行；本 CR 自身的回滚范围是本文件和仍保留入口的精简内容。
