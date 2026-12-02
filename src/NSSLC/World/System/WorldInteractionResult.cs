namespace Terraria.Unshared.World;

/// <summary>The authoritative outcome of one world operation.</summary>
/// <remarks>
/// <see cref="DropItemType"/> 是这次操作实际产出的掉落，逐条随结果返回而不是留在按坐标合并的
/// 待投影表里：同格"拆后放"会让合并表把那次拆除抵消掉，掉落却真实发生过。
/// </remarks>
public readonly record struct WorldInteractionResult(
    bool Succeeded,
    string? Failure = null,
    int DropItemType = 0,
    int DropStack = 0) {
  public static WorldInteractionResult Success(int dropItemType = 0, int dropStack = 0) =>
      new(true, null, dropItemType, dropStack);

  public static WorldInteractionResult Rejected(string failure) {
    ArgumentException.ThrowIfNullOrWhiteSpace(failure);
    return new(false, failure);
  }
}
