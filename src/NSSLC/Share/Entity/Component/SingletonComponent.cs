using System;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;

namespace Terraria.Share.Entities;

/// <summary>Locates the single entity that carries a world-scoped singleton component.</summary>
/// <remarks>
/// <para>
/// World-scoped queues are attached to one dedicated entity so that no domain receives another
/// domain's mutable object through its constructor. The query description is immutable and built
/// once per component type, so this holds no mutable shared state.
/// </para>
/// <para>
/// 同一组件出现两个宿主实体时直接抛错，不静默取其中一个：生产者写 A、消费者读 B 时
/// 现象是"队列永远为空"，排查成本远高于一条明确的异常。
/// </para>
/// <para>
/// 查询与计数只有这一份实现：各域入口（玩家提交事实、世界掉落事实等）只决定组合期缺宿主时
/// 要不要创建，以及缺失诊断怎么写。
/// </para>
/// </remarks>
internal static class SingletonComponent<T>
    where T : class
{
  private static readonly QueryDescription Query = new QueryDescription().WithAll<T>();

  /// <summary>Reads the one host, or throws the caller's missing message.</summary>
  public static T Require(ArchWorld world, string missingMessage)
  {
    ArgumentNullException.ThrowIfNull(world);
    return TryFind(world, out T? existing)
        ? existing!
        : throw new InvalidOperationException(missingMessage);
  }

  /// <summary>
  /// Reads the one host, creating the component (and its host entity) first when the world has none.
  /// </summary>
  /// <remarks>
  /// 工厂参数放在这里而不是类型上，现有的 <see cref="Require"/> 调用因此沿用原有泛型约束：
  /// 只有需要在组合期补齐宿主的类型才提供工厂。
  /// </remarks>
  public static T Ensure(ArchWorld world, Func<T> create)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(create);
    if (TryFind(world, out T? existing))
    {
      return existing!;
    }

    T created = create();
    ArchEntity host = world.Create();
    world.Add(host, created);
    return created;
  }

  /// <summary>Finds the one host; <c>false</c> when the world has none.</summary>
  public static bool TryFind(ArchWorld world, out T? component)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArchEntity componentEntity = default;
    int found = 0;
    world.Query(
        in Query,
        (ArchEntity candidate) =>
        {
          componentEntity = candidate;
          found++;
        });

    if (found > 1)
    {
      throw new InvalidOperationException(
          $"Exactly one entity may carry {typeof(T).Name}, but {found} do. " +
          "A world-scoped queue with two hosts splits producers from consumers.");
    }

    if (found == 0)
    {
      component = null;
      return false;
    }

    component = world.Get<T>(componentEntity);
    return true;
  }
}
