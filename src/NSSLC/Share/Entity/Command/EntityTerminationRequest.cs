using System;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>One tick-scoped request to terminate an entity runtime handle.</summary>
/// <remarks>
/// 请求带 <see cref="RequestId" />：同一实体同一 tick 可能被多个来源请求终止（寿命、命中耗尽、
/// 瓦片碰撞、owner 清理），去重与原因优先级需要稳定身份，而不是靠"每条只来一次"的隐含前提。
/// </remarks>
public readonly record struct EntityTerminationRequest
{
  public EntityTerminationRequest(
      EntityRuntimeHandle handle,
      EntityTerminationReason reason,
      long tick,
      long requestId)
  {
    if (!handle.IsValid || !Enum.IsDefined(reason) || tick < 0 || requestId < 0)
    {
      throw new ArgumentException("A valid entity termination request is required.");
    }

    Handle = handle;
    Reason = reason;
    Tick = tick;
    RequestId = requestId;
  }

  public EntityRuntimeHandle Handle { get; }

  public EntityTerminationReason Reason { get; }

  public long Tick { get; }

  public long RequestId { get; }
}
