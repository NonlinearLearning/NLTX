using System.Collections.Generic;

namespace Terraria.Share.Items;

/// <summary>Tick-scoped queue of world-item changes requested by other domains.</summary>
/// <remarks>
/// The queue lives on a dedicated world-scoped entity so the requesting adapters and the World
/// domain owner share one instance without the host handing a mutable store to either of them.
/// </remarks>
public sealed class ItemRequestQueueComponent
{
  private readonly List<ItemRequest> _pending = [];

  public int Count => _pending.Count;

  public void Enqueue(in ItemRequest request) => _pending.Add(request);

  /// <summary>Queues every request or none of them; a partial batch is never visible.</summary>
  public bool TryEnqueueAll(IReadOnlyList<ItemRequest> requests)
  {
    ArgumentNullException.ThrowIfNull(requests);
    for (int index = 0; index < requests.Count; index++)
    {
      _pending.Add(requests[index]);
    }

    return true;
  }

  public IReadOnlyList<ItemRequest> Drain()
  {
    if (_pending.Count == 0)
    {
      return [];
    }

    ItemRequest[] requests = _pending.ToArray();
    _pending.Clear();
    return requests;
  }

  public void Clear() => _pending.Clear();
}