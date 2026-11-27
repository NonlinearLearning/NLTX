using System;
using System.Collections.Generic;

namespace Terraria.Unshared.Npc;

/// <summary>Maps NPC behavior-state requests to the single NPC state owner.</summary>
public static class NpcAiIntentCommitTable
{
  public static IReadOnlyList<Type> AllowedTargets { get; } = Array.AsReadOnly(new[]
  {
    typeof(NpcBehaviorStateComponent)
  });

  private static readonly NpcAiIntentCommit[] Entries =
  [
    new NpcAiIntentCommit(
        NpcAiIntentKind.SetBehaviorState,
        typeof(NpcBehaviorStateComponent),
        CommitBehaviorState)
  ];

  private static readonly Dictionary<NpcAiIntentKind, NpcAiIntentCommit> ByKind = BuildIndex();

  public static IReadOnlyList<NpcAiIntentCommit> Commits { get; } = Array.AsReadOnly(Entries);

  public static NpcAiIntentCommit Get(NpcAiIntentKind kind)
  {
    if (!ByKind.TryGetValue(kind, out NpcAiIntentCommit? commit))
    {
      throw new KeyNotFoundException($"The NPC behavior-state commit table has no row for {kind}.");
    }

    return commit;
  }

  public static void EnsureComplete()
  {
    List<string> violations = [];
    HashSet<NpcAiIntentKind> seen = [];
    foreach (NpcAiIntentCommit commit in Entries)
    {
      if (!Enum.IsDefined(commit.Kind) || !seen.Add(commit.Kind))
      {
        violations.Add($"invalid or duplicate row {commit.Kind}");
      }

      if (!AllowedTargets.Contains(commit.Target))
      {
        violations.Add($"{commit.Kind} commits to {commit.Target.Name}");
      }
    }

    foreach (NpcAiIntentKind kind in Enum.GetValues<NpcAiIntentKind>())
    {
      if (!seen.Contains(kind))
      {
        violations.Add($"{kind} has no commit row");
      }
    }

    if (violations.Count != 0)
    {
      throw new InvalidOperationException(
          "The NPC behavior-state commit table is incomplete: " + string.Join("; ", violations));
    }
  }

  public static void EnsureDispatches(IReadOnlyList<NpcAiIntentKind> emits, Type behaviorType)
  {
    ArgumentNullException.ThrowIfNull(emits);
    ArgumentNullException.ThrowIfNull(behaviorType);
    foreach (NpcAiIntentKind kind in emits)
    {
      if (!ByKind.ContainsKey(kind))
      {
        throw new InvalidOperationException(
            $"{behaviorType.FullName} declares {kind}, but no behavior-state commit row exists.");
      }
    }
  }

  public static IReadOnlyList<Type> TargetsOf(IReadOnlyList<NpcAiIntentKind> emits)
  {
    ArgumentNullException.ThrowIfNull(emits);
    List<Type> targets = [];
    foreach (NpcAiIntentKind kind in emits)
    {
      Type target = Get(kind).Target;
      if (!targets.Contains(target))
      {
        targets.Add(target);
      }
    }

    return targets.AsReadOnly();
  }

  private static Dictionary<NpcAiIntentKind, NpcAiIntentCommit> BuildIndex()
  {
    EnsureComplete();
    Dictionary<NpcAiIntentKind, NpcAiIntentCommit> index = [];
    foreach (NpcAiIntentCommit commit in Entries)
    {
      index.Add(commit.Kind, commit);
    }

    return index;
  }

  private static void CommitBehaviorState(
      ref NpcAiCommitContext context,
      in NpcAiIntent intent)
  {
    context.State = context.State.WithDecision(
        intent.Phase,
        context.Tick,
        context.State.DecisionCooldown,
        intent.ActionPhase,
        intent.StateSlot0,
        intent.StateSlot1);
  }
}

public ref struct NpcAiCommitContext
{
  public NpcAiCommitContext(long tick, ref NpcBehaviorStateComponent state)
  {
    Tick = tick;
    State = ref state;
  }

  public long Tick { get; }

  public ref NpcBehaviorStateComponent State;
}

public delegate void NpcAiCommitHandler(ref NpcAiCommitContext context, in NpcAiIntent intent);

public sealed class NpcAiIntentCommit
{
  public NpcAiIntentCommit(NpcAiIntentKind kind, Type target, NpcAiCommitHandler handler)
  {
    ArgumentNullException.ThrowIfNull(target);
    ArgumentNullException.ThrowIfNull(handler);
    Kind = kind;
    Target = target;
    Handler = handler;
  }

  public NpcAiIntentKind Kind { get; }

  public Type Target { get; }

  public NpcAiCommitHandler Handler { get; }
}
