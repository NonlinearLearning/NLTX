using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Unshared.World;

/// <summary>Locates the single entity that carries the world drop facts.</summary>
/// <remarks>
/// 掉落事实是世界域自己的产出，因此由写入方在组合期保证宿主存在；漏建的表现是
/// 每次拆除都抛异常，而那只会在跑了真实网络的宿主里出现。
/// <para>
/// 与玩家提交事实共用 <see cref="SingletonComponent{T}"/> 的同一份查询与计数：两个域的入口
/// 各自只决定缺失诊断与创建工厂。
/// </para>
/// </remarks>
public static class WorldDropFactQueue
{
  public static WorldDropFactQueueComponent Ensure(ArchWorld world)
  {
    return SingletonComponent<WorldDropFactQueueComponent>.Ensure(
        world,
        static () => new WorldDropFactQueueComponent());
  }

  public static WorldDropFactQueueComponent Require(ArchWorld world)
  {
    return SingletonComponent<WorldDropFactQueueComponent>.Require(
        world,
        "A WorldDropFactQueueComponent entity must exist before world operations record drops.");
  }
}
