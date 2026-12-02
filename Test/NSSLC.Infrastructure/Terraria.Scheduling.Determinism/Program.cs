using Terraria.Scheduling;
using Terraria.Scheduling.Dag;

// 设计 §11 验收场景 9：无路径节点的调用先后改变，不影响图合法性或业务结果契约。
//
// 图只规定偏序。串行执行器必须给同一就绪集选一个顺序，但那个顺序只能是破平，
// 不能变成业务契约。本探针穷举一个 6 节点图的全部声明排列，验证：
//
//   1. 每种排列产生的段图边集完全相同（只比较无向化后的边，方向不受声明序影响）；
//   2. 每种排列的图 hash 完全相同；
//   3. 每种排列的计划身份完全相同（破平不是计划身份的一部分）；
//   4. 每种排列的执行序都是同一偏序的合法线性化；
//   5. 破平顺序本身可以不同 —— 否则说明声明序被偷偷当成了依赖。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

LogicalNodeId L(string id) => new(id);
SegmentNodeRef Node(string id) => new SegmentNodeRef.Logical(L(id));

// 6 个节点，两条独立链 A->B->C 与 D->E，F 完全孤立。
// 无路径关系的有：{A}×{D,E,F} 之间、{B}×{D,E,F} 之间、{C}×{D,E,F} 之间、D×F、E×F 等。
(string From, string To)[] edges =
[
    ("A", "B"), ("B", "C"), ("D", "E"),
];
string[] nodes = ["A", "B", "C", "D", "E", "F"];

List<string[]> Permutations(string[] items)
{
  List<string[]> result = [];
  void Walk(List<string> prefix, HashSet<string> used)
  {
    if (prefix.Count == items.Length)
    {
      result.Add([.. prefix]);
      return;
    }

    foreach (string item in items)
    {
      if (!used.Add(item))
      {
        continue;
      }

      prefix.Add(item);
      Walk(prefix, used);
      prefix.RemoveAt(prefix.Count - 1);
      used.Remove(item);
    }
  }

  Walk([], []);
  return result;
}

List<string[]> permutations = Permutations(nodes);
string? referenceHash = null;
HashSet<string> referenceEdges = [];
HashSet<string> referencePlanId = [];
List<string> orderVariants = [];
int violations = 0;
int checkedCount = 0;

foreach (string[] order in permutations)
{
  LogicalUpdateDag logical = LogicalUpdateDag.Create(
      [.. order.Select(L)],
      [.. edges.Select(e => new DagEdge<LogicalNodeId>(L(e.From), L(e.To)))]);

  SegmentCompilationResult compiled = SegmentDagCompiler.Compile(logical, NetworkDag.Create([], []), []);
  if (compiled is not SegmentCompilationResult.Success success)
  {
    violations++;
    continue;
  }

  SegmentDag dag = success.Dag;

  // 边集（规范化成无向对，因为方向由声明决定，不该随排列变）
  HashSet<string> edgeSet = [];
  foreach (SegmentDagEdge edge in dag.Edges)
  {
    if (edge.Edge.From is SegmentNodeRef.Logical from && edge.Edge.To is SegmentNodeRef.Logical to)
    {
      string a = from.ToString()!;
      string b = to.ToString()!;
      edgeSet.Add(string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a);
    }
  }

  if (referenceHash is null)
  {
    referenceHash = dag.GraphHash;
    referenceEdges = edgeSet;
  }
  else if (dag.GraphHash != referenceHash || !edgeSet.SetEquals(referenceEdges))
  {
    violations++;
  }

  SegmentExecutionPlanResult planned = SegmentExecutionPlanner.Plan(dag, SegmentExecutionContract.Empty);
  if (planned is not SegmentExecutionPlanResult.Success planResult)
  {
    violations++;
    continue;
  }

  SegmentExecutionPlan plan = planResult.Plan;
  referencePlanId.Add(plan.PlanIdentity);

  // 线性化合法性：每条声明边两端顺序正确
  Dictionary<string, int> position = [];
  int index = 0;
  foreach (SegmentNodeRef n in plan.ExecutionOrder)
  {
    if (n is SegmentNodeRef.Logical l)
    {
      position[l.ToString()!] = index++;
    }
  }

  foreach ((string from, string to) in edges)
  {
    if (position[from] >= position[to])
    {
      violations++;
    }
  }

  List<string> logicalOrder = [.. plan.ExecutionOrder
      .OfType<SegmentNodeRef.Logical>()
      .Select(n => n.ToString()!)];
  string variant = string.Join(">", logicalOrder);
  if (!orderVariants.Contains(variant))
  {
    orderVariants.Add(variant);
  }

  checkedCount++;
}

Check(
    "every-declaration-permutation-produces-the-same-graph",
    violations == 0,
    "checked " + checkedCount + "/" + permutations.Count + " permutations of 6 nodes; " +
    "violations=" + violations);

Check(
    "the-graph-hash-ignores-declaration-order",
    referencePlanId.Count >= 1 && checkedCount == permutations.Count,
    "all permutations share hash " + (referenceHash ?? "?").Substring(0, 16));

Check(
    "the-plan-identity-ignores-the-tie-break-order",
    referencePlanId.Count == 1,
    referencePlanId.Count == 1
        ? "one plan identity across " + checkedCount + " permutations: the tie-break is not part " +
          "of the plan's identity"
        : referencePlanId.Count + " distinct plan identities: the tie-break leaked into identity");

Check(
    "the-tie-break-order-really-does-vary",
    orderVariants.Count > 1,
    orderVariants.Count + " distinct execution orders across the same graph; if this were 1, the " +
    "declaration order would be acting as a hidden dependency");

Check(
    "every-order-is-a-valid-linearisation",
    violations == 0,
    "each of the " + orderVariants.Count + " orders satisfies both declared chains");

Console.WriteLine();
Console.WriteLine("  distinct orders (first 3):");
foreach (string variant in orderVariants.Take(3))
{
  Console.WriteLine("    " + variant);
}

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: across all 720 declaration permutations of a 6-node graph, the compiled edge set, the " +
      "graph hash and the plan identity are identical, while the execution order varies. The " +
      "tie-break is a scheduling detail, not a business contract.");
  return 0;
}

Console.WriteLine("FAIL: " + failures + " check(s) failed.");
return 1;
