using Terraria.Unshared.Session;

namespace Terraria.Share.Items;

/// <summary>The outcome of one external world-item input, kept as a per-request fact.</summary>
/// <remarks>
/// 逐条保留：同一槽位连发修改时，每条都要有独立结果与独立原因，不能只留最后一个。
/// </remarks>
public readonly record struct ItemInputResult(
    long IngressSequence,
    SessionEpoch Epoch,
    ItemRequestKind Kind,
    short Slot,
    long TargetTick,
    long AppliedTick,
    bool Applied,
    string? Rejection);
