using System.Reflection;
using Terraria.Scheduling.Dag;

// 设计文档 §3.1 的 API 形状与实现的一致性（验证类型：contract）。
//
// 设计里给了一段"概念 API"。它说"不是当前生产代码签名"，但形状必须对得上，
// 否则读设计的人会以为存在设计里写而没有的东西。
//
// 本探针逐条核对：设计里出现的每个公开成员，实现里都存在且签名相容。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

Assembly assembly = typeof(SegmentDag).Assembly;

Type Require(string name)
{
  Type? type = assembly.GetType("Terraria.Scheduling.Dag." + name);
  return type ?? throw new InvalidOperationException("missing type " + name);
}

bool HasMember(Type type, string member, params Type[] parameterTypes)
{
  foreach (MemberInfo m in type.GetMembers(BindingFlags.Public | BindingFlags.Instance |
      BindingFlags.Static | BindingFlags.DeclaredOnly))
  {
    if (m.Name != member)
    {
      continue;
    }

    if (parameterTypes.Length == 0)
    {
      // 只要求"存在这个成员"：属性、无参方法、有参方法都算。
      return true;
    }

    if (m is MethodInfo method)
    {
      ParameterInfo[] ps = method.GetParameters();
      if (ps.Length == parameterTypes.Length &&
          ps.Select(p => p.ParameterType).SequenceEqual(parameterTypes))
      {
        return true;
      }
    }
  }

  return false;
}

// §3.1：LogicalEndpointRef 三个 case
Type endpoint = Require("LogicalEndpointRef");
Check(
    "design-3-1-endpoint-has-update-start-end",
    endpoint.GetNestedType("Update") is not null &&
        endpoint.GetNestedType("Start") is not null &&
        endpoint.GetNestedType("End") is not null,
    "LogicalEndpointRef.Update / .Start / .End all present");

// §3.1：LogicalUpdateDag / NetworkDag 的 Create 与只读集合
Type logical = Require("LogicalUpdateDag");
Type network = Require("NetworkDag");
Check(
    "design-3-1-source-graphs-expose-create-and-readonly-collections",
    HasMember(logical, "Create") && HasMember(logical, "Nodes") && HasMember(logical, "Edges") &&
        HasMember(network, "Create") && HasMember(network, "Nodes") && HasMember(network, "Edges"),
    "Create / Nodes / Edges on both");

// §3.1：NetworkAnchor 三个 case
Type anchor = Require("NetworkAnchor");
Check(
    "design-3-1-anchor-has-on-edge-before-start-after-end",
    anchor.GetNestedType("OnLogicalEdge") is not null &&
        anchor.GetNestedType("BeforeLogicalStart") is not null &&
        anchor.GetNestedType("AfterLogicalEnd") is not null,
    "OnLogicalEdge / BeforeLogicalStart / AfterLogicalEnd all present");

// §3.1：NetworkPlacement(Node, Anchor)
Type placement = Require("NetworkPlacement");
Check(
    "design-3-1-placement-carries-node-and-anchor",
    HasMember(placement, "Node") && HasMember(placement, "Anchor"),
    "Node + Anchor properties");

// §3.1：SegmentNodeRef 三个 case + LogicalBoundaryKind
Type nodeRef = Require("SegmentNodeRef");
Type boundaryKind = Require("LogicalBoundaryKind");
Check(
    "design-3-1-segment-node-ref-has-logical-network-boundary",
    nodeRef.GetNestedType("Logical") is not null &&
        nodeRef.GetNestedType("Network") is not null &&
        nodeRef.GetNestedType("Boundary") is not null &&
        Enum.GetNames(boundaryKind).SequenceEqual(["Start", "End"]),
    "Logical / Network / Boundary + LogicalBoundaryKind{Start,End}");

// §3.1：SegmentDag.Nodes / Edges / GraphHash
Type dag = Require("SegmentDag");
Check(
    "design-3-1-segment-dag-exposes-nodes-edges-hash",
    HasMember(dag, "Nodes") && HasMember(dag, "Edges") && HasMember(dag, "GraphHash"),
    "Nodes / Edges / GraphHash");

// §3.1：SegmentCompilationResult.Success / Rejected + Rejected.Create + Diagnostics
Type result = Require("SegmentCompilationResult");
Type? rejected = result.GetNestedType("Rejected");
Check(
    "design-3-1-result-is-closed-with-success-and-rejected",
    result.GetNestedType("Success") is not null &&
        rejected is not null &&
        HasMember(rejected, "Create") &&
        HasMember(rejected, "Diagnostics"),
    "Success / Rejected{Create, Diagnostics}");

// §3.1：SegmentDagCompiler.Compile(LogicalUpdateDag, NetworkDag, IEnumerable<NetworkPlacement>)
Type compiler = Require("SegmentDagCompiler");
Check(
    "design-3-1-compiler-takes-two-graphs-and-placements",
    HasMember(compiler, "Compile", logical, network, typeof(IEnumerable<NetworkPlacement>)),
    "Compile(LogicalUpdateDag, NetworkDag, IEnumerable<NetworkPlacement>)");

// §2.1：NodeImplementationBinding 的职责由执行器承担，不是图类型
Type executor = assembly.GetType("Terraria.Scheduling.Dag.SegmentGraphExecutor" + (char)96 + "1")!;
Check(
    "design-2-1-implementation-binding-lives-in-the-executor-not-the-graph",
    assembly.GetType("Terraria.Scheduling.Dag.NodeImplementationBinding") is null &&
        executor is not null &&
        executor.GetMethods().Any(m => m.Name == "Create" &&
            m.GetParameters().Any(p => p.ParameterType.Name.StartsWith("IReadOnlyDictionary"))),
    "no NodeImplementationBinding type in the graph model; the executor takes the map");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: every public type and member the design's section 3.1 lists exists with a " +
      "compatible shape, and the implementation-binding responsibility sits in the executor as " +
      "section 2.1 requires, not in the graph.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
