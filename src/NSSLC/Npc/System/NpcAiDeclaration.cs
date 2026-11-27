using Terraria.Share.Ai;

namespace Terraria.Unshared.Npc;

/// <summary>
/// Composition-root AI declarations for the NPC domain: which behaviors exist, what each one
/// reads, how each runtime is constructed, and which intent kinds each may emit.
/// </summary>
/// <remarks>
/// This is the only place where an NPC behavior's inputs and outputs are stated.
/// <see cref="NpcAiRuntime"/> registers from the sealed catalog and rejects a behavior whose reads
/// cannot be projected; <see cref="NpcBehaviorStateSystem"/> rejects a behavior whose emitted kinds it
/// cannot dispatch.
/// </remarks>
public static class NpcAiDeclaration
{
  /// <summary>Builds the sealed NPC behavior catalog.</summary>
  public static NpcAiCatalog CreateCatalog()
  {
    NpcAiCatalog catalog = new();
    catalog.Add(Guide());
    catalog.Add(Slime());
    catalog.Seal();
    return catalog;
  }

  private static NpcAiBehaviorDeclaration Guide()
  {
    AiRequirements reads = AiRequirements.Empty
        .Require<NpcAiMovementFact>();
    AiBehaviorDeclaration<NpcAiIntent> behavior =
        AiBehaviorDeclaration<NpcAiIntent>.For<GuideAiBehavior>(
            static requirements => new GuideAiBehavior(requirements),
            reads);
    // AI 只提交行为状态；移动由 NpcMovementIntentSystem 根据状态和事实负责。
    return new NpcAiBehaviorDeclaration(
        behavior,
        new NpcAiIntentKind[]
        {
          NpcAiIntentKind.SetBehaviorState
        },
        // AI 状态必须先于 Movement owner：后者读取状态并提交 Movement 请求。
        after: new[] { AiAnchor.InputApply },
        before: new[] { AiAnchor.MovementCommit });
  }

  private static NpcAiBehaviorDeclaration Slime()
  {
    AiRequirements reads = AiRequirements.Empty
        .Require<NpcAiMovementFact>()
        .Require<NpcAiTargetFact>()
        .Require<NpcAiLifeFact>()
        .Require<NpcAiWorldFact>();
    AiBehaviorDeclaration<NpcAiIntent> behavior =
        AiBehaviorDeclaration<NpcAiIntent>.For<SlimeAiBehavior>(
            static requirements => new SlimeAiBehavior(requirements),
            reads);
    // SlimeAiRules 只产出行为状态；移动与跳跃由 Movement owner 负责。
    return new NpcAiBehaviorDeclaration(
        behavior,
        new NpcAiIntentKind[]
        {
          NpcAiIntentKind.SetBehaviorState
        },
        after: new[] { AiAnchor.InputApply },
        before: new[] { AiAnchor.MovementCommit });
  }
}
