using System;
using System.Collections.Generic;
using Terraria.Share.Emission;
using Terraria.Share.Entities;

namespace Terraria.Unshared.Projectiles;

/// <summary>Immutable-after-sealing directory of projectile content recipes.</summary>
/// <remarks>
/// 编目只登记配方：装配已经在 <see cref="ProjectileRecipe" /> 构造时完成，
/// <see cref="Register" /> 不调用任何装配函数，因此新增一族不需要动这里。
/// <para>
/// 它同时实现两个只读端口：<see cref="IEntityDefinitionResolver" /> 供生成 owner 按定义 id 取组合，
/// <see cref="IEmissionContentResolver" /> 供发射接缝把内容 id 翻成定义 id。两件事都只是查表，
/// 内容理解留在本域，发射与生成都不需要认识投射物类型。
/// </para>
/// </remarks>
public sealed class ProjectileCatalog : IEntityDefinitionResolver, IEmissionContentResolver
{
  private readonly Dictionary<ProjectileId, ProjectileRecipe> _recipes = [];
  private readonly EntityRegistry _entityDefinitions = new();
  private bool _sealed;

  /// <summary>Registered recipe count. Used by content loading and verification.</summary>
  public int Count => _recipes.Count;

  /// <summary>Registered recipes in registration order.</summary>
  public IReadOnlyCollection<ProjectileRecipe> Recipes => _recipes.Values;

  /// <summary>True once <see cref="Seal" /> has run; no further registrations are accepted.</summary>
  public bool IsSealed => _sealed;

  public void Register(ProjectileRecipe recipe)
  {
    ArgumentNullException.ThrowIfNull(recipe);
    if (_sealed)
    {
      throw new InvalidOperationException("The projectile definition catalog is sealed.");
    }

    if (!_recipes.TryAdd(recipe.Id, recipe))
    {
      throw new InvalidOperationException(
          $"Projectile definition {recipe.Id} is already registered.");
    }

    // 内容配方与实体组合定义同时登记：两者必须成对存在，避免"有内容但没有生成路径"的中间态。
    _entityDefinitions.Register(recipe.Composition);
  }

  public void Seal()
  {
    _sealed = true;
  }

  public bool TryGet(ProjectileId id, out ProjectileRecipe recipe)
  {
    return _recipes.TryGetValue(id, out recipe!);
  }

  public ProjectileRecipe Get(ProjectileId id)
  {
    if (!TryGet(id, out ProjectileRecipe recipe))
    {
      throw new KeyNotFoundException($"Projectile definition {id} is not registered.");
    }

    return recipe;
  }

  /// <summary>Resolves one paired entity composition by its definition id.</summary>
  /// <remarks>
  /// 生成 owner 只认实体定义 id；内容 id 到定义 id 的映射留在本目录，
  /// 因此生成方既不需要知道投射物内容族，也不需要看到可写的定义注册表。
  /// </remarks>
  public bool TryResolve(EntityId id, out EntityDefinition definition)
  {
    return _entityDefinitions.TryGet(id, out definition!);
  }

  /// <summary>Resolves one content id text to the entity definition it spawns.</summary>
  /// <remarks>
  /// 发射意图只携带内容 id 文本（共享层不依赖非共享领域类型），这条查表就是那次翻译：
  /// 内容 id → 配方 → 配对定义 id。未知或空 id 返回 false，由发射接缝记
  /// <see cref="EmissionDrainStatus.DefinitionUnknown" />。
  /// </remarks>
  public bool TryResolve(string contentId, out EntityId definition)
  {
    if (string.IsNullOrWhiteSpace(contentId) ||
        !_recipes.TryGetValue(new ProjectileId(contentId), out ProjectileRecipe? recipe))
    {
      definition = default;
      return false;
    }

    definition = recipe.EntityId;
    return true;
  }
}
