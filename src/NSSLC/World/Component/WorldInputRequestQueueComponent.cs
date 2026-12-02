using System.Collections.Generic;

namespace Terraria.Unshared.World;

/// <summary>Bounded queue of world operations requested by the communication boundary.</summary>
/// <remarks>
/// 与实体上的 <see cref="WorldInteractionRequestComponent"/> 分开：那条路是"每实体一个待处理槽"，
/// 后到的请求覆盖先到的；外部队列逐条保留，同格两次操作各自得到结果。
/// <para>
/// <see cref="TryEnqueueAll"/> 要么全部收下、要么一条不收：包 13/17 这类消息会一次产生多条请求，
/// 只收一半会让同一个包的语义半途生效，而调用方无法回滚已进队的那条。
/// </para>
/// </remarks>
public sealed class WorldInputRequestQueueComponent
{
  /// <summary>Default bound; a flooded client cannot grow the queue across ticks.</summary>
  public const int DefaultCapacity = 256;

  private readonly List<WorldInputRequest> _pending = [];
  private readonly List<WorldInputResult> _results = [];
  private readonly int _capacity;

  public WorldInputRequestQueueComponent(int capacity = DefaultCapacity)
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

  public bool TryEnqueueAll(IReadOnlyList<WorldInputRequest> requests)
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

  public bool TryEnqueue(in WorldInputRequest request)
  {
    if (!HasCapacityFor(1))
    {
      return false;
    }

    _pending.Add(request);
    return true;
  }

  public IReadOnlyList<WorldInputRequest> Drain()
  {
    if (_pending.Count == 0)
    {
      return [];
    }

    WorldInputRequest[] drained = _pending.ToArray();
    _pending.Clear();
    return drained;
  }

  public void Record(in WorldInputResult result)
  {
    _results.Add(result);
  }

  public IReadOnlyList<WorldInputResult> DrainResults()
  {
    if (_results.Count == 0)
    {
      return [];
    }

    WorldInputResult[] drained = _results.ToArray();
    _results.Clear();
    return drained;
  }

  public void Clear()
  {
    _pending.Clear();
    _results.Clear();
  }
}