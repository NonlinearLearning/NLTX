using System.Collections.Generic;

namespace Terraria.Unshared.Player;

/// <summary>Tick-scoped queue of player state changes requested by other domains.</summary>
/// <remarks>
/// The queue lives on a dedicated world-scoped entity so the packet adapter and the Player domain
/// owner share one instance without the host handing player components to either of them.
/// </remarks>
public sealed class PlayerInputRequestQueueComponent
{
  private readonly List<PlayerInputRequest> _pending = [];

  public int Count => _pending.Count;

  public void Enqueue(in PlayerInputRequest request) => _pending.Add(request);

  /// <summary>Queues every request or none of them; a partial batch is never visible.</summary>
  public bool TryEnqueueAll(IReadOnlyList<PlayerInputRequest> requests)
  {
    ArgumentNullException.ThrowIfNull(requests);
    for (int index = 0; index < requests.Count; index++)
    {
      _pending.Add(requests[index]);
    }

    return true;
  }

  public IReadOnlyList<PlayerInputRequest> Drain()
  {
    if (_pending.Count == 0)
    {
      return [];
    }

    PlayerInputRequest[] pending = _pending.ToArray();
    _pending.Clear();
    return pending;
  }

  public void Clear() => _pending.Clear();
}