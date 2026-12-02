using System.Numerics;

namespace Terraria.Unshared.Npc;

/// <summary>Detached target facts selected by the NPC host adapter.</summary>
/// <remarks>A selected living target can still be invisible to the NPC.</remarks>
public readonly record struct NpcAiTargetFact(
    Vector2 Position,
    bool IsVisible,
    bool IsAlive)
{
  public bool IsUsable => IsVisible && IsAlive;
}
