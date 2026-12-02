using System;
using System.Collections.Generic;
using Terraria.Scheduling;
using Terraria.Scheduling.Binding;

namespace Terraria.Unshared.Projectiles;

/// <summary>Calls the single subgraph binding entry when a projectile recipe is assembled.</summary>
/// <remarks>
/// 这里是配方装配的接线点：把配方声明的组件组合交给 <see cref="SubgraphDeclaration.Add" />，
/// 把成功结果转成 <see cref="ProjectileRecipeBinding" />。它不创建实体、不跑工厂、不碰世界，
/// 也不改变 <see cref="Terraria.Share.Entities.EntityBuilder" /> 的既有语义——绑定只回答
/// 「这份组合对应哪个子图」，组件构造仍然只由折叠函数负责。
/// </remarks>
public static class ProjectileRecipeAssembly
{
  /// <summary>Binds one recipe's component composition to a declared subgraph.</summary>
  /// <param name="declaration">The declaration the recipe was written against.</param>
  /// <param name="recipeId">The recipe id, used in diagnostics.</param>
  /// <param name="components">The component identities this recipe composes.</param>
  /// <returns>The checked binding, ready for the composition to consume.</returns>
  /// <exception cref="ArgumentNullException">
  /// <paramref name="declaration"/> or <paramref name="components"/> is null.
  /// </exception>
  /// <exception cref="InvalidOperationException">The declaration rejected this composition.</exception>
  public static ProjectileRecipeBinding Bind(
      SubgraphDeclaration declaration,
      ProjectileId recipeId,
      IEnumerable<ComponentId> components)
  {
    ArgumentNullException.ThrowIfNull(declaration);
    ArgumentNullException.ThrowIfNull(components);

    List<ComponentBinding> items = [];
    foreach (ComponentId component in components)
    {
      items.Add(new ComponentBinding(component));
    }

    SubgraphBindingResult result = declaration.Add(items);
    if (result is SubgraphBindingResult.Rejected rejected)
    {
      throw new InvalidOperationException(
          $"Projectile recipe '{recipeId}' was rejected by definition " +
          $"'{declaration.DefinitionId}' v{declaration.Version}: {Describe(rejected)}");
    }

    SubgraphBindingRecord record = ((SubgraphBindingResult.Success)result).Record;

    Dictionary<ComponentId, Type> types = [];
    foreach (BoundBinding bound in record.Bindings)
    {
      if (!declaration.TryGetRuntimeType(bound.Slot.Component, out Type runtimeType))
      {
        throw new InvalidOperationException(
            $"Bound component '{bound.Slot.Component}' has no runtime type in the catalog.");
      }

      types[bound.Slot.Component] = runtimeType;
    }

    return new ProjectileRecipeBinding(record, types);
  }

  private static string Describe(SubgraphBindingResult.Rejected rejected)
  {
    List<string> parts = [];
    foreach (SubgraphBindingDiagnostic diagnostic in rejected.Diagnostics)
    {
      parts.Add(diagnostic.ToString());
    }

    return string.Join(" | ", parts);
  }
}
