using Terraria.Share.Items;
using Terraria.Share.Relationships;

namespace Terraria.Share.Emission;

/// <summary>One item-use fact's routing outcome.</summary>
/// <remarks>
/// 失败不写日志、不抛异常，而是作为可观测结果交回宿主：tick 管线里抛异常会打断整帧，
/// 而"某个物品的射击配置引用了不存在的定义"属于内容问题，应当在内容加载或验证期暴露。
/// </remarks>
public readonly record struct ItemUseEmissionResult(
    EntityRuntimeHandle Owner,
    ItemId ItemId,
    ItemUseEmissionStatus Status);
