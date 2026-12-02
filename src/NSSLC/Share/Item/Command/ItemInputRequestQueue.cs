using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Share.Items;

/// <summary>Locates the single entity that carries the external world-item input queue.</summary>
public static class ItemInputRequestQueue
{
  public static ItemInputRequestQueueComponent Require(ArchWorld world)
    => SingletonComponent<ItemInputRequestQueueComponent>.Require(
        world,
        "A ItemInputRequestQueueComponent entity must exist before external world-item input is "
        + "recorded.");
}
