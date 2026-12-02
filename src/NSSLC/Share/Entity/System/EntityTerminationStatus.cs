namespace Terraria.Share.Entities;

/// <summary>Result of one entity termination command.</summary>
public enum EntityTerminationStatus : byte
{
  /// <summary>终止请求已被接受或已提交。</summary>
  Applied = 0,

  /// <summary>句柄解析到的实体不再具备终止资格（缺生命周期状态）。</summary>
  Rejected = 1,

  /// <summary>句柄已失效或属于另一个世界。</summary>
  StaleReference = 2,

  /// <summary>该句柄此前已经终止过。</summary>
  AlreadyTerminated = 3
}
