using System.Collections.Generic;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;

namespace Terraria.Network;

/// <summary>Locates the single entity that carries this tick's ordered ingress candidates.</summary>
/// <remarks>
/// 与域内队列不同，候选表属于通信侧，不在组件目录里公开；定位逻辑放在这里，
/// 生产者（准备节点）和消费者（会话节点）拿到同一个实例。
/// </remarks>
public static class CommunicationIngressCandidateBuffer
{
  private static readonly QueryDescription Query =
      new QueryDescription().WithAll<CommunicationIngressCandidateBufferComponent>();

  /// <summary>Returns the candidate buffer, creating its host entity when the world has none.</summary>
  /// <remarks>
  /// 只在组合期（构建入站适配器时）调用：tick 内创建实体是结构写，必须走命令缓冲。
  /// </remarks>
  public static CommunicationIngressCandidateBufferComponent Ensure(ArchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    if (!TryFind(world, out CommunicationIngressCandidateBufferComponent? existing))
    {
      ArchEntity host = world.Create();
      CommunicationIngressCandidateBufferComponent created = new();
      world.Add(host, created);
      return created;
    }

    return existing!;
  }

  public static CommunicationIngressCandidateBufferComponent Require(ArchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    if (!TryFind(world, out CommunicationIngressCandidateBufferComponent? existing))
    {
      throw new InvalidOperationException(
          "A CommunicationIngressCandidateBufferComponent entity must exist before ingress "
          + "candidates are prepared.");
    }

    return existing!;
  }

  public static bool TryFind(
      ArchWorld world,
      out CommunicationIngressCandidateBufferComponent? component)
  {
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
          $"Exactly one entity may carry {nameof(CommunicationIngressCandidateBufferComponent)}, " +
          $"but {found} do.");
    }

    if (found == 0)
    {
      component = null;
      return false;
    }

    component = world.Get<CommunicationIngressCandidateBufferComponent>(componentEntity);
    return true;
  }
}
