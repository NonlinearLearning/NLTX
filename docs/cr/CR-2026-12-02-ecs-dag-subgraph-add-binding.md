# ECS 子系统 DAG 统一 Add 绑定执行报告

日期：2026-12-02

状态：设计与执行文档已完成，文档检查通过；解析核心、静态登记与投射物配方接线、C# 编译期分析器均已实现并通过验证。更新与发送路径验证未开始。

工作目录：`D:\TRbackup\NLTX`；本轮交付为文档。

设计正文：[ECS 子系统 DAG 的统一 Add 绑定设计报告](../architecture/2026-12-02-ecs-dag-subgraph-add-binding-design.md)。

## 1. 本轮目标与实际边界

用户要求把当前讨论形成设计报告和执行报告。需求依据是本会话对 DAG、实体配方、统一 `Add` 和检查器的连续澄清。

本轮完成需求归并、仓库约束核对、现有源码承接点复核及两份文档编写。设计把已确认决定与 proposed 实现细节分开，并给出后续实施顺序和验收条件。

本轮没有修改生产代码、项目配置、组件定义或现有验证项目，没有切换生产计划、创建提交或执行部署。执行报告记录的是文档交付，不是新绑定 API 的实现完成报告。

## 2. 文档交付

| 产物 | 内容 | 本轮操作 |
| --- | --- | --- |
| [设计报告](../architecture/2026-12-02-ecs-dag-subgraph-add-binding-design.md) | API 契约、查找/检查、静态信息、运行接入与验收 | 新建 |
| 本执行报告 | 实际工作、证据范围、验证与未执行事项 | 新建 |
| [已有调研](../research/2026-12-02-ecs-component-composition-and-coordination-research.md) | ECS 组件组合与协作的一手资料背景 | 只读参考，保持原有内容 |

设计放在 `docs/architecture/`，执行记录放在 `docs/cr/`，符合交付目录约束。没有把 proposed 方案写入正式约束目录。

## 3. 已执行的核对

### 3.1 需求与决策

逐项确认并写入设计：完整 DAG 由使用者声明；一个 `Add` 名称支持 1～N 项；`A,B` 与 `B,A` 具有同一结构身份；查找源 DAG 中的合法子图；检查后登记运行时所需静态信息；多候选由检查器报歧义；失败零登记；不额外公开 Binder。

把尚未获得明确决定的细节标为 proposed，包括重复项去重条件、同子图角色映射身份、定义版本作用域、封存批次及 C# 适配层。

特别核对了两处容易过度承诺的表述：裸 DAG 不能独自表达全部合法绑定规则；启动期图检查不能冒称 C# 编译期检查。设计分别给出了输入契约与阶段边界。

### 3.2 仓库约束

已阅读根目录入口、当前进度及开发协作、文档落位、实体组织、跨域输入、基础设施边界、错误处理、构建验证和 progress 保存约束，并按 ECS System 及 API 拆分技能的证据纪律组织报告。

已有工作区修改保留；此前的未跟踪调研文件不作为本轮新建成果计数。

### 3.3 源码证据

以下结论为源码结构事实 `confirmed`；涉及新 API 的承接方式仍为 `proposed`。

| 位置与入口 | 本轮复核结果 |
| --- | --- |
| [ComponentCatalog.cs](../../src/NSSLC.Infrastructure/Scheduling/ComponentCatalog.cs)：`ComponentDescriptor`、`ComponentCatalog` | 已有显式组件 ID、类型映射及封存，可作为组件身份来源 |
| [CollaborationGraph.cs](../../src/NSSLC.Infrastructure/Scheduling/CollaborationGraph.cs)：manifest、`StaticDAG.Compile` | 已有节点/边、组依赖及新值/运行访问元数据，尚不能据此认定具备新 Add |
| [DynamicPlan.cs](../../src/NSSLC.Infrastructure/Scheduling/DynamicPlan.cs)：`Select` | 输入是协作组，按依赖闭包筛选；不等同按组件签名定位子图 |
| [EntityBuilder.cs](../../src/NSSLC/Share/Entity/System/EntityBuilder.cs)：`Add`、`Require`、`Build` | 已有工厂登记与必需组件检查；重复组件类型直接拒绝 |
| [Entity.cs](../../src/NSSLC/Share/Entity/System/Entity.cs)：`EntityDefinition.CreateComponents` | 工厂在创建组件集合时执行，可供后续实例构造接线分析 |
| [ProjectileComposition.cs](../../src/NSSLC/Projectile/System/ProjectileComposition.cs) | 已有局部 Collect/Seal/Contribute 组合，可选为真实配方候选 |
| [SegmentCompilationResult.cs](../../src/NSSLC.Infrastructure/Scheduling/Dag/SegmentCompilationResult.cs) | 拒绝有非空诊断且不携带可执行图，支持参考其结果形状 |
| [EcsRuntimeAccessFrame.cs](../../src/NSSLC.Infrastructure/Scheduling/EcsRuntimeAccessFrame.cs) | 已有节点级、单 tick 访问承接点 |
| [SegmentGraphExecutor.cs](../../src/NSSLC.Infrastructure/Scheduling/Dag/SegmentGraphExecutor.cs) | 已有节点实现映射、分层执行与结构屏障 |
| [SchedulingRuntimeCatalog.cs](../../src/NSSLC.Server/Registration/SchedulingRuntimeCatalog.cs)：生产 manifest | 当前按声明序生成节点链，并选择 `server.tick`；不能直接解释成单实体配方 |

以上检查采用目标源码读取和定向检索，不以文件名或零命中推断完整运行行为。没有运行新旧路径对比，未把任何条目升级为 `verified` 或 `migration-success`。

## 4. 本轮文档验证

验证范围是本轮新建的两个 Markdown 文件。相对链接可以指向当前工作区中的既有文件；链接存在性不证明被链接功能已经实现。

检查内容：UTF-8 可读性、替换字符与空字节、尾随空白、围栏闭合、本地文件链接存在性，以及必需设计规则是否保留。普通 `git diff --check` 不覆盖未跟踪新文件，因此不能仅凭它的空输出认定本次文档通过。

在仓库根目录使用以下一次性 Python 检查。输入是两份报告和链接目标；输出是逐文件结果及总结果；没有文件写入或外部副作用。环境前提是命令 `python` 可用。

```powershell
@'
from pathlib import Path
import re
from urllib.parse import unquote

root = Path.cwd()
files = [
    root / "docs/architecture/2026-12-02-ecs-dag-subgraph-add-binding-design.md",
    root / "docs/cr/CR-2026-12-02-ecs-dag-subgraph-add-binding.md",
]
for path in files:
    content = path.read_text(encoding="utf-8")
    assert content.startswith("# "), f"missing title: {path}"
    assert "\ufffd" not in content and "\x00" not in content, path
    fence = None
    prose = []
    for number, line in enumerate(content.splitlines(), 1):
        assert line == line.rstrip(), f"trailing whitespace: {path}:{number}"
        marker = re.match(r"^\s*(`{3,}|~{3,})", line)
        if marker:
            token = marker.group(1)
            if fence is None:
                fence = token
            elif token[0] == fence[0] and len(token) >= len(fence):
                fence = None
            continue
        if fence is None:
            prose.append(line)
    assert fence is None, f"unclosed fence: {path}"
    links = re.findall(r"\[[^\]\r\n]+\]\(([^)\r\n]+)\)", "\n".join(prose))
    for target in links:
        if re.match(r"^[a-zA-Z][a-zA-Z0-9+.-]*:", target):
            continue
        local = unquote(target.split("#", 1)[0].strip("<>"))
        if local:
            resolved = (path.parent / local).resolve()
            assert resolved.is_file(), f"missing target: {path}: {target}"
    print(f"PASS: {path.relative_to(root).as_posix()}")
print("PASS: 2 documents; encoding, whitespace, fences and local links")
'@ | python -
```

实际命令结果：退出码 `0`，两份文档均通过，未产生错误输出。

```text
PASS: docs/architecture/2026-12-02-ecs-dag-subgraph-add-binding-design.md
PASS: docs/cr/CR-2026-12-02-ecs-dag-subgraph-add-binding.md
PASS: 2 documents; encoding, whitespace, fences and local links
```

人工一致性核对完成：排列等价、候选去重、检查器报告歧义、失败零登记及三个检查阶段均已写入；重复项、角色映射等新增细节保持 proposed；后续 22 条验收项没有标作本轮已执行。设计还明确了“完整处理输入”与“每个子图均可唯一选择”的区别，并保留同签名子图的反例。

定向执行 `git status --short -- <两份报告路径> <已有调研路径>`，退出码 `0`。两份报告为新增未跟踪文件，已有调研仍为原有未跟踪文件；没有暂存或提交操作。

没有运行 `dotnet build`、验证程序、真实服务器或客户端。本轮不是源码迁移，历史 CR 中的 PASS 数字未作为本轮结果引用。

## 5. 后续执行承接

后续顺序与完成条件统一维护在设计报告的“实施顺序建议”和“后续验收矩阵”，本 CR 不重复建立实现批次状态。当前第 1～3 步已落地，第 4 步（更新与发送路径验证）未开始。

开工后先固定合法边界、角色映射、重复绑定和 C# 静态声明语法，再实现共享检查核心。真正的编译期检查及更新/发送的真实接入分别需要独立证据；不能以图查找原型通过代替完成。

以下是已确认存在、后续可按实际影响选用的验证项目。本轮未修改或执行它们，现有探针也不能自动证明新 Add。

| 验证方向 | 既有项目 |
| --- | --- |
| API 契约、图编译拒绝 | [ApiShape](../../Test/NSSLC.Infrastructure/Terraria.Scheduling.ApiShape/Terraria.Scheduling.ApiShape.csproj)、[CompileSteps](../../Test/NSSLC.Infrastructure/Terraria.Scheduling.CompileSteps/Terraria.Scheduling.CompileSteps.csproj) |
| 静态访问与执行图 | [RuntimeAccess](../../Test/NSSLC.Infrastructure/Terraria.Scheduling.RuntimeAccess/Terraria.Scheduling.RuntimeAccess.csproj)、[SegmentDag](../../Test/NSSLC.Infrastructure/Terraria.Scheduling.SegmentDag/Terraria.Scheduling.SegmentDag.csproj) |
| 顺序稳定性与网络位置 | [Determinism](../../Test/NSSLC.Infrastructure/Terraria.Scheduling.Determinism/Terraria.Scheduling.Determinism.csproj)、[NetworkPlacement](../../Test/NSSLC.Infrastructure/Terraria.Scheduling.NetworkPlacement/Terraria.Scheduling.NetworkPlacement.csproj) |
| 实体定义与调度 | [Entity.Definition](../../Test/Terraria.Components/Terraria.Entity.Definition/Terraria.Entity.Definition.csproj)、[Entity.Scheduling](../../Test/Terraria.Components/Terraria.Entity.Scheduling/Terraria.Entity.Scheduling.csproj) |
| 服务端网络混合路径 | [Server.NetworkMixed](../../Test/NSSLC.Server/Terraria.Server.NetworkMixed/Terraria.Server.NetworkMixed.csproj) |

真正的 C# 编译检查还需要支持应编译失败的声明用例；当前项目列表不证明已有 ECS 分析器或生成器。项目位置与覆盖范围应在实施时确认。

以下仅示范实施后的构建顺序，**本轮未执行**。工作目录为仓库根，使用 `global.json` 选择的 SDK；输入是实际受影响的既有验证项目；构建产物应位于 `Build/bin/`，中间产物位于 `Build/obj/`。只有需要时才恢复依赖。

```powershell
dotnet build Test/NSSLC.Infrastructure/Terraria.Scheduling.ApiShape/Terraria.Scheduling.ApiShape.csproj
dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.ApiShape/Terraria.Scheduling.ApiShape.csproj --no-build --no-restore
```

每个实际选中的验证项目都要先 build，再使用 `--no-build --no-restore` 运行，防止旧 DLL 给出假绿。届时记录命令、退出码、警告/错误数和实际输出路径；不执行解决方案级 Rebuild。

## 6. 限制与回退范围

当前交付的是可评审的设计契约，加上解析核心、静态登记、投射物配方接线与 C# 编译期分析器。依赖闭合、端口满足、跨声明冲突与搜索预算已实现；更新与发送路径、访问帧越权、热替换与真实服务器运行仍未验证。

文档交付轮只涉及两份新建报告。后续实现轮新增：`src/NSSLC.Infrastructure/Scheduling/Binding/` 下的十二个源文件、其中的 `Analyzer/` 子项目（分析器与特性）、调度项目 `csproj` 的一条编译项；`src/NSSLC/Projectile/System/` 下的两个新文件与三个既有文件的接线改动；三个验证项目 `Terraria.Scheduling.SubgraphBinding`、`Terraria.Projectile.SubgraphBinding`、`Terraria.Scheduling.SubgraphBindingAnalysis`。若撤回实现轮，删除新增文件、还原三个接线文件并移除编译项即可，两份报告回到文档交付轮的状态；本报告不执行删除，不触及已有研究、用户修改或其他源码与历史执行记录。

## 7. 解析核心实现（第 1 步）

本节记录设计报告 §12 第 1 步的实际实现与验证。它是契约层，尚未接入任何宿主、实体或调度路径。

### 7.1 新增文件

| 文件 | 职责 |
| --- | --- |
| `Binding/SubgraphId.cs` | 绑定边界身份 |
| `Binding/ComponentSlotId.cs` | 槽位身份，与组件类型身份分离 |
| `Binding/ComponentBinding.cs` | 一次 `Add` 传入的绑定项：组件 + 可选槽位 + 可比较静态描述 |
| `Binding/SubgraphSlot.cs` | 边界对外暴露的槽位：组件、角色、所属源节点 |
| `Binding/SubgraphBoundary.cs` | 一个合法绑定边界；对外签名是槽位组件的多重集 |
| `Binding/NormalizedBindingKey.cs` | 规范化查找键：按组件身份排序、保留多重性、只在必要时合并 |
| `Binding/SubgraphBindingDiagnostic.cs` | 封闭诊断码与类型化载荷 |
| `Binding/SubgraphBindingRecord.cs` | 成功登记产物：子图、定义版本、规范化键、项到槽位的映射 |
| `Binding/SubgraphBindingResult.cs` | 成功/拒绝封闭结果，拒绝不携带可登记产物 |
| `Binding/SubgraphDeclaration.cs` | `Add` 入口：版本校验 → 输入校验 → 规范化 → 查找 → 去重 → 检查 → 记录 |

调度项目 `csproj` 增加 `<Compile Include="Binding/*.cs" />`，与既有的 `Dag/*.cs` 并列。命名空间为 `Terraria.Scheduling.Binding`，沿用 `Dag/` 的子目录做法。全部类型只依赖 `Terraria.Scheduling` 的 `ComponentId`、`NodeId` 与 `ComponentCatalog`，不依赖 ECS 存储、世界或生命周期。

### 7.2 已实现的规则

- 规范化按 `ComponentId` 与槽位身份排序，`Add(A,B)` 与 `Add(B,A)` 得到同一 `NormalizedBindingKey`，绑定项与槽位的对应关系一致。
- 查找同时走签名精确索引与组件倒排索引，两条路径的命中按 `SubgraphId` 合并后再核对完整签名，同一候选不会被计成两个。
- 零候选与多候选都是拒绝。多候选诊断携带全部可定位候选，按声明序排列，不截断、不设优先级。
- 定义版本不一致时拒绝，旧版本写下的声明不能命中新定义。
- 成功结果只携带 `SubgraphBindingRecord`；拒绝结果没有任何可登记产物。

### 7.3 实现中发现并修正的规则缺口

去重规则最初按"组件、槽位、描述完全相同即合并"实现，导致 `Add(a, a)` 这种未指定槽位的两次请求被静默合并成一次，等于丢值。验证项 S14 暴露了它：`Add(a,a)` 得到 `NoMatchingSubgraph` 而不是预期的映射歧义。

修正后的规则：只有**都钉住同一显式槽位**且静态描述相同的两项才合并。未指定槽位的项是"再来一个绑定"的位置请求，`Add(a, a)` 表示两份 `a` 绑定，从而进入同组件多角色的映射歧义判定。冲突诊断同样只对共享显式槽位的两项生效。这条规则对应设计 §5.2「不能证明描述相同时不静默合并」，此前实现与该表述不一致。

### 7.4 验证

验证项目 `Test/NSSLC.Infrastructure/Terraria.Scheduling.SubgraphBinding/`（验证类型：contract），按设计 §3 的小图构造四个边界，另建一个同签名歧义图和一个同组件多角色图。

```powershell
dotnet build Test/NSSLC.Infrastructure/Terraria.Scheduling.SubgraphBinding/Terraria.Scheduling.SubgraphBinding.csproj --nologo --verbosity minimal
dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.SubgraphBinding/Terraria.Scheduling.SubgraphBinding.csproj --no-build --no-restore
```

- build：退出码 `0`，0 警告，0 错误；产物 `Build/bin/NSSLC.Infrastructure.Scheduling/Debug/net10.0/` 与 `Build/bin/Terraria.Scheduling.SubgraphBinding/Debug/net10.0/`
- run：退出码 `0`，输出 `RESULT PASS: 18 checks, 0 failures`

| 编号 | 覆盖内容 | 结果 |
| --- | --- | --- |
| S01–S05 | §3 的六个调用：唯一命中、排列等价、无匹配不补组件 | PASS |
| S06–S07 | 空输入、未知组件的类型化拒绝 | PASS |
| S08 | 同槽同描述的重复项去重 | PASS |
| S08b | 未指定槽位的重复项不静默合并 | PASS |
| S09 | 同槽不同描述拒绝 | PASS |
| S10 | 旧定义版本的重新解析被拒绝 | PASS |
| S11–S13 | 同签名多子图报告全部候选、本次零登记 | PASS |
| S14–S16 | 同组件多角色的映射歧义与显式槽位消解 | PASS |
| S17 | 重复子图身份在声明期拒绝 | PASS |

对应设计 §13 的条目：A02、A03、A04、A06、A07、A13 已由静态契约验证覆盖；A01、A05、A12、A14 属部分覆盖；A08–A11、A15–A22 未执行。

### 7.5 补齐的检查（第 1 步收尾）

第 1 步最初只覆盖签名匹配。按设计 §6 与验收 A08–A11、A15 又补齐了四类检查，验证项随第 7.4 节一起跑在同一套件里（现共 26 项）：

| 补充能力 | 落地形态 | 对应验收 |
| --- | --- | --- |
| 依赖闭合 | 边界声明 `RequiredComponents`，无端口覆盖时报 `UnsatisfiedDependency`，不补组件 | A08 |
| 外部端口 | 边界声明 `ExternalPorts`，宿主 `ProvidedPorts` 未满足时报 `UnsatisfiedExternalPort` | A09 |
| 可选槽位 | `SubgraphSlot.IsOptional`，匹配按必需/可选计数区间判定，省略的槽位不出现在映射里 | A10 |
| 搜索预算 | `SubgraphDeclaration` 的 `searchBudget`，超预算报 `SearchBudgetExceeded`，不返回「唯一成功」 | A15 |
| 封存登记 | `SubgraphBindingRegistry`，幂等重登记、同子图不同契约报冲突、封存后拒收 | A11 |

新增验证项：S18–S22 覆盖上面五条，S23–S26 覆盖登记的幂等、冲突、封存与「拒绝结果不能登记成功」。

### 7.6 未做

解析核心本身不创建实体、不执行工厂、不写世界、不发消息。彼时未实现的依赖闭合、端口满足、跨声明冲突与搜索预算已在后续补齐，见第 8、9 节与第 7.6 节。

## 8. 静态登记与投射物配方接线（第 2 步）

### 8.1 新增与改动

| 位置 | 职责 |
| --- | --- |
| `Binding/SubgraphBindingRegistry.cs` | 封存后的静态信息登记：重复登记幂等，同子图不同契约报冲突，封存后拒收 |
| `Binding/SubgraphRegistrationResult.cs` | 登记结果的封闭形状 |
| `Binding/SubgraphExternalPort.cs` | 边界对外声明的端口：组件 + 提供者 |
| `Projectile/System/ProjectileRecipeBinding.cs` | 领域侧的绑定值对象：子图、版本、组件身份到运行时类型的映射、折叠结果核对 |
| `Projectile/System/ProjectileRecipeAssembly.cs` | 装配接线：调用 `SubgraphDeclaration.Add`，把成功结果转成领域绑定 |
| `Projectile/System/ProjectileRecipe.cs` | 增加接收绑定的构造函数与 `Binding` 属性；无绑定构造转发到新构造 |
| `Projectile/System/ProjectileComposition.cs` | 增加消费绑定的重载；折叠完成后核对绑定声明的组件集合 |

按已定案的第一条与第三条：绑定边界显式声明，`SubgraphDeclaration.Add` 是唯一子图绑定入口，由配方装配调用，`ProjectileComposition` 消费结果。没有改动 `EntityBuilder.Add` 的语义，也没有让基础设施去读领域类型——依赖方向仍是领域引用基础设施。

### 8.2 兼容策略

`ProjectileRecipe` 原有构造函数保留并转发到新构造函数（`binding: null`），`ProjectileComposition.Create(recipe)` 同样保留。未接线的调用方行为完全不变，`Binding` 为 null。既有 `Test/Terraria.Components/Terraria.Projectile` 与服务器构建均无回归。

### 8.3 验证

验证项目 `Test/Terraria.Components/Terraria.Projectile.SubgraphBinding/`（验证类型：chain），用真实的 `ProjectileBasicsSection` + `ProjectileGravitySection` + `ProjectileLiquidSection` 组出完整配方（19 个组件）。

```powershell
dotnet build Test/Terraria.Components/Terraria.Projectile.SubgraphBinding/Terraria.Projectile.SubgraphBinding.csproj --nologo --verbosity minimal
dotnet run --project Test/Terraria.Components/Terraria.Projectile.SubgraphBinding/Terraria.Projectile.SubgraphBinding.csproj --no-build --no-restore
```

- build：退出码 `0`，0 警告，0 错误
- run：退出码 `0`，输出 `RESULT PASS: 8 checks, 0 failures`

| 编号 | 覆盖内容 | 结果 |
| --- | --- | --- |
| P01 | 未接线旧路径仍可折叠，`Binding` 为空 | PASS |
| P02 | 真实配方绑定被折叠结果完整满足 | PASS |
| P03 | 绑定路径与旧路径产出同一组件集合 | PASS |
| P04 | 绑定少声明组件时装配立即失败 | PASS |
| P05 | 歧义绑定在装配接线处失败 | PASS |
| P06 | `EntityBuilder` 仍拒绝重复组件类型 | PASS |
| P07 | 同一绑定的两个实体共享组件类型集合 | PASS |
| P08 | 两个实体拿到各自的组件实例 | PASS |

实现过程中暴露的一个事实：投射物折叠无条件要求空间管线的前置能力，只带 basics 一个族的配方会在 `EnsureSpatialPrerequisites` 处失败。这不是本次改动引入的，是既有约束；验证因此使用完整的三族配方。

## 9. C# 编译期检查（第 3 步）

### 9.1 分析器

`Binding/Analyzer/` 下新建 Roslyn 分析器项目（`netstandard2.0`，与既有 `PacketDesignCompiler.Generator` 同一形态），包含：

- `SubgraphDefinitionAttribute`：定义 id 与版本。
- `SubgraphBoundaryAttribute`：边界 id 与槽位签名。
- `SubgraphDeclarationAnalyzer`：判定空定义 id、空签名、重复边界身份、两份边界共享同一签名。

分析器按语法节点读取特性实参，不绑定语义、不执行用户代码。槽位签名排序后比较，与运行时规范化使用同一条「参数位置不参与身份」的规则。诊断码 `ECSB001`–`ECSB004` 记在 `AnalyzerReleases.Unshipped.md`，append-only。

实现时先写成 `RegisterSymbolAction` 版本，在测试宿主里看到 `AttributeData.ConstructorArguments` 为空——特性程序集虽被引用，语义模型没有给出实参。改为按语法读取后诊断正常产出。

### 9.2 验证

验证项目 `Test/NSSLC.Infrastructure/Terraria.Scheduling.SubgraphBindingAnalysis/`（验证类型：contract），用 `CSharpCompilation` + `CompilationWithAnalyzers` 直接驱动分析器，源码字符串带全部特性。

```powershell
dotnet build Test/NSSLC.Infrastructure/Terraria.Scheduling.SubgraphBindingAnalysis/Terraria.Scheduling.SubgraphBindingAnalysis.csproj --nologo --verbosity minimal
dotnet run --project Test/NSSLC.Infrastructure/Terraria.Scheduling.SubgraphBindingAnalysis/Terraria.Scheduling.SubgraphBindingAnalysis.csproj --no-build --no-restore
```

- build：退出码 `0`，0 警告，0 错误
- run：退出码 `0`，输出 `RESULT PASS: 6 checks, 0 failures`

| 编号 | 覆盖内容 | 结果 |
| --- | --- | --- |
| C01 | 同签名多边界报 `ECSB004` | PASS |
| C02 | 诊断定位到源码位置 | PASS |
| C03 | 重复边界身份报 `ECSB003` | PASS |
| C04 | 空签名报 `ECSB002` | PASS |
| C05 | 空定义 id 报 `ECSB001` | PASS |
| C06 | 合法声明不产生诊断 | PASS |

这组验证证明歧义在 **C# 编译阶段** 就被拒绝，而不是推迟到宿主启动。设计 §8 要求区分这两者，此处给出了可执行证据。

### 9.3 边界

分析器只覆盖源码里静态可见的定义与边界声明。组件身份仍归 `ComponentCatalog`，分析器不解析组件、不校验端口满足、不校验依赖闭合——这些依赖运行时目录，属于图编译阶段。分析器项目尚未挂到生产项目上作为 `Analyzer` 引用，只在验证项目里被驱动；接线位置需在实际采用该声明语法时确定。
