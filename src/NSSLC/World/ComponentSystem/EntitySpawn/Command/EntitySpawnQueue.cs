using System;
using ArchWorld = Arch.Core.World;

namespace Terraria.Share.Entities;

/// <summary>Locates the single entity that carries the entity spawn request queue.</summary>
/// <remarks>
/// 生产者经由本类入队，不直接依赖单例定位约定，也不持有别人的可变对象。
/// 入队不校验定义是否存在：那是生成 owner 排空时的职责，本类型只保证请求被记进所属 tick。
/// </remarks>
public static class EntitySpawnQueue
{
  /// <summary>Locates the single entity that carries the spawn queue.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
  /// <exception cref="InvalidOperationException">No spawn queue entity exists in the world.</exception>
  public static EntitySpawnQueueComponent Require(ArchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    return SingletonComponent<EntitySpawnQueueComponent>.Require(
        world,
        "An EntitySpawnQueueComponent entity must exist before spawns are recorded.");
  }

  /// <summary>Queues one creation request for the tick it declares.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
  /// <exception cref="InvalidOperationException">No spawn queue entity exists in the world.</exception>
  public static void Enqueue(ArchWorld world, in EntitySpawnRequest request)
  {
    ArgumentNullException.ThrowIfNull(world);
    Require(world).Enqueue(request);
  }
}
