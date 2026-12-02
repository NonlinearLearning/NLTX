namespace Terraria.Share.Entities;

/// <summary>Why an entity leaves the active simulation.</summary>
/// <remarks>
/// 原因归共享实体域：终止是实体的生命周期事实，不是某个内容族的私有枚举。
/// 内容族只把自身语义映射到这些原因，不再各建一套。
/// </remarks>
public enum EntityTerminationReason : byte
{
  Expired = 0,
  HitLimitReached = 1,
  TileCollision = 2,
  OutOfBounds = 3,
  OwnerRemoved = 4,
  WorldUnloaded = 5,
  DefinitionRejected = 6,
  StaleReference = 7,
  AdministrativeCleanup = 8
}
