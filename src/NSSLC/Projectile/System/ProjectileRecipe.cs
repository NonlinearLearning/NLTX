using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Terraria.Share.Entities;

namespace Terraria.Unshared.Projectiles;

/// <summary>Pairs one content id with the sections that compose its entity, plus the folded result.</summary>
/// <remarks>
/// 配方只回答「谁参与装配」，装配结果由 <see cref="ProjectileComposition" /> 折叠得出。
/// 组合在构造时就算完：编目只登记配方，不调用装配函数——否则"登记了内容但没有生成路径"
/// 这个中间态就没有任何东西挡得住。
/// <para>
/// 顺序不承载语义：两遍折叠（先 <see cref="IProjectileSection.Collect" /> 再
/// <see cref="IProjectileSection.Contribute" />）已经消除了"谁先谁后决定结果"的可能。
/// </para>
/// </remarks>
public sealed class ProjectileRecipe
{
  private readonly IProjectileSection[] _sections;

  public ProjectileRecipe(ProjectileId id, IEnumerable<IProjectileSection> sections)
      : this(id, sections, binding: null)
  {
  }

  /// <summary>用一份已校验的子图绑定装配配方。</summary>
  /// <param name="id">内容 id。</param>
  /// <param name="sections">参与装配的内容族。</param>
  /// <param name="binding">装配接线处的绑定结果；为 null 时沿用无绑定的旧路径。</param>
  /// <exception cref="ArgumentException">id 无效、section 为空或参数为 null。</exception>
  /// <exception cref="InvalidOperationException">折叠结果与绑定声明的组件集合不一致。</exception>
  public ProjectileRecipe(
      ProjectileId id,
      IEnumerable<IProjectileSection> sections,
      ProjectileRecipeBinding? binding)
  {
    if (!id.IsValid)
    {
      throw new ArgumentException("A projectile recipe id is required.", nameof(id));
    }

    ArgumentNullException.ThrowIfNull(sections);
    Id = id;
    EntityId = new EntityId($"projectile/{id}");
    _sections = [.. sections];
    Sections = Array.AsReadOnly(_sections);
    if (_sections.Length == 0)
    {
      throw new ArgumentException(
          "A projectile recipe needs at least one section.", nameof(sections));
    }

    Binding = binding;
    Composition = ProjectileComposition.Create(this, binding);
  }

  public ProjectileId Id { get; }

  /// <summary>内容定义 id 到实体组合定义 id 的唯一映射，注册与查表共用。</summary>
  public EntityId EntityId { get; }

  /// <summary>Sections in declaration order; order carries no meaning.</summary>
  /// <remarks>
  /// 返回的是 <see cref="ReadOnlyCollection{T}" /> 包装而不是底层数组：调用方既不能强转成
  /// <c>IProjectileSection[]</c> 替换元素，也不能通过 <see cref="IList{T}" /> 写回，
  /// 因此 <see cref="TryGetSection{TSection}" /> 与构造时缓存的 <see cref="Composition" /> 不会脱节。
  /// </remarks>
  public IReadOnlyList<IProjectileSection> Sections { get; }

  /// <summary>构造时折叠出的实体组合定义；只读，可被反复生成使用。</summary>
  public EntityDefinition Composition { get; }

  /// <summary>装配接线处校验过的子图绑定；未经绑定的旧路径为 null。</summary>
  public ProjectileRecipeBinding? Binding { get; }

  /// <summary>查找本族 section；内容族没参与时返回 false。</summary>
  public bool TryGetSection<TSection>(out TSection section)
      where TSection : class, IProjectileSection
  {
    foreach (IProjectileSection candidate in _sections)
    {
      if (candidate is TSection match)
      {
        section = match;
        return true;
      }
    }

    section = null!;
    return false;
  }

  /// <summary>按当前 section 列表重新折叠一次；影子对照与测试用，生产路径读 <see cref="Composition" />。</summary>
  public EntityDefinition CreateComposition()
  {
    return ProjectileComposition.Create(this, Binding);
  }
}
