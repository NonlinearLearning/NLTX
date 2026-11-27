namespace Terraria.Unshared.Chat;

/// <summary>Monotonic counts of how the chat domain disposed of each queued line.</summary>
/// <remarks>
/// Internal diagnostic codes in aggregate form: they never reach the wire and carry no
/// cross-version promise. The counters exist so a rejection is explainable without grepping logs,
/// and so a verification project can assert the classification instead of parsing text. Every
/// drained request lands in exactly one bucket.
/// </remarks>
public readonly record struct ChatDiagnostics(
    long Accepted,
    long RejectedNoCapability,
    long RejectedStaleSender,
    long RejectedEmptyText,
    long RejectedTextTooLong,
    long RejectedRateLimited,
    long RejectedUnknownCommand,
    long RejectedOperatorRequired,
    long RejectedParty)
{
  public long Total
    => Accepted + RejectedNoCapability + RejectedStaleSender + RejectedEmptyText +
        RejectedTextTooLong + RejectedRateLimited + RejectedUnknownCommand +
        RejectedOperatorRequired + RejectedParty;
}
