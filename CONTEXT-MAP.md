# Context Map

本仓库目前维护两个领域词汇表；本映射只登记已有词汇表，不表示仓库仅有这两个业务领域。

## Contexts

- [Scheduling](./src/NSSLC.Infrastructure/Scheduling/CONTEXT.md) — 逻辑更新与网络处理之间的调度偏序、位置绑定和段图编译。
- [Network](./src/NSSLC.Infrastructure/Network/Design/CONTEXT.md) — Terraria 消息、网络会话、准入、权威提交与转发语义。

## Relationships

- **Scheduling ↔ Network**：Network 定义通信对象与权威处理的职责语义；Scheduling 定义网络处理节点之间的依赖及其相对逻辑更新的位置。`Receive`、`Forward`、`Send` 等职责名不会自动生成调度边。
