using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Unshared.World;

/// <summary>The external world input queue and the per-request facts it records.</summary>
/// <remarks>
/// 宿主在启动时创建唯一宿主实体；生产方（通信协调层）与消费方（<see cref="WorldInputApplySystem"/>）
/// 都通过这里取同一个实例，避免"生产者写 A、消费者读 B"这类只能靠现场复现的错位。
/// </remarks>
public static class WorldInputRequestQueue
{
  public static WorldInputRequestQueueComponent Require(ArchWorld world)
    => SingletonComponent<WorldInputRequestQueueComponent>.Require(
        world,
        "A WorldInputRequestQueueComponent entity must exist before external world input is "
        + "recorded.");
}
