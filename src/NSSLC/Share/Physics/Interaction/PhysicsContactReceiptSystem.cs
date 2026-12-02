using System;
using System.Collections.Generic;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Attributes;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>
/// Settles Combat receipts against the physics interaction ledger: confirms or rolls back the
/// pre-deduction, records the per-target immunity window and requests termination when the
/// budget runs out.
/// </summary>
/// <remarks>
/// 这是<b>物理预算的唯一结算者</b>。结算按 <c>(target, requestId)</c> 对账，而不是只按实体句柄：
/// 同一 tick 多次命中时，只有稳定请求身份能区分"哪一笔已确认、哪一笔被拒、哪一笔回执重复或过期"。
/// <para>
/// 找不到对应预扣的回执记为 <see cref="InteractionBudgetSettlementStatus.Unknown" />，
/// 既不会二次确认，也不会按拒绝回滚——结果未知不等于失败。这个计数持续增长说明回执链路
/// 丢了东西，长期为 0 说明对账没生效。
/// </para>
/// <para>
/// 本系统只写自己的账本与免疫窗口，以及发往生命周期 owner 的终止请求。它不写 Life 或 Shield。
/// </para>
/// </remarks>
public sealed class PhysicsContactReceiptSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeResolver _resolver;
  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly QueryDescription _query = new QueryDescription()
      .WithAll<InteractionBudgetComponent>();
  private readonly List<CombatDamageResult> _captured = [];

  public PhysicsContactReceiptSystem(
      ArchWorld world,
      IEntityRuntimeResolver resolver,
      IEntityRuntimeHandleResolver handles)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _handles = handles ?? throw new ArgumentNullException(nameof(handles));
  }

  /// <summary>Receipts that matched no outstanding pre-deduction.</summary>
  public int UnknownSettlements { get; private set; }

  /// <summary>Pre-deductions that authority rejected and the ledger rolled back.</summary>
  public int RolledBack { get; private set; }

  /// <summary>Pre-deductions that authority confirmed.</summary>
  public int Confirmed { get; private set; }

  /// <summary>Confirmed hits that exhausted the budget and requested termination.</summary>
  public int Exhausted { get; private set; }

  /// <summary>
  /// Requests the pre-check admitted and authority later rejected as immune.
  /// </summary>
  /// <remarks>
  /// 预检在 Simulation 跑、裁决在 Commit 跑，中间隔一次归零系统，因此跨 tick 边界允许出现
  /// 「预检放行、裁决拒绝」。这个差额必须可观测：持续增长说明预检读数过期，
  /// 长期为 0 说明预检没生效或被人删了。
  /// <para>
  /// 只统计「免疫类」拒绝。阵营、目标已死、伤害被减到 0 与预检无关——预检只回答免疫问题，
  /// 把它们算进差额会让这个计数变成"所有被拒命中"。
  /// </para>
  /// </remarks>
  public int PrecheckAdmittedAuthorityRejected { get; private set; }

  public override void Update(in EcsServerTickContext context)
  {
    CombatDamageResultQueueComponent results = CombatDamageResultQueue.Require(World);
    long tick = context.Tick;
    _captured.Clear();
    World.Query(
        in _query,
        (ArchEntity entity) =>
        {
          if (!World.IsAlive(entity) ||
              !_handles.TryGetHandle(entity, out EntityRuntimeHandle handle))
          {
            return;
          }

          IReadOnlyList<CombatDamageResult> own = results.ConsumeResults(handle);
          for (int index = 0; index < own.Count; index++)
          {
            _captured.Add(own[index]);
          }
        });

    for (int index = 0; index < _captured.Count; index++)
    {
      Settle(_captured[index], tick);
    }
  }

  private void Settle(in CombatDamageResult result, long tick)
  {
    DamageRequest request = result.Request;
    if (!_resolver.TryResolve(request.Source, out ArchEntity source) ||
        source == ArchEntity.Null ||
        !World.IsAlive(source) ||
        !World.Has<InteractionBudgetComponent>(source))
    {
      // 源实体已销毁：预算随实体一起消失，没有可结算的账本。
      return;
    }

    ref InteractionBudgetComponent budget = ref World.Get<InteractionBudgetComponent>(source);
    if (result.Result.Applied && result.Result.Receipt.HasValue)
    {
      InteractionBudgetSettlement settlement = budget.Confirm(request.Target, request.RequestId);
      if (settlement.Status == InteractionBudgetSettlementStatus.Unknown)
      {
        UnknownSettlements++;
        return;
      }

      Confirmed++;
      RecordImmunity(source, request.Target, tick);
      if (settlement.IsExhausted)
      {
        Exhausted++;
        _ = EntityTerminationQueue.Enqueue(
            World,
            request.Source,
            EntityTerminationReason.HitLimitReached,
            tick);
      }

      return;
    }

    switch (result.Result.RejectionReason)
    {
      case DamageRejectionReason.ProtectionWindowActive:
      case DamageRejectionReason.TargetImmune:
        PrecheckAdmittedAuthorityRejected++;
        break;
      default:
        break;
    }

    InteractionBudgetSettlement rollback = budget.Rollback(request.Target, request.RequestId);
    if (rollback.Status == InteractionBudgetSettlementStatus.RolledBack)
    {
      RolledBack++;
      return;
    }

    UnknownSettlements++;
  }

  private void RecordImmunity(ArchEntity source, EntityRuntimeHandle target, long tick)
  {
    if (!World.Has<PhysicsContactImmunityStateComponent>(source))
    {
      return;
    }

    float immunityTicksValue = World.Has<AttributeSetComponent>(source)
        ? AttributeCalculator.Resolve(
            World.Get<AttributeSetComponent>(source),
            AttributeKind.ProjectileHitImmunityTicks)
        : 0f;
    long effectiveTicks = ResolveTicks(immunityTicksValue, nameof(immunityTicksValue));
    World.Get<PhysicsContactImmunityStateComponent>(source).Record(
        target,
        tick,
        checked(tick + effectiveTicks));
  }

  private static long ResolveTicks(float value, string parameterName)
  {
    if (!float.IsFinite(value) || value < 0f || value > long.MaxValue)
    {
      throw new ArgumentOutOfRangeException(parameterName);
    }

    return checked((long)MathF.Ceiling(value));
  }
}
