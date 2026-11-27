using System;
using System.Collections.Generic;
using System.Diagnostics;
using Arch.System;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Runs one <see cref="EcsSegmentPlan{TKey}"/> linearly and calls the barrier exactly once, between
/// the last before-barrier segment and the first after-barrier segment.
/// </summary>
/// <remarks>
/// The executor is generic over the key and the tick context, so this assembly still names neither
/// the ECS key enum nor the server tick context. The barrier is supplied as a callback instead of
/// being a dependency: the executor does not know what a structural playback is, only that one call
/// belongs at one position.
/// <para>
/// The lifecycle mirrors what the phase groups needed: initialize the before-barrier systems, the
/// after-barrier systems, three update hooks in order, and dispose in the same order. A caller swaps
/// an ordered group for this executor without changing any other behaviour.
/// </para>
/// <para>
/// The barrier is not a tick hook: it runs once per update between the two system runs, not around
/// each system. Calling <see cref="Update"/> is therefore the only place the callback can fire.
/// </para>
/// <para>
/// Side effects: <see cref="Initialize"/>, <see cref="Update"/> and <see cref="Dispose"/> call
/// straight into the wrapped systems and the barrier callback; no allocation per tick, no I/O, no
/// state beyond the immutable plan plus <see cref="LastFailureKey"/>.
/// </para>
/// </remarks>
/// <typeparam name="TKey">The stable identity of one registered system.</typeparam>
/// <typeparam name="TContext">The immutable per-tick input shared by every system.</typeparam>
public sealed class EcsBarrierExecutor<TKey, TContext>
    where TKey : notnull
{
  private readonly EcsDagExecutor<TKey, TContext>[] _segments;
  private readonly EcsDagExecutor<TKey, TContext>[] _beforeBarrier;
  private readonly EcsDagExecutor<TKey, TContext>[] _afterBarrier;
  private readonly double[] _segmentMilliseconds;
  private TKey? _lastFailureKey;

  private EcsBarrierExecutor(
      EcsSegmentPlan<TKey> plan,
      EcsDagExecutor<TKey, TContext>[] segments,
      bool[] isBeforeBarrier)
  {
    Plan = plan;
    _segments = segments;
    _beforeBarrier = Arrange(segments, isBeforeBarrier, beforeBarrier: true);
    _afterBarrier = Arrange(segments, isBeforeBarrier, beforeBarrier: false);
    _segmentMilliseconds = new double[segments.Length];
  }

  /// <summary>Gets the plan this executor runs.</summary>
  public EcsSegmentPlan<TKey> Plan { get; }

  /// <summary>Gets how many segments one tick runs.</summary>
  public int SegmentCount => _segments.Length;

  /// <summary>Gets the keys of one segment, in run order.</summary>
  public IReadOnlyList<TKey> KeysOf(int segmentIndex) => _segments[segmentIndex].Keys;

  /// <summary>
  /// Gets how long each segment took in the last update, in milliseconds, indexed by segment.
  /// </summary>
  /// <remarks>
  /// Segment timing answers a question system timing cannot: whether a slow tick is one expensive
  /// system or a whole stage of them. The array is reused across ticks and overwritten in place, so
  /// a caller that needs history must copy it. The barrier itself is not timed; it has no segment.
  /// </remarks>
  public IReadOnlyList<double> SegmentMilliseconds => _segmentMilliseconds;

  /// <summary>Gets how many systems the whole tick runs.</summary>
  public int Count
  {
    get
    {
      int count = 0;
      foreach (EcsDagExecutor<TKey, TContext> segment in _segments)
      {
        count += segment.Count;
      }

      return count;
    }
  }

  /// <summary>
  /// Gets the key of the last system whose call threw, or null when nothing has failed.
  /// </summary>
  /// <remarks>
  /// A fault inside one of fifty systems is otherwise unattributable. The original exception, with
  /// its original stack, is what the caller sees; this property only records which position ran.
  /// </remarks>
  public TKey? LastFailureKey => _lastFailureKey;

  /// <summary>
  /// Creates an executor over one segment plan.
  /// </summary>
  /// <param name="plan">The segments and the barrier position.</param>
  /// <param name="systemsByKey">One system per key the plan names.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">
  /// The plan names a key with no system, a supplied key is not in the plan, or the plan itself is
  /// inconsistent.
  /// </exception>
  public static EcsBarrierExecutor<TKey, TContext> Create(
      EcsSegmentPlan<TKey> plan,
      IReadOnlyDictionary<TKey, ISystem<TContext>> systemsByKey)
  {
    ArgumentNullException.ThrowIfNull(plan);
    ArgumentNullException.ThrowIfNull(systemsByKey);

    Dictionary<TKey, ISystem<TContext>> consumed = [];
    EcsDagExecutor<TKey, TContext>[] segments = new EcsDagExecutor<TKey, TContext>[plan.SegmentCount];
    bool[] isBeforeBarrier = new bool[plan.SegmentCount];
    for (int segmentIndex = 0; segmentIndex < plan.SegmentCount; segmentIndex++)
    {
      IReadOnlyList<TKey> keys = plan[segmentIndex];
      List<ISystem<TContext>> systems = new(keys.Count);
      foreach (TKey key in keys)
      {
        if (!systemsByKey.TryGetValue(key, out ISystem<TContext>? system))
        {
          throw new ArgumentException(
              $"Segment {segmentIndex} names key '{key}', but no system was supplied for it.",
              nameof(systemsByKey));
        }

        if (!consumed.TryAdd(key, system))
        {
          throw new ArgumentException(
              $"Key '{key}' appears in more than one segment.", nameof(systemsByKey));
        }

        systems.Add(system);
      }

      segments[segmentIndex] =
          EcsDagExecutor<TKey, TContext>.Create(systems, keys);
      isBeforeBarrier[segmentIndex] = segmentIndex < plan.BarrierAfterSegmentIndex;
    }

    if (consumed.Count != systemsByKey.Count)
    {
      List<TKey> extra = [];
      foreach (TKey key in systemsByKey.Keys)
      {
        if (!consumed.ContainsKey(key))
        {
          extra.Add(key);
        }
      }

      throw new ArgumentException(
          $"The plan does not use {extra.Count} supplied system(s): {string.Join(", ", extra)}.",
          nameof(systemsByKey));
    }

    return new EcsBarrierExecutor<TKey, TContext>(plan, segments, isBeforeBarrier);
  }

  /// <summary>Initializes every system once, segment by segment, in run order.</summary>
  public void Initialize()
  {
    foreach (EcsDagExecutor<TKey, TContext> segment in _beforeBarrier)
    {
      segment.Initialize();
    }

    foreach (EcsDagExecutor<TKey, TContext> segment in _afterBarrier)
    {
      segment.Initialize();
    }
  }

  /// <summary>
  /// Runs the whole tick: before-barrier segments, the barrier, then the after-barrier segments.
  /// </summary>
  /// <param name="context">The tick input, passed through to every system.</param>
  /// <param name="barrier">The single structural playback point.</param>
  /// <exception cref="ArgumentNullException"><paramref name="barrier"/> is null.</exception>
  public void Update(in TContext context, Action<TContext> barrier)
  {
    ArgumentNullException.ThrowIfNull(barrier);
    int index = 0;
    foreach (EcsDagExecutor<TKey, TContext> segment in _beforeBarrier)
    {
      RunTimed(segment, index++, in context);
    }

    barrier(context);

    foreach (EcsDagExecutor<TKey, TContext> segment in _afterBarrier)
    {
      RunTimed(segment, index++, in context);
    }
  }

  /// <summary>Disposes every system, segment by segment, in run order.</summary>
  public void Dispose()
  {
    foreach (EcsDagExecutor<TKey, TContext> segment in _beforeBarrier)
    {
      segment.Dispose();
    }

    foreach (EcsDagExecutor<TKey, TContext> segment in _afterBarrier)
    {
      segment.Dispose();
    }
  }

  private void RunTimed(
      EcsDagExecutor<TKey, TContext> segment,
      int segmentIndex,
      in TContext context)
  {
    long started = Stopwatch.GetTimestamp();
    Run(segment, in context);
    _segmentMilliseconds[segmentIndex] =
        (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
  }

  private void Run(EcsDagExecutor<TKey, TContext> segment, in TContext context)
  {
    try
    {
      segment.BeforeUpdate(in context);
      segment.Update(in context);
      segment.AfterUpdate(in context);
    }
    catch
    {
      // 只有抛出的系统会写 LastFailureKey；成功路径不会清零它，所以必须在这里读，而不是事后读。
      // 异常本身照原样抛出，不包装。
      TKey? failure = segment.LastFailureKey;
      if (failure is not null)
      {
        _lastFailureKey = failure;
      }

      throw;
    }
  }

  private static EcsDagExecutor<TKey, TContext>[] Arrange(
      EcsDagExecutor<TKey, TContext>[] segments,
      bool[] isBeforeBarrier,
      bool beforeBarrier)
  {
    List<EcsDagExecutor<TKey, TContext>> arranged = [];
    for (int index = 0; index < segments.Length; index++)
    {
      if (isBeforeBarrier[index] == beforeBarrier)
      {
        arranged.Add(segments[index]);
      }
    }

    return [.. arranged];
  }
}
