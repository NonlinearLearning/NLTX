namespace Terraria.Share.Emission;

/// <summary>Why one applied item use did or did not become an emission intent.</summary>
public enum ItemUseEmissionStatus : byte
{
  /// <summary>请求已入队，本 tick 由发射排空方落地。</summary>
  Enqueued = 0,

  /// <summary>该物品没有使用内容定义（内容侧漏项）。</summary>
  UseUnknown = 1,

  /// <summary>物品可以使用但不射击（没有 shoot 配置）。</summary>
  NoShootProfile = 2,

  /// <summary>持有者已不在世界或缺少位置。</summary>
  OwnerUnavailable = 3
}
