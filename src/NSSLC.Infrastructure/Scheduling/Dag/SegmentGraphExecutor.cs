using System;
using System.Collections.Generic;
using System.Diagnostics;
using Arch.System;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Runs one <see cref="SegmentExecutionPlan"/> layer by layer and calls the structural barrier
/// exactly once, between the last layer before it and the first layer after it.
/// </summary>
/// <remarks>
/// The executor adds no ordering of its own. It walks the layers the plan derived, calls every node
/// of a layer in the plan's tie-break order, and fires the barrier at the plan's single position. It
/// never reads a registration list, never sorts by a key value and never invents an edge: if two
/// nodes of one layer could not run in parallel, that is a fact about the graph or the role
/// declarations, not something this type is allowed to patch.
/// <para>
/// Nodes are addressed by <see cref="SegmentNodeRef"/>, so one executor can run logical updates and
/// network processors in the same tick. A reserved boundary has no implementation and is never
/// called; a plan node with no implementation, or an implementation the plan does not name, fails at
/// construction instead of at tick 10 000.
/// </para>
/// <para>
/// Side effects: <see cref="Initialize"/>, <see cref="Update"/> and <see cref="Dispose"/> call
/// straight into the bound systems and the barrier callback. No allocation per tick, no I/O, no
/// state beyond the immutable plan, the binding array and <see cref="LastFailureNode"/>.
/// </para>
/// </remarks>
/// <typeparam name="TContext">The immutable per-tick input shared by every node.</typeparam>
public sealed class SegmentGraphExecutor<TContext>
{
  private readonly SegmentExecutionPlan _plan;
  private readonly ISystem<TContext>[] _systems;
  private readonly int[] _layerStart;
  private readonly int[] _layerCount;
  private readonly double[] _layerMilliseconds;
  private SegmentNodeRef? _lastFailureNode;

  private SegmentGraphExecutor(
      SegmentExecutionPlan plan,
      ISystem<TContext>[] systems,
      int[] layerStart,
      int[] layerCount)
  {
    _plan = plan;
    _systems = systems;
    _layerStart = layerStart;
    _layerCount = layerCount;
    _layerMilliseconds = new double[plan.LayerCount];
  }

  /// <summary>Gets the plan this executor runs.</summary>
  public SegmentExecutionPlan Plan => _plan;

  /// <summary>Gets how many nodes one tick calls; reserved boundaries are excluded.</summary>
  public int Count => _systems.Length;

  /// <summary>
  /// Gets how long each layer took in the last update, in milliseconds, indexed by layer.
  /// </summary>
  /// <remarks>
  /// Layer timing answers a question node timing cannot: whether a slow tick is one expensive node or
  /// a whole parallel candidate set. The array is reused and overwritten in place, so a caller that
  /// needs history must copy it. The barrier itself is not timed; it has no layer.
  /// </remarks>
  public IReadOnlyList<double> LayerMilliseconds => _layerMilliseconds;

  /// <summary>
  /// Gets the node of the last call that threw, or null when nothing has failed.
  /// </summary>
  /// <remarks>
  /// The original exception with its original stack is what the caller sees; this property only
  /// records which position ran.
  /// </remarks>
  public SegmentNodeRef? LastFailureNode => _lastFailureNode;

  /// <summary>
  /// Creates an executor over one plan and its implementation map.
  /// </summary>
  /// <param name="plan">The derived plan.</param>
  /// <param name="implementations">One system per executable node, and nothing else.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">
  /// An executable node has no implementation, an implementation names a node the plan does not
  /// contain, a boundary carries an implementation, or the plan names a node twice.
  /// </exception>
  public static SegmentGraphExecutor<TContext> Create(
      SegmentExecutionPlan plan,
      IReadOnlyDictionary<SegmentNodeRef, ISystem<TContext>> implementations)
  {
    ArgumentNullException.ThrowIfNull(plan);
    ArgumentNullException.ThrowIfNull(implementations);

    List<SegmentNodeRef> order = [.. plan.ExecutionOrder];
    ISystem<TContext>[] systems = new ISystem<TContext>[order.Count];
    int[] layerStart = new int[plan.LayerCount];
    int[] layerCount = new int[plan.LayerCount];

    Dictionary<SegmentNodeRef, int> positionOf = [];
    int cursor = 0;
    for (int layer = 0; layer < plan.LayerCount; layer++)
    {
      layerStart[layer] = cursor;
      int count = 0;
      foreach (SegmentNodeRef node in plan.Layers[layer])
      {
        if (SegmentDag.IsBoundary(node))
        {
          cursor++;
          continue;
        }

        if (!implementations.TryGetValue(node, out ISystem<TContext>? system))
        {
          throw new ArgumentException(
              $"The plan runs '{node}', but no implementation was supplied for it.",
              nameof(implementations));
        }

        if (!positionOf.TryAdd(node, cursor))
        {
          throw new ArgumentException(
              $"'{node}' appears more than once in the plan; one node can only run once per tick.",
              nameof(implementations));
        }

        systems[cursor] = system;
        cursor++;
        count++;
      }

      layerCount[layer] = count;
    }

    List<SegmentNodeRef> extra = [];
    foreach (SegmentNodeRef node in implementations.Keys)
    {
      if (SegmentDag.IsBoundary(node))
      {
        throw new ArgumentException(
            $"'{node}' is a reserved boundary and has no implementation to bind.", nameof(implementations));
      }

      if (!positionOf.ContainsKey(node))
      {
        extra.Add(node);
      }
    }

    if (extra.Count != 0)
    {
      throw new ArgumentException(
          $"The plan does not use {extra.Count} supplied implementation(s): " +
          $"{string.Join(", ", extra)}.", nameof(implementations));
    }

    return new SegmentGraphExecutor<TContext>(plan, systems, layerStart, layerCount);
  }

  /// <summary>Initializes every bound node once, layer by layer, in run order.</summary>
  public void Initialize()
  {
    foreach (ISystem<TContext> system in _systems)
    {
      system.Initialize();
    }
  }

  /// <summary>
  /// Runs one tick: every layer before the barrier, the barrier once, then every layer after it.
  /// </summary>
  /// <param name="context">The tick input, passed through to every node.</param>
  /// <param name="barrier">The single structural playback point.</param>
  /// <exception cref="ArgumentNullException"><paramref name="barrier"/> is null.</exception>
  public void Update(in TContext context, Action<TContext> barrier)
  {
    ArgumentNullException.ThrowIfNull(barrier);

    for (int layer = 0; layer < _plan.BarrierAfterLayerIndex; layer++)
    {
      RunLayer(layer, in context);
    }

    barrier(context);

    for (int layer = _plan.BarrierAfterLayerIndex; layer < _plan.LayerCount; layer++)
    {
      RunLayer(layer, in context);
    }
  }

  /// <summary>Disposes every bound node, layer by layer, in run order.</summary>
  public void Dispose()
  {
    foreach (ISystem<TContext> system in _systems)
    {
      system.Dispose();
    }
  }

  private void RunLayer(int layer, in TContext context)
  {
    long started = Stopwatch.GetTimestamp();
    int start = _layerStart[layer];
    int end = start + _layerCount[layer];
    for (int index = start; index < end; index++)
    {
      try
      {
        _systems[index].BeforeUpdate(in context);
        _systems[index].Update(in context);
        _systems[index].AfterUpdate(in context);
      }
      catch
      {
        _lastFailureNode = _plan.ExecutionOrder[index];
        throw;
      }
    }

    _layerMilliseconds[layer] =
        (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
  }
}
