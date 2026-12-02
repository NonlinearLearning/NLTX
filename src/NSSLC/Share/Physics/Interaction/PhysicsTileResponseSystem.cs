using System;
using System.Collections.Generic;
using System.Numerics;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Scheduling;
using Terraria.Share.Entities;
using Terraria.Share.Movement;
using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>Resolves tile contacts into reflection or termination for any entity that declares it.</summary>
/// <remarks>
/// 瓦片接触只产生两种结局：按策略反弹，或排队终止。撞墙不产生伤害，因此本系统从不写 Combat。
/// <para>
/// 判据顺序不是随意选的。<see cref="PhysicsBounceConsumeOrder.BeforeBounce" /> 先看预算、
/// 够了才反弹（脉冲矢：穿完最后一个目标就消失，不会多弹一次）；
/// <see cref="PhysicsBounceConsumeOrder.AfterBounce" /> 先反弹后判死（宝石法杖：最后一次反弹
/// 照做，反弹完才消失）。这两种内容行为在原版里是两套写法，不是一个开关。
/// </para>
/// <para>
/// 速度反射走 <see cref="MovementAccess" />，不直接写 <see cref="VelocityComponent" />：
/// 直写会让"谁有权改速度"多出一个所有者。但意图只是<b>期望速度</b>，
/// 空间管线还要用 <c>MoveTowards(current, desired, acceleration*dt)</c> 去逼近，
/// 而接触响应的实体加速度通常为 0——所以本系统在入队意图的同时把当前速度也写成反射后的值，
/// 让逼近过程退化为"保持不变"。
/// </para>
/// </remarks>
public sealed class PhysicsTileResponseSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  /// <summary>Stable node order this system submits Movement writes with.</summary>
  public const int StableNodeOrder = 40;

  private readonly IEntityRuntimeResolver _resolver;
  private readonly List<TileContactResponseResult> _results = [];
  private readonly QueryDescription _queueQuery =
      new QueryDescription().WithAll<TileContactQueueComponent>();

  public PhysicsTileResponseSystem(
      ArchWorld world,
      IEntityRuntimeResolver resolver)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
  }

  /// <summary>Responses produced by the most recent update.</summary>
  public IReadOnlyList<TileContactResponseResult> Results => _results;

  public override void Update(in EcsServerTickContext context)
  {
    _results.Clear();
    long tick = context.Tick;
    TileContactQueueComponent queue = RequireQueue();
    if (queue.Count == 0)
    {
      return;
    }

    IReadOnlyList<TileContactFact> facts = queue.Drain();
    EntityTerminationQueueComponent terminations = EntityTerminationQueue.Require(World);
    MovementAccess movement = MovementRuntimeAccess.For(
        in context,
        new NodeId("physics.tile-response"),
        StableNodeOrder);

    for (int index = 0; index < facts.Count; index++)
    {
      Resolve(facts[index], tick, terminations, movement);
    }
  }

  private void Resolve(
      in TileContactFact fact,
      long tick,
      EntityTerminationQueueComponent terminations,
      MovementAccess movement)
  {
    if (!_resolver.TryResolve(fact.Entity, out ArchEntity entity) ||
        entity == ArchEntity.Null ||
        !World.IsAlive(entity))
    {
      return;
    }

    if (!World.Has<PhysicsInteractionPolicyComponent>(entity))
    {
      // 没有接触响应策略的实体被安全旁路：空间管线照样推进它，只是不做反弹或终止。
      _results.Add(new TileContactResponseResult(
          fact.Entity, TileContactResponseOutcome.Bypassed, Vector2.Zero));
      return;
    }

    if (World.Has<EntityLifecycleStateComponent>(entity) &&
        !World.Get<EntityLifecycleStateComponent>(entity).IsActive)
    {
      return;
    }

    PhysicsInteractionPolicyComponent policy = World.Get<PhysicsInteractionPolicyComponent>(entity);
    if (!policy.CollideWithTiles || !World.Has<PhysicsBouncePolicyComponent>(entity))
    {
      _results.Add(new TileContactResponseResult(
          fact.Entity, TileContactResponseOutcome.Bypassed, Vector2.Zero));
      return;
    }

    PhysicsBouncePolicyComponent bounce = World.Get<PhysicsBouncePolicyComponent>(entity);
    bool budgetAllowsBounce = true;
    if (bounce.BudgetCost > 0 && World.Has<InteractionBudgetComponent>(entity))
    {
      InteractionBudgetComponent budget = World.Get<InteractionBudgetComponent>(entity);
      budgetAllowsBounce = budget.CanConsume &&
          (budget.IsUnlimited || budget.Remaining >= bounce.BudgetCost);
    }

    // BeforeBounce：预算不够就当作硬碰撞，反弹免谈。
    bool shouldBounce = bounce.HasBouncesLeft &&
        (bounce.ConsumeOrder == PhysicsBounceConsumeOrder.AfterBounce || budgetAllowsBounce);
    if (!shouldBounce)
    {
      _ = terminations.Enqueue(fact.Entity, EntityTerminationReason.TileCollision, tick);
      _results.Add(new TileContactResponseResult(
          fact.Entity, TileContactResponseOutcome.Terminated, Vector2.Zero));
      return;
    }

    if (bounce.BudgetCost > 0 && World.Has<InteractionBudgetComponent>(entity))
    {
      ref InteractionBudgetComponent budget = ref World.Get<InteractionBudgetComponent>(entity);
      // 反弹与命中共用同一份预算：两者之和达到上限就消失。
      budget.ConsumeImmediate(bounce.BudgetCost);
    }

    Vector2 reflected = PhysicsTileReflection.Reflect(
        fact.IncomingVelocity,
        fact.Geometry.Normal,
        bounce.SpeedScale);
    if (World.Has<VelocityComponent>(entity))
    {
      World.Get<VelocityComponent>(entity) = new VelocityComponent(reflected);
    }

    MovementIntent intent = new(reflected, tick, source: MovementIntentSource.ExternalForce);
    _ = movement.Write(entity, in intent);

    World.Get<PhysicsBouncePolicyComponent>(entity) = bounce.WithOneBounceConsumed();

    // AfterBounce：反弹已经发生，再看预算是否已经打空。
    if (bounce.ConsumeOrder == PhysicsBounceConsumeOrder.AfterBounce &&
        bounce.BudgetCost > 0 &&
        World.Has<InteractionBudgetComponent>(entity) &&
        World.Get<InteractionBudgetComponent>(entity).IsExhausted)
    {
      _ = terminations.Enqueue(fact.Entity, EntityTerminationReason.HitLimitReached, tick);
      _results.Add(new TileContactResponseResult(
          fact.Entity, TileContactResponseOutcome.BouncedAndExhausted, reflected));
      return;
    }

    _results.Add(new TileContactResponseResult(
        fact.Entity, TileContactResponseOutcome.Bounced, reflected));
  }

  private TileContactQueueComponent RequireQueue()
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
          "A TileContactQueueComponent entity must exist before tile contacts are resolved.");
    }

    return World.Get<TileContactQueueComponent>(queueEntity);
  }
}
