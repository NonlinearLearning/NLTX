using System;
using System.Collections.Generic;
using Arch.System;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// Runs one already-ordered list of systems, one system at a time.
/// </summary>
/// <remarks>
/// The executor holds no ordering logic of its own: the order is supplied fully formed, and the
/// executor only turns it into calls. That separation is the point. A dependency graph compiler can
/// live outside this assembly and hand over a key list; this type never has to know where the order
/// came from, whether it came from declared edges, inferred data edges, or a hand-written table.
/// <para>
/// The type is generic over the key and the tick context, so this assembly names neither the ECS
/// key enum nor the server tick context. Callers supply both: the key is used only for diagnostics
/// and failure reports, the context is passed through untouched.
/// </para>
/// <para>
/// The lifecycle mirrors what the phase groups needed: initialize, three update hooks, dispose, all
/// in the same order. A caller swaps an ordered group for this executor without changing any other
/// behaviour.
/// </para>
/// <para>
/// Side effects: <see cref="Initialize"/>, <see cref="BeforeUpdate"/>, <see cref="Update"/>,
/// <see cref="AfterUpdate"/> and <see cref="Dispose"/> call straight into the wrapped systems and
/// add nothing of their own. No allocation, no I/O, no state beyond the immutable order.
/// </para>
/// </remarks>
/// <typeparam name="TKey">The stable identity of one registered system.</typeparam>
/// <typeparam name="TContext">The immutable per-tick input shared by every system.</typeparam>
public sealed class EcsDagExecutor<TKey, TContext>
    where TKey : notnull
{
  private readonly ISystem<TContext>[] _systems;
  private readonly TKey[] _keys;

  private EcsDagExecutor(ISystem<TContext>[] systems, TKey[] keys)
  {
    _systems = systems;
    _keys = keys;
  }

  /// <summary>Gets how many systems this executor runs per tick.</summary>
  public int Count => _systems.Length;

  /// <summary>Gets the execution order as stable keys, in run order.</summary>
  public IReadOnlyList<TKey> Keys => _keys;

  /// <summary>Gets the wrapped system at one position of the order.</summary>
  public ISystem<TContext> this[int index] => _systems[index];

  /// <summary>
  /// Creates an executor over systems that are already in execution order.
  /// </summary>
  /// <param name="systemsInOrder">The systems, first to last. The array order is the run order.</param>
  /// <param name="keysInOrder">A stable key per position, used for diagnostics and failure reports.</param>
  /// <exception cref="ArgumentException">
  /// The two lists differ in length, a system is null, or a key repeats.
  /// </exception>
  public static EcsDagExecutor<TKey, TContext> Create(
      IReadOnlyList<ISystem<TContext>> systemsInOrder,
      IReadOnlyList<TKey> keysInOrder)
  {
    ArgumentNullException.ThrowIfNull(systemsInOrder);
    ArgumentNullException.ThrowIfNull(keysInOrder);
    if (systemsInOrder.Count != keysInOrder.Count)
    {
      throw new ArgumentException(
          $"The executor needs one key per system, but got {systemsInOrder.Count} systems and " +
          $"{keysInOrder.Count} keys.",
          nameof(keysInOrder));
    }

    ISystem<TContext>[] systems = new ISystem<TContext>[systemsInOrder.Count];
    TKey[] keys = new TKey[keysInOrder.Count];
    HashSet<TKey> seen = [];
    for (int index = 0; index < systemsInOrder.Count; index++)
    {
      ISystem<TContext> system = systemsInOrder[index] ??
          throw new ArgumentException(
              $"The system at position {index} is null.", nameof(systemsInOrder));
      TKey key = keysInOrder[index];
      if (!seen.Add(key))
      {
        throw new ArgumentException(
            $"The key '{key}' appears more than once; an order cannot name one system twice.",
            nameof(keysInOrder));
      }

      systems[index] = system;
      keys[index] = key;
    }

    return new EcsDagExecutor<TKey, TContext>(systems, keys);
  }

  /// <summary>Initializes every system once, in run order.</summary>
  public void Initialize()
  {
    for (int index = 0; index < _systems.Length; index++)
    {
      _systems[index].Initialize();
    }
  }

  /// <summary>Runs every system's before-update hook, in run order.</summary>
  public void BeforeUpdate(in TContext context)
  {
    for (int index = 0; index < _systems.Length; index++)
    {
      RunBeforeUpdate(index, in context);
    }
  }

  /// <summary>Runs every system's update, in run order.</summary>
  public void Update(in TContext context)
  {
    for (int index = 0; index < _systems.Length; index++)
    {
      RunUpdate(index, in context);
    }
  }

  /// <summary>Runs every system's after-update hook, in run order.</summary>
  public void AfterUpdate(in TContext context)
  {
    for (int index = 0; index < _systems.Length; index++)
    {
      RunAfterUpdate(index, in context);
    }
  }

  /// <summary>Disposes every system, in run order.</summary>
  public void Dispose()
  {
    for (int index = 0; index < _systems.Length; index++)
    {
      _systems[index].Dispose();
    }
  }

  /// <summary>Describes a position by key, so a failure names the system that failed.</summary>
  public string Describe(int index) => $"'{_keys[index]}' (position {index} of {_keys.Length})";

  /// <summary>
  /// Gets the key of the last system whose call threw, or null when nothing has failed.
  /// </summary>
  /// <remarks>
  /// The executor does not wrap or replace the exception: the original exception, with its original
  /// stack, is what the caller sees. This property only records which position was running, because
  /// a fault inside a system of a fifty-system tick is otherwise unattributable.
  /// </remarks>
  public TKey? LastFailureKey { get; private set; }

  private void RunBeforeUpdate(int index, in TContext context)
  {
    try
    {
      _systems[index].BeforeUpdate(in context);
    }
    catch
    {
      LastFailureKey = _keys[index];
      throw;
    }
  }

  private void RunUpdate(int index, in TContext context)
  {
    try
    {
      _systems[index].Update(in context);
    }
    catch
    {
      LastFailureKey = _keys[index];
      throw;
    }
  }

  private void RunAfterUpdate(int index, in TContext context)
  {
    try
    {
      _systems[index].AfterUpdate(in context);
    }
    catch
    {
      LastFailureKey = _keys[index];
      throw;
    }
  }
}
