using System;

namespace Terraria.Unshared.Npc;

/// <summary>Unmanaged NPC behavior-state request emitted by shared AI.</summary>
/// <remarks>Movement and Combat requests belong to their own owner systems.</remarks>
public readonly record struct NpcAiIntent
{
  public NpcAiIntent(
      NpcAiIntentKind kind,
      NpcBehaviorPhase phase = NpcBehaviorPhase.Idle,
      int actionPhase = 0,
      float stateSlot0 = 0f,
      float stateSlot1 = 0f)
  {
    if (kind != NpcAiIntentKind.SetBehaviorState || !Enum.IsDefined(phase))
    {
      throw new ArgumentOutOfRangeException(nameof(kind));
    }

    if (!float.IsFinite(stateSlot0) || !float.IsFinite(stateSlot1))
    {
      throw new ArgumentOutOfRangeException(nameof(stateSlot0));
    }

    if (actionPhase < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(actionPhase));
    }

    Kind = kind;
    Phase = phase;
    ActionPhase = actionPhase;
    StateSlot0 = stateSlot0;
    StateSlot1 = stateSlot1;
  }

  public NpcAiIntentKind Kind { get; }

  public NpcBehaviorPhase Phase { get; }

  public int ActionPhase { get; }

  public float StateSlot0 { get; }

  public float StateSlot1 { get; }

}
