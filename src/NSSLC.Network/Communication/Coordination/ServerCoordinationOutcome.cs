namespace Terraria.Network;

/// <summary>The four results of handing one allowed message to the domain owners.</summary>
/// <remarks>
/// <see cref="Accepted"/> 只表示目标队列接管了请求，不表示领域状态已经提交；
/// <see cref="OutcomeUnknown"/> 表示调用已经开始但结果不可判定，因此不允许自动重放。
/// </remarks>
public enum ServerCoordinationOutcome : byte
{
  /// <summary>The target domain queue took every sub-request of this message.</summary>
  Accepted = 0,

  /// <summary>The message is legal but nothing was handed over yet; retry in a later window.</summary>
  Deferred = 1,

  /// <summary>The target domain refused; the message is consumed.</summary>
  Rejected = 2,

  /// <summary>The call started and its effect cannot be determined; never retried automatically.</summary>
  OutcomeUnknown = 3
}
