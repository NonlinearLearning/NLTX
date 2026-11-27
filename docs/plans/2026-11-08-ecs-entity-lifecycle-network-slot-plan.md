# 历史记录：ECS 实体、AI 与网络 Slot 生命周期执行计划

- 日期：2026-11-08
- 原状态：completed
- 关键结论：让一个实体从 allocate/create 到 destroy/retire 的所有外部绑定具有同一生命周期：runtime handle、Arch entity、AI binding、NPC network slot/generation、session/player 关系和挂起事实都能被同步、幂等清理。
- 系列汇总：[2026-11-27-execution-history](history/2026-11-27-execution-history.md)

> 本文件正文已按文档整理要求压缩为历史入口。设计决策以对应设计文档为准；完整旧正文可从 Git 历史恢复。
