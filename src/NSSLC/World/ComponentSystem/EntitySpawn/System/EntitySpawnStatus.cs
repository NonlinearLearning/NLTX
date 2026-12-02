namespace Terraria.Share.Entities;

/// <summary>Result of one entity creation command.</summary>
public enum EntitySpawnStatus : byte
{
  /// <summary>实体已创建并登记运行时句柄。</summary>
  Applied = 0,

  /// <summary>定义 id 未登记（内容侧漏项或拼写错误）。</summary>
  DefinitionUnknown = 1,

  /// <summary>归属句柄在本世界解析不到（已销毁、跨世界或从未注册）。</summary>
  OwnerUnavailable = 2,

  /// <summary>创建已排进当前 tick 的 Commit barrier，实体尚未进入世界。</summary>
  Deferred = 3
}
