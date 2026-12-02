namespace Terraria.Share.Entities;

/// <summary>Deterministic ordering of termination reasons within one tick.</summary>
/// <remarks>
/// 同一 tick 多来源请求终止时，提交方需要一条稳定规则决定"这次终止记成什么原因"。
/// 排序依据是<b>证据的具体程度</b>，不是入队先后：入队顺序取决于系统调度，
/// 而调度一改，诊断里的原因就跟着漂。
/// <para>
/// 越靠前越具体：撞到了具体的东西 &gt; 某份状态或预算耗尽 &gt; 时间到点 &gt; 外部清理。
/// </para>
/// </remarks>
public static class EntityTerminationReasonPriority
{
  /// <summary>Lower values win when one tick queues several reasons for the same handle.</summary>
  public static int Rank(EntityTerminationReason reason)
  {
    return reason switch
    {
      EntityTerminationReason.TileCollision => 0,
      EntityTerminationReason.StaleReference => 1,
      EntityTerminationReason.DefinitionRejected => 2,
      EntityTerminationReason.OutOfBounds => 3,
      EntityTerminationReason.HitLimitReached => 4,
      EntityTerminationReason.Expired => 5,
      EntityTerminationReason.OwnerRemoved => 6,
      EntityTerminationReason.WorldUnloaded => 7,
      EntityTerminationReason.AdministrativeCleanup => 8,
      _ => 9
    };
  }
}
