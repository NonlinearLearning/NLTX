using System.Collections.Generic;

namespace Terraria.Share.Items;

/// <summary>Bounded queue of world-item changes requested by the communication boundary.</summary>
/// <remarks>
/// 与 <see cref="ItemRequestQueueComponent"/> 分开：那条队列服务模拟与投影产生的内部请求，
/// 保持原来的 Commit 提交时机；这条只服务外部输入，在 <c>ItemTick</c> 取快照之前消费。
/// <para>
/// <see cref="TryEnqueueAll"/> 要么全部收下、要么一条不收：半批入队会让同一条消息的语义
/// 半途生效，而调用方无法回滚。
/// </para>
/// </remarks>
public sealed class ItemInputRequestQueueComponent
{
  /// <summary>Default bound; a flooded client cannot grow the queue across ticks.</summary>
  public const int DefaultCapacity = 256;

  private readonly List<ItemInputRequest> _pending = [];
  private readonly List<ItemInputResult> _results = [];
  private readonly int _capacity;

  public ItemInputRequestQueueComponent(int capacity = DefaultCapacity)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
    _capacity = capacity;
  }

  public int Capacity => _capacity;

  public int Count => _pending.Count;

  public int ResultCount => _results.Count;

  public bool HasCapacityFor(int count)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(count);
    return _pending.Count + count <= _capacity;
  }

  public bool TryEnqueueAll(IReadOnlyList<ItemInputRequest> requests)
  {
    ArgumentNullException.ThrowIfNull(requests);
    if (!HasCapacityFor(requests.Count))
    {
      return false;
    }

    for (int index = 0; index < requests.Count; index++)
    {
      _pending.Add(requests[index]);
    }

    return true;
  }

  public IReadOnlyList<ItemInputRequest> Drain()
  {
    if (_pending.Count == 0)
    {
      return [];
    }

    ItemInputRequest[] drained = _pending.ToArray();
    _pending.Clear();
    return drained;
  }

  public void Record(in ItemInputResult result) => _results.Add(result);

  public IReadOnlyList<ItemInputResult> DrainResults()
  {
    if (_results.Count == 0)
    {
      return [];
    }

    ItemInputResult[] drained = _results.ToArray();
    _results.Clear();
    return drained;
  }

  public void Clear()
  {
    _pending.Clear();
    _results.Clear();
  }
}
