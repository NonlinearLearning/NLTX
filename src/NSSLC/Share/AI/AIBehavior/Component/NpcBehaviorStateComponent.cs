using System;

namespace Terraria.Unshared.Npc;

/// <summary>Stores only observable NPC behavior progress between simulation ticks.</summary>
/// <remarks>
/// Planners, contexts, worlds, Arch handles and service references belong to AiBinding and are not
/// persisted in this component. Domain-specific target, combat, spawn and home state stays separate.
/// </remarks>
public readonly record struct NpcBehaviorStateComponent
{
  public NpcBehaviorStateComponent(
      NpcBehaviorPhase phase = NpcBehaviorPhase.Idle,
      int actionPhase = 0,
      float stateSlot0 = 0f,
      float stateSlot1 = 0f)
  {
    if (!Enum.IsDefined(phase))
    {
      throw new ArgumentOutOfRangeException(nameof(phase));
    }

    if (actionPhase < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(actionPhase));
    }

    if (!float.IsFinite(stateSlot0) || !float.IsFinite(stateSlot1))
    {
      throw new ArgumentOutOfRangeException(nameof(stateSlot0));
    }

    Phase = phase;
    ActionPhase = actionPhase;
    StateSlot0 = stateSlot0;
    StateSlot1 = stateSlot1;
  }

  public NpcBehaviorPhase Phase { get; }

  public int ActionPhase { get; }

  public float StateSlot0 { get; }

  public float StateSlot1 { get; }

  public NpcBehaviorStateComponent WithDecision(
      NpcBehaviorPhase phase,
      int actionPhase,
      float stateSlot0 = 0f,
      float stateSlot1 = 0f)
  {
    return new NpcBehaviorStateComponent(
        phase,
        actionPhase,
        stateSlot0,
        stateSlot1);
  }
}
