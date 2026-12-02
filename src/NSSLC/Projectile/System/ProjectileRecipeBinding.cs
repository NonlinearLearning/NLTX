using System;
using System.Collections.Generic;
using Terraria.Scheduling;
using Terraria.Scheduling.Binding;
using Terraria.Share.Entities;

namespace Terraria.Unshared.Projectiles;

/// <summary>The checked subgraph binding one projectile recipe was assembled from.</summary>
/// <remarks>
/// 绑定在配方装配接线处产生，由 <see cref="ProjectileComposition" /> 消费。它保存的是静态契约：
/// 选了哪个子图、每个槽位落在哪个源节点、当时用的定义版本。它不含组件实例、不持有工厂，
/// 也不改变 <see cref="EntityBuilder" /> 的既有语义。
/// <para>
/// 这里保留组件身份到运行时类型的映射，因为折叠函数产出的是 <see cref="Type" />，
/// 而绑定记录只认稳定身份。映射在声明期解析一次并封存，避免运行期再查编目。
/// </para>
/// </remarks>
public sealed class ProjectileRecipeBinding
{
  private readonly IReadOnlyDictionary<ComponentId, Type> _types;

  internal ProjectileRecipeBinding(
      SubgraphBindingRecord record,
      IReadOnlyDictionary<ComponentId, Type> types)
  {
    Record = record;
    _types = types;
  }

  /// <summary>Gets the committed binding contract.</summary>
  public SubgraphBindingRecord Record { get; }

  /// <summary>Gets the selected subgraph identity.</summary>
  public SubgraphId Subgraph => Record.Subgraph;

  /// <summary>Gets the definition version this binding was resolved against.</summary>
  public long DefinitionVersion => Record.DefinitionVersion;

  /// <summary>Gets the component types this binding declares as bound slots.</summary>
  public IReadOnlyCollection<Type> BoundComponentTypes => [.. _types.Values];

  /// <summary>Verifies that a folded definition produces exactly the bound components.</summary>
  /// <param name="recipeId">The recipe id, used in the failure message.</param>
  /// <param name="definition">The folded entity definition.</param>
  /// <exception cref="ArgumentNullException"><paramref name="definition"/> is null.</exception>
  /// <exception cref="InvalidOperationException">
  /// The definition misses a bound component or produces one the binding never declared.
  /// </exception>
  public void EnsureSatisfied(ProjectileId recipeId, EntityDefinition definition)
  {
    ArgumentNullException.ThrowIfNull(definition);

    List<string> missing = [];
    foreach (Type bound in _types.Values)
    {
      if (!definition.Provides(bound))
      {
        missing.Add(bound.Name);
      }
    }

    List<string> undeclared = [];
    foreach (Type produced in definition.ComponentTypes)
    {
      bool declared = false;
      foreach (Type bound in _types.Values)
      {
        if (bound == produced)
        {
          declared = true;
          break;
        }
      }

      if (!declared)
      {
        undeclared.Add(produced.Name);
      }
    }

    if (missing.Count != 0 || undeclared.Count != 0)
    {
      throw new InvalidOperationException(
          $"Projectile recipe '{recipeId}' does not match its subgraph binding " +
          $"'{Record.Subgraph}' (v{Record.DefinitionVersion}). " +
          Describe("missing", missing) +
          Describe("undeclared", undeclared));
    }
  }

  /// <inheritdoc/>
  public override string ToString() =>
      $"{Record.Subgraph} v{Record.DefinitionVersion} slots={_types.Count}";

  private static string Describe(string label, IReadOnlyList<string> names) =>
      names.Count == 0 ? string.Empty : $"{label}: {string.Join(", ", names)}. ";
}
