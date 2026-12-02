using System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Locates the single entity that carries the termination request queue.</summary>
public static class EntityTerminationQueue
{
  public static EntityTerminationQueueComponent Require(ArchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    return SingletonComponent<EntityTerminationQueueComponent>.Require(
        world,
        "An EntityTerminationQueueComponent entity must exist before terminations are recorded.");
  }

  /// <summary>Queues one termination request for the given tick.</summary>
  public static long Enqueue(
      ArchWorld world,
      EntityRuntimeHandle handle,
      EntityTerminationReason reason,
      long tick)
  {
    ArgumentNullException.ThrowIfNull(world);
    return Require(world).Enqueue(handle, reason, tick);
  }
}
