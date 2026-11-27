# 历史记录：ECS 线程所有权与原始 Ingress 执行计划

- 日期：2026-11-08
- 原状态：completed
- 关键结论：目标是让 Arch World 只有 ECS Tick 线程访问。网络线程只能把不可变原始事件写入线程安全 ingress；连接打开、完整帧、连接关闭都由 Preparation 阶段消费。
- 系列汇总：[2026-11-27-execution-history](history/2026-11-27-execution-history.md)

> 本文件正文已按文档整理要求压缩为历史入口。设计决策以对应设计文档为准；完整旧正文可从 Git 历史恢复。
