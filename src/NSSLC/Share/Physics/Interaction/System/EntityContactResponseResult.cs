using Terraria.Share.Relationships;

namespace Terraria.Share.Physics;

/// <summary>What the physics response did with one entity contact.</summary>
public enum EntityContactResponseOutcome : byte
{
  /// <summary>已入队 Combat 攻击意图并预扣预算。</summary>
  AttackRequested = 0,

  /// <summary>两个端点都不是接触响应主体，接触被旁路。</summary>
  Bypassed = 1,

  /// <summary>主体排除自己的 owner（或与目标相同）。</summary>
  ExcludedOwner = 2,

  /// <summary>主体已不活跃或已排队终止。</summary>
  SourceInactive = 3,

  /// <summary>目标不可解析、已销毁或不具备受击能力。</summary>
  TargetUnavailable = 4,

  /// <summary>主体自己对该目标的命中免疫窗口仍在生效。</summary>
  TargetImmune = 5,

  /// <summary>权威免疫查询判定该次命中不可入队。</summary>
  ImmunityRejected = 6,

  /// <summary>预算不允许再造成伤害。</summary>
  BudgetExhausted = 7
}

/// <summary>One entity contact's response, kept for diagnostics and verification.</summary>
public readonly record struct EntityContactResponseResult(
    EntityRuntimeHandle Source,
    EntityRuntimeHandle Target,
    EntityContactResponseOutcome Outcome,
    long RequestId);
