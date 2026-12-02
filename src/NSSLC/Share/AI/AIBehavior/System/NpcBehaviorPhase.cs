namespace Terraria.Unshared.Npc;

/// <summary>Observable phase of an NPC behavior execution.</summary>
/// <remarks>
/// The numeric values are frozen: a removed member leaves a gap rather than renumbering the ones
/// that follow it, so no stored or transmitted value changes meaning when the set shrinks.
/// </remarks>
public enum NpcBehaviorPhase : byte
{
  Idle = 0,
  Wander = 1,
  Chase = 3,
  Attack = 4
}
