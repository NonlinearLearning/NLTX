using System;
using System.Collections.Generic;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>
/// Turns entity contacts into Combat attack intents for any entity that declares an attack.
/// </summary>
/// <remarks>
/// 本系统只识别接触端点、排除自己的 owner、筛掉不可命中的目标，然后<b>发布</b>
/// <see cref="CombatAttackIntent" />。它从不写 Life、Shield 或属性集——那些归 Combat。
/// <para>
/// 端点方向由本域判定：哪一端是"发起接触的实体"取决于它是否声明了接触响应策略，
/// 而不是几何事实的字段顺序。两个端点都声明时按字段顺序取第一端，这是一个确定规则；
/// 两端各自的接触事实会被各处理一次。
/// </para>
/// <para>
/// 目标免疫预检只用来「别入队」。没有它，目标在窗口内而实体持续接触时，每 tick 都要走一遍
/// 完整的入队 → 攻击意图 → 伤害请求 → 拒绝 → 回滚预算，纯空转。它是经济性优化，不是保证：
/// 真正的裁决仍在 Commit 的 <see cref="DamageImmunityQuery" />。
/// </para>
/// </remarks>
public sealed class PhysicsEntityResponseSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeResolver _resolver;
  private readonly CombatAttackCatalog _attacks;
  private readonly List<EntityContactResponseResult> _results = [];
  private readonly QueryDescription _queueQuery =
      new QueryDescription().WithAll<PhysicsContactQueueComponent>();

  public PhysicsEntityResponseSystem(
      ArchWorld world,
      IEntityRuntimeResolver resolver,
      CombatAttackCatalog attacks)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _attacks = attacks ?? throw new ArgumentNullException(nameof(attacks));
  }

  /// <summary>Responses produced by the most recent update.</summary>
  public IReadOnlyList<EntityContactResponseResult> Results => _results;

  /// <summary>Contacts admitted as attack intents by the most recent update.</summary>
  public int AdmittedThisTick { get; private set; }

  public override void Update(in EcsServerTickContext context)
  {
    _results.Clear();
    AdmittedThisTick = 0;
    long tick = context.Tick;
    PhysicsContactQueueComponent queue = RequireQueue();
    if (queue.Count == 0)
    {
      return;
    }

    IReadOnlyList<PhysicsContactFact> facts = queue.Drain();
    if (facts.Count == 0)
    {
      return;
    }

    CombatAttackIntentQueueComponent intents = CombatAttackIntentQueue.Require(World);
    for (int index = 0; index < facts.Count; index++)
    {
      Resolve(facts[index], tick, intents);
    }
  }

  private void Resolve(
      in PhysicsContactFact fact,
      long tick,
      CombatAttackIntentQueueComponent intents)
  {
    if (!TrySelectSource(fact, out EntityRuntimeHandle sourceHandle, out ArchEntity source))
    {
      return;
    }

    EntityRuntimeHandle targetHandle = sourceHandle.Matches(fact.First) ? fact.Second : fact.First;
    PhysicsInteractionPolicyComponent policy = World.Get<PhysicsInteractionPolicyComponent>(source);
    if (targetHandle.Matches(sourceHandle) ||
        (policy.IgnoreOwner &&
            World.Has<EntityOwnerComponent>(source) &&
            World.Get<EntityOwnerComponent>(source).Owner.Matches(targetHandle)))
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.ExcludedOwner, 0);
      return;
    }

    if (policy.AttackDefinitionId is not CombatAttackId definitionId)
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.Bypassed, 0);
      return;
    }

    if (!IsActive(source) || EntityTerminationQueue.Require(World).Contains(sourceHandle, tick))
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.SourceInactive, 0);
      return;
    }

    if (!TryResolveHittableTarget(targetHandle, out ArchEntity target))
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.TargetUnavailable, 0);
      return;
    }

    if (World.Has<PhysicsContactImmunityStateComponent>(source))
    {
      PhysicsContactImmunityStateComponent immunity =
          World.Get<PhysicsContactImmunityStateComponent>(source);
      immunity.Prune(tick);
      if (immunity.AppliesTo(targetHandle, tick))
      {
        Record(sourceHandle, targetHandle, EntityContactResponseOutcome.TargetImmune, 0);
        return;
      }
    }

    if (!_attacks.TryGet(definitionId, out CombatAttack attack))
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.Bypassed, 0);
      return;
    }

    if (DamageImmunityQuery.Check(
            World, target, sourceHandle, attack.Channel, tick, attack.Payload.Type) !=
        DamageRejectionReason.None)
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.ImmunityRejected, 0);
      return;
    }

    // 预算先判"还能不能造成伤害"，再入队：入队拿到的 requestId 才是预扣的账本键。
    if (World.Has<InteractionBudgetComponent>(source) &&
        !World.Get<InteractionBudgetComponent>(source).CanDealDamage)
    {
      Record(sourceHandle, targetHandle, EntityContactResponseOutcome.BudgetExhausted, 0);
      return;
    }

    long requestId = intents.Enqueue(
        sourceHandle,
        targetHandle,
        definitionId,
        tick,
        policy.Cause,
        new DamageContact(fact.Contact.Point, fact.Contact.Normal));

    if (World.Has<InteractionBudgetComponent>(source))
    {
      ref InteractionBudgetComponent budget = ref World.Get<InteractionBudgetComponent>(source);
      if (!budget.TryPreview(targetHandle, requestId, tick))
      {
        Record(sourceHandle, targetHandle, EntityContactResponseOutcome.BudgetExhausted, requestId);
        return;
      }
    }

    AdmittedThisTick++;
    Record(sourceHandle, targetHandle, EntityContactResponseOutcome.AttackRequested, requestId);
  }

  /// <summary>Picks the endpoint that declares a contact response policy.</summary>
  private bool TrySelectSource(
      in PhysicsContactFact fact,
      out EntityRuntimeHandle handle,
      out ArchEntity entity)
  {
    if (_resolver.TryResolve(fact.First, out ArchEntity first) &&
        first != ArchEntity.Null &&
        World.IsAlive(first) &&
        World.Has<PhysicsInteractionPolicyComponent>(first))
    {
      handle = fact.First;
      entity = first;
      return true;
    }

    if (_resolver.TryResolve(fact.Second, out ArchEntity second) &&
        second != ArchEntity.Null &&
        World.IsAlive(second) &&
        World.Has<PhysicsInteractionPolicyComponent>(second))
    {
      handle = fact.Second;
      entity = second;
      return true;
    }

    handle = default;
    entity = ArchEntity.Null;
    return false;
  }

  private bool IsActive(ArchEntity entity)
  {
    return !World.Has<EntityLifecycleStateComponent>(entity) ||
        World.Get<EntityLifecycleStateComponent>(entity).IsActive;
  }

  private bool TryResolveHittableTarget(EntityRuntimeHandle handle, out ArchEntity target)
  {
    if (!handle.IsValid ||
        !_resolver.TryResolve(handle, out target) ||
        target == ArchEntity.Null ||
        !World.IsAlive(target) ||
        !World.Has<LifeComponent>(target) ||
        !IsActive(target))
    {
      target = ArchEntity.Null;
      return false;
    }

    return World.Get<LifeComponent>(target).IsAlive;
  }

  private void Record(
      EntityRuntimeHandle source,
      EntityRuntimeHandle target,
      EntityContactResponseOutcome outcome,
      long requestId)
  {
    _results.Add(new EntityContactResponseResult(source, target, outcome, requestId));
  }

  private PhysicsContactQueueComponent RequireQueue()
  {
    ArchEntity queueEntity = default;
    bool found = false;
    World.Query(
        in _queueQuery,
        (ArchEntity entity) =>
        {
          queueEntity = entity;
          found = true;
        });

    if (!found)
    {
      throw new InvalidOperationException(
          "A PhysicsContactQueueComponent entity must exist before entity contacts are consumed.");
    }

    return World.Get<PhysicsContactQueueComponent>(queueEntity);
  }
}
