using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Share.Movement;

/// <summary>
/// Scheduling lifecycle anchor for the Movement owner.
/// </summary>
/// <remarks>
/// The value owner is <see cref="MovementAccess"/>. This node has no component write of its own;
/// it keeps the owner boundary visible in the segment plan and leaves all value arbitration in the
/// typed port. A no-op anchor is preferable to a second installer that would recreate the deleted
/// request queue and silently become another write path.
/// </remarks>
public sealed class MovementIntentOwnerSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  public MovementIntentOwnerSystem(ArchWorld world)
      : base(world ?? throw new System.ArgumentNullException(nameof(world)))
  {
  }

  public override void Update(in EcsServerTickContext context)
  {
    // The owner state is created and advanced by MovementAccess.Write. The anchor exists solely
    // so the scheduling graph has an explicit Movement owner node before SpatialSimulation.
  }
}

