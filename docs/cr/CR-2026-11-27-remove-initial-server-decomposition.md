# CR-2026-11-27：移除服务器初期 Component/System 拆分文档

**文档 ID**：CR-2026-11-27-REMOVE-INITIAL-SERVER-DECOMPOSITION  
**状态**：completed  
**提出方式**：用户对话  
**提出日期**：2026-11-27  
**变更级别**：major（大批量历史设计文档删除与引用收敛）  
**范围**：`docs/` 下名称为 `component-decomposition` 或 `system-decomposition` 的全部目录树。

## 1. 原始需求

> 检查component-decomposition和system-decomposition都是系统初期的拆分文件和设计是否可以移除了,目前项目的进度
>
> 这些设计是为了服务器初期服务的。
>
> 全部移除把

## 2. 变更目的

这些文档服务于服务器初期的 ECS 组件拆分、System 分区和早期执行计划。当前生产源码已经形成独立的
Component/System 边界，调度、实体创建、物品、战斗、投射物和网络链路已有新的架构文档、计划、CR、
审计和验证项目承载。旧拆分目录退出当前开发入口并从工作树移除。

## 3. 删除范围

执行前清点：

| 路径 | 文件数 | 说明 |
| --- | ---: | --- |
| `docs/component-decomposition/` | 238 | 初始组件基线、轮次设计、执行记录及现有历史汇总入口 |
| `docs/system-decomposition/` | 58 | 初始 System 分区任务、报告、设计、执行记录及现有历史汇总入口 |
| `docs/plans/component-decomposition/` | 44 | 初始组件拆分实施计划 |
| `docs/plans/system-decomposition/` | 34 | 初始 System 拆分实施计划 |
| `docs/cr/component-decomposition/` | 3 | 初始分区会话清理与重绑定 CR |
| **合计（含随后移出的两份历史汇总）** | **377** | — |

两份 2026-11-27 尚未提交的执行历史汇总移到 `docs/cr/history/` 后保留；实际从原目录删除 **375 个文件**，源目录和同名目录全部删除。

## 4. 影响处理

- 删除活动文档和历史文档对这些目录的直接引用；保留历史 CR 中“曾经存在”的事实描述，但不留下可点击的悬空路径。
- 迁移账本中的 `documentPath`、`prompt` 和 `designReason` 不再指向已删除文件，改为记录“初期服务器拆分文档已移除”的状态。
- 当前架构文档、当前计划、当前缺陷、审计、源代码、测试项目和构建配置不删除。
- 不修改运行时行为，不修改协议、存档格式或生产源码。

## 5. 验收口径

- `docs/` 下不存在名称为 `component-decomposition` 或 `system-decomposition` 的目录。
- 除历史说明文本外，活动文档和 JSON 账本不再包含指向已删除目录内具体文件的链接或路径字段。
- 删除范围外的现有工作区修改保持不变。
- 记录删除文件数、迁移历史汇总路径和剩余引用扫描结果。
- 本轮只做文档清理，不运行构建或测试；执行后做文件存在性和文本引用扫描。

## 6. 回滚

删除的已跟踪文件可从执行前的 Git 提交恢复；本轮不执行提交、重置或清理其他工作区改动。
保留的汇总记录和本 CR 用于说明删除范围与恢复入口。

## 7. 执行结果

- `docs/component-decomposition/`、`docs/system-decomposition/`、`docs/plans/component-decomposition/`、
  `docs/plans/system-decomposition/` 和 `docs/cr/component-decomposition/` 均已从工作树移除。
- 两份初期执行历史汇总保留在 `docs/cr/history/2026-11-27-component-execution-history.md` 和
  `docs/cr/history/2026-11-27-system-execution-history.md`；原目录实际删除 **375 个文件**，
  连同移出的两份汇总计 **377 个历史对象**。
- 四份迁移 JSON 账本中的 **3,452** 个初期拆分路径引用已改为本 CR 的状态入口；JSON 解析检查通过。
- 活动 Markdown 中指向已删除目录的文档链接已收敛到历史汇总或本 CR；保留的审计/研究正文中的原始路径仅作为历史事实文本。
- 未修改源码、测试、项目配置或构建输出；未运行构建或测试。
