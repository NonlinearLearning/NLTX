using System.Collections.Generic;
using Terraria.Share.Relationships;

namespace Terraria.Unshared.Chat;

/// <summary>Bounded per-sender line budget, measured in server ticks.</summary>
/// <remarks>
/// The window is a tick count rather than a wall clock: the caller passes the authoritative tick, so
/// a replayed tick stream admits exactly the same lines and tests need no clock port. State belongs
/// to the Chat domain and is used only by <see cref="ChatSystem"/>.
/// <para>
/// The key is the full <see cref="EntityRuntimeHandle"/>, generation included, so a reused player
/// slot starts with a fresh budget instead of inheriting the previous occupant's exhausted one.
/// </para>
/// </remarks>
public sealed class ChatRateLimiter
{
  /// <summary>Window length in ticks: one second at the server's 60 Hz cadence.</summary>
  public const int WindowTicks = 60;

  /// <summary>Lines one sender may submit inside one window.</summary>
  public const int MaximumLinesPerWindow = 5;

  /// <summary>Upper bound on tracked senders; the oldest window is evicted past this.</summary>
  public const int MaximumTrackedSenders = 1024;

  private readonly Dictionary<EntityRuntimeHandle, Window> _windows = [];

  public int TrackedSenders => _windows.Count;

  /// <summary>Records one line for the sender and reports whether it fits the budget.</summary>
  public bool TryAdmit(EntityRuntimeHandle sender, long tick)
  {
    if (!sender.IsValid || tick < 0)
    {
      return false;
    }

    PruneExpired(tick);
    if (_windows.TryGetValue(sender, out Window window))
    {
      if (window.Count >= MaximumLinesPerWindow)
      {
        return false;
      }

      _windows[sender] = new Window(window.StartTick, window.Count + 1);
      return true;
    }

    EvictOldestIfFull();
    _windows[sender] = new Window(tick, 1);
    return true;
  }

  public void Clear() => _windows.Clear();

  private void PruneExpired(long tick)
  {
    List<EntityRuntimeHandle>? expired = null;
    foreach (KeyValuePair<EntityRuntimeHandle, Window> entry in _windows)
    {
      if (tick - entry.Value.StartTick < WindowTicks)
      {
        continue;
      }

      expired ??= [];
      expired.Add(entry.Key);
    }

    if (expired is null)
    {
      return;
    }

    foreach (EntityRuntimeHandle sender in expired)
    {
      _windows.Remove(sender);
    }
  }

  private void EvictOldestIfFull()
  {
    if (_windows.Count < MaximumTrackedSenders)
    {
      return;
    }

    EntityRuntimeHandle oldestSender = default;
    long oldestStart = long.MaxValue;
    foreach (KeyValuePair<EntityRuntimeHandle, Window> entry in _windows)
    {
      if (entry.Value.StartTick >= oldestStart)
      {
        continue;
      }

      oldestStart = entry.Value.StartTick;
      oldestSender = entry.Key;
    }

    _windows.Remove(oldestSender);
  }

  private readonly record struct Window(long StartTick, int Count);
}
