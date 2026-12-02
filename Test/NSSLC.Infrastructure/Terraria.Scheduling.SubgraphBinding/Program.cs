using System;
using System.Collections.Generic;
using System.Linq;
using Terraria.Scheduling;
using Terraria.Scheduling.Binding;

// 固定设计文档 §3 的小图查找规则与 §6 的解析核心（验证类型：contract）。
//
// 固定五件事：
// 1. §3 的四个绑定边界按对外签名唯一命中：Add(a)→S_a、Add(a,b)(b,a)→S_ab、
//    Add(a,b,c)→S_abc，Add(a,c)/Add(b,c) 无匹配且不自动补组件；
// 2. 参数顺序不影响结构身份，绑定项与槽位的对应关系一致；
// 3. 同一候选经签名索引与组件倒排索引两条路径到达时只计一次；
// 4. 两个不同子图同签名时报告全部候选、本次零登记；同组件多角色无法定位时报告映射歧义；
// 5. 空输入、未知组件、版本不符、重复项冲突都是类型化拒绝，拒绝结果不携带任何可登记产物。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

ComponentCatalog catalog = new();
ComponentId componentA = Register(catalog, "a", typeof(int));
ComponentId componentB = Register(catalog, "b", typeof(long));
ComponentId componentC = Register(catalog, "c", typeof(double));
ComponentId componentD = Register(catalog, "d", typeof(decimal));

SubgraphDeclaration definition = new(
    catalog,
    "small-graph",
    2,
    [
      Boundary("S_a", [Slot(componentA, "N_A.a", "N_A")], ["N_A"]),
      Boundary(
          "S_ab",
          [Slot(componentA, "N_A.a", "N_A"), Slot(componentB, "N_B.b", "N_B")],
          ["N_A", "N_B"]),
      Boundary(
          "S_abc",
          [
            Slot(componentA, "N_A.a", "N_A"),
            Slot(componentB, "N_B.b", "N_B"),
            Slot(componentC, "N_C.c", "N_C"),
          ],
          ["N_A", "N_B", "N_C"]),
      Boundary(
          "S_ad",
          [Slot(componentA, "N_A.a", "N_A"), Slot(componentD, "N_D.d", "N_D")],
          ["N_A", "N_D"]),
    ]);

// 1) §3 的四个调用
SubgraphBindingResult single = definition.Add(Bind(componentA));
Check(
    "S01 Add(a) 命中 S_a",
    single is SubgraphBindingResult.Success { Record.Subgraph.Value: "S_a" },
    Describe(single));

SubgraphBindingResult twoForward = definition.Add(Bind(componentA), Bind(componentB));
SubgraphBindingResult twoBackward = definition.Add(Bind(componentB), Bind(componentA));
Check(
    "S02 Add(a,b) 与 Add(b,a) 结构身份相同",
    twoForward is SubgraphBindingResult.Success forward &&
    twoBackward is SubgraphBindingResult.Success backward &&
    forward.Record.Subgraph == backward.Record.Subgraph &&
    Placement(forward.Record) == Placement(backward.Record),
    Describe(twoForward) + " vs " + Describe(twoBackward));

SubgraphBindingResult three = definition.Add(
    Bind(componentA), Bind(componentB), Bind(componentC));
Check(
    "S03 Add(a,b,c) 命中 S_abc",
    three is SubgraphBindingResult.Success { Record.Subgraph.Value: "S_abc" },
    Describe(three));

SubgraphBindingResult gap = definition.Add(Bind(componentA), Bind(componentC));
Check(
    "S04 Add(a,c) 无匹配且不补 b",
    gap is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.NoMatchingSubgraph }] },
    Describe(gap));

SubgraphBindingResult noBoundary = definition.Add(Bind(componentB), Bind(componentC));
Check(
    "S05 Add(b,c) 无匹配",
    noBoundary is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.NoMatchingSubgraph }] },
    Describe(noBoundary));

// 2) 空输入与未知组件
SubgraphBindingResult empty = definition.Add();
Check(
    "S06 空输入类型化拒绝",
    empty is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.EmptyBindingList }] },
    Describe(empty));

SubgraphBindingResult unknown = definition.Add(Bind(new ComponentId(99)));
Check(
    "S07 未知组件类型化拒绝",
    unknown is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.UnknownComponent }] },
    Describe(unknown));

// 3) 重复项：完全重复去重，同槽不同描述拒绝
SubgraphBindingResult repeated = definition.Add(
    Bind(componentA, "N_A.a", "factory:1"),
    Bind(componentA, "N_A.a", "factory:1"));
Check(
    "S08 同槽同描述的重复项去重后命中 S_a",
    repeated is SubgraphBindingResult.Success { Record.Bindings.Count: 1 },
    Describe(repeated));

SubgraphBindingResult slotlessTwice = definition.Add(Bind(componentA), Bind(componentA));
Check(
    "S08b 未指定槽位的重复项不静默合并",
    slotlessTwice is SubgraphBindingResult.Rejected
    {
      Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.NoMatchingSubgraph }],
    },
    Describe(slotlessTwice));

SubgraphBindingResult conflicting = definition.Add(
    Bind(componentA, "N_A.a", "factory:1"),
    Bind(componentA, "N_A.a", "factory:2"));
Check(
    "S09 同槽不同描述拒绝",
    conflicting is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.DuplicateBindingConflict }] },
    Describe(conflicting));

// 4) 版本
SubgraphBindingResult stale = definition.Add(1, [Bind(componentA)]);
Check(
    "S10 旧版本重新解析被拒绝",
    stale is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.StaleDefinitionVersion }] },
    Describe(stale));

// 5) 歧义：两个不同子图同签名，必须报告全部候选且零登记
SubgraphDeclaration ambiguous = new(
    catalog,
    "ambiguous-graph",
    1,
    [
      Boundary(
          "S_ab",
          [Slot(componentA, "N_A.a", "N_A"), Slot(componentB, "N_B.b", "N_B")],
          ["N_A", "N_B"]),
      Boundary(
          "S_ab2",
          [Slot(componentA, "N_A.a", "N_A"), Slot(componentB, "N_B2.b", "N_B2")],
          ["N_A", "N_B2"]),
      Boundary(
          "S_ad",
          [Slot(componentA, "N_A.a", "N_A"), Slot(componentD, "N_D.d", "N_D")],
          ["N_A", "N_D"]),
    ]);

SubgraphBindingResult collision = ambiguous.Add(Bind(componentA), Bind(componentB));
Check(
    "S11 同签名多子图报告歧义",
    collision is SubgraphBindingResult.Rejected
    {
      Diagnostics:
      [
        {
          Code: SubgraphBindingDiagnosticCode.AmbiguousSubgraph,
          Candidates.Count: 2,
        },
      ],
    },
    Describe(collision));

Check(
    "S12 歧义候选按声明序列出 S_ab 与 S_ab2",
    collision is SubgraphBindingResult.Rejected rejected &&
    rejected.Diagnostics[0].Candidates.Select(id => id.Value).SequenceEqual(["S_ab", "S_ab2"]),
    Describe(collision));

Check(
    "S13 拒绝结果不携带可登记产物",
    collision is SubgraphBindingResult.Rejected && collision is not SubgraphBindingResult.Success,
    collision.GetType().Name);

// 6) 同一子图内同组件多角色
SubgraphDeclaration roles = new(
    catalog,
    "role-graph",
    1,
    [
      Boundary(
          "S_aa",
          [Slot(componentA, "N_A.a1", "N_A"), Slot(componentA, "N_A.a2", "N_A")],
          ["N_A"]),
    ]);

SubgraphBindingResult roleGap = roles.Add(Bind(componentA), Bind(componentA));
Check(
    "S14 同组件多角色未指定槽位报告映射歧义",
    roleGap is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.AmbiguousSlotMapping }] },
    Describe(roleGap));

SubgraphBindingResult roleFixed = roles.Add(
    Bind(componentA, "N_A.a1"),
    Bind(componentA, "N_A.a2"));
Check(
    "S15 显式槽位后唯一命中",
    roleFixed is SubgraphBindingResult.Success { Record.Bindings.Count: 2 },
    Describe(roleFixed));

SubgraphBindingResult wrongSlot = roles.Add(
    Bind(componentA, "N_A.a1"),
    Bind(componentA, "N_A.a9"));
Check(
    "S16 不存在的槽位约束被拒绝",
    wrongSlot is SubgraphBindingResult.Rejected { Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.UnsatisfiedSlotConstraint }] },
    Describe(wrongSlot));

// 7) 定义本身非法：重复子图身份在声明期拒绝
bool duplicateRejected = false;
try
{
  _ = new SubgraphDeclaration(
      catalog,
      "duplicate-graph",
      1,
      [
        Boundary("S_a", [Slot(componentA, "N_A.a", "N_A")], ["N_A"]),
        Boundary("S_a", [Slot(componentA, "N_A.a", "N_A")], ["N_A"]),
      ]);
}
catch (ArgumentException)
{
  duplicateRejected = true;
}

Check("S17 重复子图身份在声明期拒绝", duplicateRejected, "ArgumentException");


// 8) 外部端口与依赖闭合（A08、A09）
SubgraphDeclaration withPort = new(
    catalog,
    "port-graph",
    1,
    [
      Boundary(
          "S_ad",
          [Slot(componentA, "N_A.a", "N_A")],
          ["N_A"],
          externalPorts: [new SubgraphExternalPort(componentD, "world.liquid")],
          requiredComponents: []),
    ],
    providedPorts: [componentD]);

Check(
    "S18 端口被宿主满足时接受",
    withPort.Add(Bind(componentA)) is SubgraphBindingResult.Success,
    Describe(withPort.Add(Bind(componentA))));

SubgraphDeclaration withoutPort = new(
    catalog,
    "port-graph",
    1,
    [
      Boundary(
          "S_ad",
          [Slot(componentA, "N_A.a", "N_A")],
          ["N_A"],
          externalPorts: [new SubgraphExternalPort(componentD, "world.liquid")]),
    ]);

SubgraphBindingResult portGap = withoutPort.Add(Bind(componentA));
Check(
    "S19 端口无提供者时拒绝",
    portGap is SubgraphBindingResult.Rejected
    {
      Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.UnsatisfiedExternalPort }],
    },
    Describe(portGap));

SubgraphDeclaration orphanNeed = new(
    catalog,
    "orphan-graph",
    1,
    [
      Boundary(
          "S_a",
          [Slot(componentA, "N_A.a", "N_A")],
          ["N_A"],
          requiredComponents: [componentD]),
    ]);

SubgraphBindingResult orphan = orphanNeed.Add(Bind(componentA));
Check(
    "S20 需要的组件没有端口时不擅自补组件",
    orphan is SubgraphBindingResult.Rejected
    {
      Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.UnsatisfiedDependency }],
    },
    Describe(orphan));

// 9) 可选槽位（A10）
SubgraphDeclaration optional = new(
    catalog,
    "optional-graph",
    1,
    [
      Boundary(
          "S_a_opt_b",
          [Slot(componentA, "N_A.a", "N_A"), Slot(componentB, "N_B.b", "N_B", isOptional: true)],
          ["N_A", "N_B"]),
    ]);

SubgraphBindingResult optionalGap = optional.Add(Bind(componentA));
SubgraphBindingResult optionalFull = optional.Add(Bind(componentA), Bind(componentB));
Check(
    "S21 可选槽位省略时命中并保留已绑映射",
    optionalGap is SubgraphBindingResult.Success { Record.Bindings.Count: 1 } &&
    optionalFull is SubgraphBindingResult.Success { Record.Bindings.Count: 2 },
    Describe(optionalGap) + " / " + Describe(optionalFull));

// 10) 搜索预算（A15）
SubgraphDeclaration budgeted = new(
    catalog,
    "budget-graph",
    1,
    [
      Boundary("S_a", [Slot(componentA, "N_A.a", "N_A")], ["N_A"]),
      Boundary("S_ab", [Slot(componentA, "N_A.a", "N_A"), Slot(componentB, "N_B.b", "N_B")], ["N_A", "N_B"]),
      Boundary("S_abc", [Slot(componentA, "N_A.a", "N_A"), Slot(componentB, "N_B.b", "N_B"), Slot(componentC, "N_C.c", "N_C")], ["N_A", "N_B", "N_C"]),
    ],
    searchBudget: 1);

SubgraphBindingResult starved = budgeted.Add(Bind(componentA));
Check(
    "S22 预算不足时报告检查未完成而不是唯一成功",
    starved is SubgraphBindingResult.Rejected
    {
      Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.SearchBudgetExceeded }],
    },
    Describe(starved));

// 11) 封存登记（A11）
SubgraphBindingRegistry registry = new("small-graph", 2);
SubgraphRegistrationResult first = registry.Register(single);
SubgraphRegistrationResult again = registry.Register(definition.Add(Bind(componentA)));
SubgraphRegistrationResult conflict = registry.Register(definition.Add(Bind(componentA, "N_A.a", "other")));

Check(
    "S23 相同声明重复登记是幂等空操作",
    first is SubgraphRegistrationResult.Registered { WasAlreadyPresent: false } &&
    again is SubgraphRegistrationResult.Registered { WasAlreadyPresent: true } &&
    registry.Count == 1,
    $"{first.GetType().Name} / {again.GetType().Name} / count={registry.Count}");

Check(
    "S24 同一子图不同契约报告冲突且不覆盖",
    conflict is SubgraphRegistrationResult.Rejected
    {
      Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.ConflictingRegistration }],
    } &&
    registry.Count == 1,
    DescribeRegistration(conflict));

registry.Seal();
SubgraphRegistrationResult afterSeal = registry.Register(definition.Add(Bind(componentB), Bind(componentA)));
Check(
    "S25 封存后拒绝新的登记",
    afterSeal is SubgraphRegistrationResult.Rejected
    {
      Diagnostics: [{ Code: SubgraphBindingDiagnosticCode.RegistrySealed }],
    },
    DescribeRegistration(afterSeal));

SubgraphBindingRegistry freshRegistry = new("small-graph", 2);
SubgraphRegistrationResult rejectedCommit = freshRegistry.Register(gap);
Check(
    "S26 拒绝结果不能登记成功",
    rejectedCommit is SubgraphRegistrationResult.Rejected && freshRegistry.Count == 0,
    $"count={freshRegistry.Count}");

Console.WriteLine();
Console.WriteLine(failures == 0
    ? "RESULT PASS: 26 checks, 0 failures"
    : $"RESULT FAIL: {failures} failure(s)");
return failures == 0 ? 0 : 1;

static ComponentId Register(ComponentCatalog catalog, string name, Type runtimeType)
{
  ComponentId id = new(catalog.Count);
  catalog.Register(new ComponentDescriptor(
      id,
      runtimeType,
      name,
      1,
      ComponentStorageKind.EntityValue,
      new ComponentOwner("subgraph-binding-test")));
  return id;
}

static ComponentBinding Bind(
    ComponentId component,
    string? slot = null,
    string? description = null)
{
  ComponentSlotId? slotId = null;
  if (slot is not null)
  {
    slotId = new ComponentSlotId(slot);
  }

  return new ComponentBinding(component, slotId, description);
}

static SubgraphSlot Slot(
    ComponentId component,
    string slot,
    string node,
    bool isOptional = false) =>
    new(component, new ComponentSlotId(slot), new NodeId(node), isOptional);

static SubgraphBoundary Boundary(
    string id,
    SubgraphSlot[] slots,
    string[] nodes,
    SubgraphExternalPort[]? externalPorts = null,
    ComponentId[]? requiredComponents = null)
{
  List<NodeId> nodeIds = [];
  foreach (string node in nodes)
  {
    nodeIds.Add(new NodeId(node));
  }

  return new SubgraphBoundary(
      new SubgraphId(id), slots, nodeIds, externalPorts, requiredComponents);
}

static string Placement(SubgraphBindingRecord record)
{
  IEnumerable<string> parts = record.Bindings
      .Select(bound => bound.Item.Component.Value + "@" + bound.Slot.Slot.Value)
      .OrderBy(text => text, StringComparer.Ordinal);
  return string.Join(";", parts);
}

static string DescribeRegistration(SubgraphRegistrationResult result) => result switch
{
  SubgraphRegistrationResult.Registered registered =>
      "Registered already=" + registered.WasAlreadyPresent,
  SubgraphRegistrationResult.Rejected rejected =>
      "Rejected " + string.Join(" / ", rejected.Diagnostics.Select(d => d.Code.ToString())),
  _ => result.ToString() ?? string.Empty,
};

static string Describe(SubgraphBindingResult result) => result switch
{
  SubgraphBindingResult.Success success => "Success " + success.Record,
  SubgraphBindingResult.Rejected rejected =>
      "Rejected " + string.Join(" / ", rejected.Diagnostics.Select(d => d.Code.ToString())),
  _ => result.ToString() ?? string.Empty,
};
