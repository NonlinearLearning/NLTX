using System;
using System.Collections.Generic;
using Terraria.Share.Entities;
using Terraria.Share.Liquid;
using Terraria.Share.Movement;
using Terraria.Share.Physics;

namespace Terraria.Unshared.Projectiles;

/// <summary>Turns one recipe into an entity definition without knowing any content family.</summary>
/// <remarks>
/// 折叠函数是本计划的核心：它只做「两遍遍历 + 前置能力组 + 完整性校验」，不含任何族名。
/// 新增一个内容族只需要写一个新 section，不需要动这里——连续三处（codec 字面量、装配函数、
/// 定义构造函数）排队改的时代到此结束。
/// <para>
/// 两遍折叠先收集内容声明，再构造组件，保证 section 顺序不承担运行时语义。
/// </para>
/// </remarks>
internal static class ProjectileComposition
{
  /// <summary>
  /// 共享空间协调系统的静默前置条件。缺任何一项，查询与回调都不会报错——弹体只是永远不动。
  /// </summary>
  private static readonly Type[] SpatialPrerequisiteTypes = [
      typeof(GroundingComponent),
      typeof(MovementCapabilityComponent),
      typeof(GravityCapabilityComponent),
      typeof(GravityConfigurationComponent),
      typeof(GravityStateComponent),
      typeof(TileCollisionCapabilityComponent),
      typeof(SubstepCapabilityComponent),
      // 空间协调器无条件读取液体交互能力：缺它时整个实体被跳过，弹体同样"永远不动"。
      // 因此这是无条件前置项，而不是"启用液体才要"的附加项。
      typeof(LiquidInteractionCapabilityComponent),
  ];

  public static EntityDefinition Create(ProjectileRecipe recipe) =>
      Create(recipe, binding: null);

  /// <summary>折叠配方，并让已校验的子图绑定核对折叠结果。</summary>
  /// <remarks>
  /// 绑定只做核对：它说明这份配方应当产出哪些组件，不决定工厂怎么写。核对失败说明内容声明
  /// 与它声明的子图边界脱节，属于装配接线错误，因此抛异常而不是返回拒绝值。
  /// </remarks>
  public static EntityDefinition Create(ProjectileRecipe recipe, ProjectileRecipeBinding? binding)
  {
    ArgumentNullException.ThrowIfNull(recipe);

    ProjectileSectionContext context = new(recipe.Id);
    ProjectileCompositionParameters parameters = new();
    foreach (IProjectileSection section in recipe.Sections)
    {
      section.Collect(context, parameters);
    }

    // 折叠结束后立即封口：Contribute 期间再改数值说明有 section 越过了「只声明不收尾」的边界。
    parameters.Seal();

    EntityBuilder builder = new(recipe.EntityId);
    AddSpatialPrerequisites(builder, parameters);
    foreach (IProjectileSection section in recipe.Sections)
    {
      section.Contribute(context, parameters, builder);
    }

    EntityDefinition definition = builder.Build();
    EnsureSpatialPrerequisites(recipe.Id, definition, parameters);
    binding?.EnsureSatisfied(recipe.Id, definition);
    return definition;
  }

  /// <summary>添加共享空间管线要求的前置能力组。</summary>
  /// <remarks>
  /// 由本函数统一添加，而不让任何内容族"顺带"完成：否则删掉某个 section 会静默拆掉运动能力，
  /// 而症状是"弹体不动"，离原因很远。
  /// </remarks>
  private static void AddSpatialPrerequisites(
      EntityBuilder builder,
      ProjectileCompositionParameters parameters)
  {
    builder
        .Add(() => GroundingComponent.Airborne)
        // maximumSpeed 取 0 表示不钳制（SpatialSimulationSystem 只在 >0 时生效）。
        .Add(() => new MovementCapabilityComponent(
            enabled: true,
            maximumSpeed: 0f,
            acceleration: 0f,
            canJump: false,
            jumpSpeed: 0f,
            mode: parameters.MovementMode))
        .Add(() => new TileCollisionCapabilityComponent(
            Enabled: parameters.TileCollisionEnabled))
        .Add(() => new SubstepCapabilityComponent(parameters.SubstepCount));
  }

  /// <summary>把所有静默前置条件变成带内容 id 与缺失类型名的异常。</summary>
  private static void EnsureSpatialPrerequisites(
      ProjectileId id,
      EntityDefinition definition,
      ProjectileCompositionParameters parameters)
  {
    List<string> missing = [];
    foreach (Type required in SpatialPrerequisiteTypes)
    {
      if (!definition.Provides(required))
      {
        missing.Add(required.Name);
      }
    }

    if (parameters.LiquidEnabled)
    {
      // 启用液体却缺 contact 组件时，液体策略是一个没人读的开关，等于内容声明被静默忽略。
      // 交互能力本身已在前置组里无条件校验，这里只补启用态才需要的接触状态件。
      RequireMissing<LiquidContactComponent>(definition, missing);
    }

    if (missing.Count != 0)
    {
      throw new InvalidOperationException(
          string.Concat(
              "Projectile composition '",
              id.Value,
              "' is missing required components: ",
              string.Join(", ", missing),
              "."));
    }
  }

  private static void RequireMissing<TComponent>(EntityDefinition definition, List<string> missing)
  {
    if (!definition.Provides(typeof(TComponent)))
    {
      missing.Add(typeof(TComponent).Name);
    }
  }
}
