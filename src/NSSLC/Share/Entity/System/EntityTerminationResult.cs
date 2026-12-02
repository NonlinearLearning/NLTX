using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Authoritative result returned by a termination operation.</summary>
public readonly record struct EntityTerminationResult(
    EntityTerminationStatus Status,
    EntityRuntimeHandle Handle,
    EntityTerminationReason? Reason,
    string? Detail)
{
  public bool Succeeded => Status == EntityTerminationStatus.Applied;
}
