# 历史记录：CR-2026-10-08：执行 A8 旧 ECS 清理

- 日期：2026-10-08
- 原状态：partial；A8 零引用清理已执行，生产消费者仍存在的 facade 保留
- 关键结论：静态引用审计确认 ComponentStore<TComponent 与 IComponentStore 没有生产调用者，已从
- 系列汇总：[2026-11-27-closed-change-history](history/2026-11-27-closed-change-history.md)

> 本文件正文已按文档整理要求压缩为历史入口。设计决策以对应设计文档为准；完整旧正文可从 Git 历史恢复。
