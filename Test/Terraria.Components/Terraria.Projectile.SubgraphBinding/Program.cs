using System;
using System.Collections.Generic;
using System.Linq;
using Terraria.Scheduling;
using Terraria.Scheduling.Binding;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Liquid;
using Terraria.Unshared.Projectiles;

// 固定第 2 步的装配接线（验证类型：chain）。
//
// 固定四件事：
// 1. 真实投射物配方的组件组合经 SubgraphDeclaration.Add 绑定，并被折叠结果完整满足；
// 2. 绑定声明的组件集合与折叠结果不一致时装配立即失败，不会被静默放过；
// 3. 未经绑定的旧路径行为不变：Binding 为 null，组合照常生成且组件集合一致；
// 4. EntityBuilder 的重复组件拒绝语义未被改动——新入口不寄生在它身上。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

// 投射物折叠无条件要求空间管线的前置能力，因此这里把三个内容族都带上，
// 让配方产出真实的完整组件集合，而不是只测 basics 一个族。
static IProjectileSection[] Sections() =>
[
    new ProjectileBasicsSection(
        extraUpdates: 0,
        lifetimeTicks: 300,
        collideWithTiles: true,
        ignoreOwner: false,
        colliderWidth: 8f,
        colliderHeight: 8f,
        attackDefinitionId: new CombatAttackId("test"),
        damageType: DamageType.Ranged,
        baseDamage: 10),
    new ProjectileGravitySection(enabled: true, strength: 0.4f, maximumFallSpeed: 10f),
    new ProjectileLiquidSection(enabled: false, affectedLiquids: LiquidContactFlags.None),
];

// 1) 旧路径：不传绑定，行为不变
ProjectileRecipe legacy = new(new ProjectileId("test/basics"), Sections());
Check(
    "P01 未接线的旧路径仍能折叠且 Binding 为空",
    legacy.Binding is null && legacy.Composition.ComponentTypes.Count > 0,
    "types=" + legacy.Composition.ComponentTypes.Count);

// 2) 用折叠结果自身的组件集合声明边界，再走真实绑定
ComponentCatalog catalog = new();
Dictionary<Type, ComponentId> ids = [];
int next = 0;
foreach (Type type in legacy.Composition.ComponentTypes)
{
  ComponentId id = new(next++);
  catalog.Register(new ComponentDescriptor(
      id,
      type,
      type.Name,
      1,
      ComponentStorageKind.EntityValue,
      new ComponentOwner("projectile-subgraph-test")));
  ids[type] = id;
}

List<SubgraphSlot> slots = [];
foreach (KeyValuePair<Type, ComponentId> entry in ids)
{
  slots.Add(new SubgraphSlot(
      entry.Value,
      new ComponentSlotId("projectile/" + entry.Key.Name),
      new NodeId("ProjectileNode")));
}

SubgraphDeclaration declaration = new(
    catalog,
    "projectile-basics",
    1,
    [
      new SubgraphBoundary(
          new SubgraphId("S_projectile_basics"), slots, [new NodeId("ProjectileNode")]),
    ]);

ProjectileRecipeBinding binding = ProjectileRecipeAssembly.Bind(
    declaration,
    new ProjectileId("test/basics"),
    [.. ids.Values]);

ProjectileRecipe bound = new(new ProjectileId("test/basics"), Sections(), binding);

Check(
    "P02 真实配方的绑定被折叠结果完整满足",
    bound.Binding is not null && bound.Composition.ComponentTypes.Count == ids.Count,
    "subgraph=" + bound.Binding?.Subgraph + " types=" + bound.Composition.ComponentTypes.Count);

Check(
    "P03 绑定路径与旧路径产出同一组件集合",
    new HashSet<Type>(bound.Composition.ComponentTypes)
        .SetEquals(legacy.Composition.ComponentTypes),
    "component types identical");

// 3) 绑定少声明一个组件时装配立即失败
List<SubgraphSlot> partialSlots = [.. slots.Take(slots.Count - 1)];
SubgraphDeclaration partial = new(
    catalog,
    "projectile-basics",
    1,
    [new SubgraphBoundary(new SubgraphId("S_partial"), partialSlots, [new NodeId("ProjectileNode")])]);

bool mismatchCaught = false;
string mismatchDetail = string.Empty;
try
{
  ProjectileRecipeBinding incomplete = ProjectileRecipeAssembly.Bind(
      partial,
      new ProjectileId("test/basics"),
      [.. ids.Values.Take(ids.Count - 1)]);
  _ = new ProjectileRecipe(new ProjectileId("test/basics"), Sections(), incomplete);
}
catch (InvalidOperationException error)
{
  mismatchCaught = true;
  mismatchDetail = error.Message.Length > 90 ? error.Message[..90] : error.Message;
}

Check("P04 绑定与折叠结果不一致时装配失败", mismatchCaught, mismatchDetail);

// 4) 歧义绑定在装配接线处暴露为失败
SubgraphDeclaration ambiguous = new(
    catalog,
    "projectile-basics",
    1,
    [
      new SubgraphBoundary(new SubgraphId("S_a"), slots, [new NodeId("ProjectileNode")]),
      new SubgraphBoundary(new SubgraphId("S_b"), slots, [new NodeId("ProjectileNode")]),
    ]);

bool ambiguityCaught = false;
try
{
  _ = ProjectileRecipeAssembly.Bind(ambiguous, new ProjectileId("test/basics"), [.. ids.Values]);
}
catch (InvalidOperationException)
{
  ambiguityCaught = true;
}

Check("P05 歧义绑定在装配接线处失败", ambiguityCaught, "InvalidOperationException");

// 5) 同一绑定的两个实体：共享静态结构，可变组件隔离
Terraria.Share.Entities.EntityComponentSet firstInstance = bound.Composition.CreateComponents();
Terraria.Share.Entities.EntityComponentSet secondInstance = bound.Composition.CreateComponents();

bool sameTypeSet = new HashSet<Type>(firstInstance.ComponentTypes)
    .SetEquals(secondInstance.ComponentTypes);
bool distinctValues = firstInstance.Values.Count == secondInstance.Values.Count &&
    firstInstance.Values.Zip(secondInstance.Values, (left, right) => left.Value)
        .Zip(secondInstance.Values, (leftValue, right) => !ReferenceEquals(leftValue, right.Value))
        .All(identical => identical);

Check(
    "P07 同一绑定的两个实体共享组件类型集合",
    sameTypeSet && firstInstance.Values.Count == secondInstance.Values.Count,
    "types=" + firstInstance.Values.Count);

Check(
    "P08 两个实体拿到各自的组件实例",
    distinctValues,
    "value instances distinct");

// 6) EntityBuilder 的既有语义未被改动
bool duplicateRejected = false;
try
{
  _ = new EntityBuilder(new EntityId("dup")).Add(() => 1).Add(() => 2);
}
catch (InvalidOperationException)
{
  duplicateRejected = true;
}

Check("P06 EntityBuilder 仍拒绝重复组件类型", duplicateRejected, "unchanged");

Console.WriteLine();
Console.WriteLine(failures == 0
    ? "RESULT PASS: 8 checks, 0 failures"
    : "RESULT FAIL: " + failures + " failure(s)");
return failures == 0 ? 0 : 1;
