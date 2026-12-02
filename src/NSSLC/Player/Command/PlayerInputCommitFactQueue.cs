using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Unshared.Player;

/// <summary>Locates the entity that carries the player input commit facts.</summary>
/// <remarks>
/// 事实是 <see cref="PlayerInputRequestSystem"/> 自己的产出，不是别的域递进来的输入，
/// 因此由该系统在组合期保证宿主存在：漏建的表现是每次玩家输入都抛异常，
/// 而那条异常只会出现在跑了真实网络的宿主里。
/// <para>
/// 查询、计数与重复宿主报错都由 <see cref="SingletonComponent{T}"/> 提供，这里只保留
/// 玩家队列自己的缺失诊断与组合期创建。
/// </para>
/// </remarks>
public static class PlayerInputCommitFactQueue
{
  public static PlayerInputCommitFactQueueComponent Ensure(ArchWorld world)
  {
    return SingletonComponent<PlayerInputCommitFactQueueComponent>.Ensure(
        world,
        static () => new PlayerInputCommitFactQueueComponent());
  }

  public static PlayerInputCommitFactQueueComponent Require(ArchWorld world)
  {
    return SingletonComponent<PlayerInputCommitFactQueueComponent>.Require(
        world,
        "A PlayerInputCommitFactQueueComponent entity must exist before player input is applied.");
  }
}
