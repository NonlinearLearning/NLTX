using ArchEntity = Arch.Core.Entity;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Authoritative result returned by one entity creation command.</summary>
/// <remarks>
/// 失败不抛异常：内容缺失与归属失效都是可预期结果，逐条返回给调用方与验证项目，
/// 让"请求了但没生成"可观测，而不是打断整帧。
/// </remarks>
public readonly record struct EntitySpawnResult(
    EntitySpawnStatus Status,
    EntityRuntimeHandle Handle,
    ArchEntity Entity,
    string? Detail,
    EcsServerEntityCreationTicket? Creation = null)
{
  public bool Succeeded => Status == EntitySpawnStatus.Applied;

  public bool IsDeferred => Status == EntitySpawnStatus.Deferred;
}
