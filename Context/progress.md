# 当前上下文

> 只回答“现在要知道什么”：基线、未闭合、技术债、轮次索引。细节在 CR / 计划 / 审计里。

## 长期未闭合

- （11-17 起）原版客户端不识别服务器权威扩展位，画面验收未完成；史莱姆雨未接入运行时 → [CR](../docs/cr/CR-2026-10-22-npc-ai-damage-test.md)
- （11-07 起）聊天系统真实客户端“输入 → 全服显示”未联调；服务端侧闭环已补齐 → [审计](../docs/reviews/audits/2026-11-07-chat-system-introduction.md)
- （11-06 起）服务器运算系统未覆盖传送塔、展示人偶/帽架/锚、蓝量、全物品表、群系刷怪分区 → [审计](../docs/reviews/audits/2026-11-06-server-systems-introduction.md)
- （11-22 起）`Build/bin/` 仍保留扁平化前的旧项目名产物目录。
- （11-20 起）ECS 架构整改总计划仍 active，WorldRuntime 与项目配置收窄未纳入 → [计划](../docs/plans/2026-11-08-ecs-architecture-remediation-master-plan.md)
- （11-22 起）`Communication` 四类职责目录待收尾 → [CR](../docs/cr/CR-2026-11-22-nsslc-ecs-role-directory-layout.md)
- （11-23 起）LVCS 其余内容族未接 → [设计](../docs/architecture/2026-11-23-lvcs-unified-loading-api-design.md)
- （11-24 起）ECS 协作契约未覆盖全部注册键 → [设计](../docs/architecture/2026-11-24-ecs-coordination-rules-design.md)
- （11-24 起）投射物内容族 P5 按需能力菜单未开工 → [CR](../docs/cr/CR-2026-11-24-projectile-p0-p1-content-and-shoot-seam.md)
- （11-25 起）无敌窗口表现层与网络投影、longInvince 来源、出生/复活保护接线、跨 tick 差额断言 → [CR](../docs/cr/CR-2026-11-25-invincibility-window-p0-p3.md)
- （11-26 起）世界时钟与三个投影没有组件级读写声明 → [CR](../docs/cr/CR-2026-11-26-segmented-barrier-p1-p7.md)
- （11-26 起）聊天真实客户端联调、玩家昵称与真实作者字节、队伍频道 → [CR](../docs/cr/CR-2026-11-26-chat-roundtrip-server.md)
- （11-28 起）NPC 行为模型清理、投射物发射接缝与通用 owner 接管均待客户端表现验收；回执反射/吸血/击退无目标 owner 消费 → [CR](../docs/cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md)
- （12-01 起）逐条回执保留多久、拾取是否改原子交接、旧世界交互槽能否退役待裁决 → [计划](../docs/plans/2026-12-01-nsslc-coordination-gateway-cleanup-execution-plan.md)
- （11-25 起）错误处理三项落地整改未勾选：封闭失败原因枚举、单一码注册表、异常转换点清单 → [CR](../docs/cr/CR-2026-11-25-error-handling-constraint.md)

## 技术债

- `StunComponent` 无移动消费者；`BuffApplyRequestComponent` 无内容侧生产者；NPC 未装配 Buff 接收；即时效果未建模。
- 段调度的读写声明表是手工维护的：系统改了读写集，表不会自动跟着改。
- 双 DAG 图计划技术上已可采纳（3 个结算键影响面实测为零风险），但尚未切换；切换时机未定 → [CR](../docs/cr/CR-2026-12-01-two-dag-segment-compilation.md)
- 验证项目重跑前必须先 `dotnet build <测试项目>`；`--no-build` 会静默用旧 dll 给出假绿
- Inventory 属性贡献与装备来源身份 deferred → [计划](../docs/plans/2026-11-20-attribute-system-execution-plan.md)
- 物品实体路径已于 11-23 删除；"物品自带子库存"如需恢复须走 P1-B → [计划](../docs/plans/2026-11-23-item-payload-dual-host-execution-plan.md)

## 基线（2026-11-22）

- 活动项目 `src/NSSLC/Terraria.Components.csproj`（net10.0）；`Share/` 收八个共享能力域（LVCS 已迁出到基础设施），其余直挂项目根；`World/` 下另有 EntitySpawn、Session、TileEntity 子域。
- 服务器 `src/NSSLC.Server`，监听 `127.0.0.1:7777`；41 个验证项目按 `Test/<生产边界>/<项目>/` 落位 → [规则](../Test/README.md)
- `src/NSSLC.Infrastructure/` 受保护：`Diagnostics/`、`Lvcs/`（内容加载契约）参与当前编译，其余子项目仍未接入。

## 工作区事件

- 2026-11-22 未跟踪测试项目被外部进程清除；Communication.Verification 未恢复。
- 2026-11-24 夜间 `docs/defects/` 被增量并行写入，按目录现状判断已记录缺陷，不按旧快照。

## 最近轮次

- **2026-12-02 统一 AI 行为归属**。共享 AI 实现向导和史莱姆的决策与移动规则，实体通过现有组件绑定行为。
  - 待维护者裁定史莱姆雨规则、旧攻击阶段值的兼容性和刷怪时行为的唯一来源。[逐文件复核](../docs/cr/CR-2026-11-28-npc-redundant-data-model-cleanup.md#待维护者审核)
- **2026-12-01 NPC AI 身份路由与禁用状态清理**：移动分派只读行为身份键，禁用时停止绑定再逐 tick 归零行为状态并复位行为私有运行时
  - 未闭合：未知身份的关闭策略、身份键与行为类型对应关系待维护者裁决 → [CR](../docs/cr/CR-2026-12-01-npc-ai-identity-disable-state-cleanup.md)
- **2026-12-01 服务器入站网关与领域输入提交（B1–B6）**：入站包按全局序号排成候选，网关用封存路由表做阶段与绑定准入，放行后由协作层写进目标域队列；地块、玩家位置与世界物品在依赖它们的模拟之前提交，库存回执由提交事实投影、拒绝零回显，掉落只由操作事实派发，生产混合图携带四个网络节点，隔离重放两套计划逐项一致
  - 未闭合：B5 的出站阶段闸门未做；客户端应用（R5）需真实客户端，仓库内无客户端项目 → [设计](../docs/architecture/2026-12-01-server-ingress-domain-input-design.md)

## 历史

已关闭轮次与更早内容见 `docs/cr/`、`docs/reviews/audits/`、`docs/plans/`；旧 progress 全文可用 `git log -p -- Context/progress.md` 取回。
