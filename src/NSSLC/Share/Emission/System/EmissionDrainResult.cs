namespace Terraria.Share.Emission;

/// <summary>一条发射意图的排空去向，逐条保留供宿主与验证项目读取。</summary>
/// <remarks>
/// 失败不抛异常：内容缺失与发射者失效都是可预期结果，逐条返回给调用方与验证项目，
/// 让"请求了但没生成"可观测，而不是打断整帧。
/// </remarks>
public readonly record struct EmissionDrainResult(
    string ContentId,
    EmissionDrainStatus Status);
