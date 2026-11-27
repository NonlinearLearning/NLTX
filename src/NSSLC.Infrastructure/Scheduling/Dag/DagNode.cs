using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// One node of a scheduled graph: its identity plus the data it reads and writes.
/// </summary>
/// <remarks>
/// A node carries no ordering information. Ordering lives only in <see cref="DagEdge{TKey}"/>.
/// <para>
/// <see cref="Reads"/> means "I require the value written earlier in this same graph". A read that
/// tolerates the previous run's value does not belong here: declaring it would demand an edge the
/// schedule cannot satisfy without a cycle.
/// </para>
/// <para>
/// The node is deliberately free of any phase, group or priority field. Splitting one graph into
/// several ordered groups is the caller's decision, not the compiler's.
/// </para>
/// </remarks>
public readonly record struct DagNode<TKey>
    where TKey : notnull
{
  /// <summary>Creates a node.</summary>
  /// <exception cref="ArgumentNullException">
  /// <paramref name="reads"/> or <paramref name="writes"/> is null.
  /// </exception>
  public DagNode(TKey key, IReadOnlyList<Type> reads, IReadOnlyList<Type> writes)
  {
    ArgumentNullException.ThrowIfNull(reads);
    ArgumentNullException.ThrowIfNull(writes);

    Key = key;
    Reads = reads;
    Writes = writes;
  }

  /// <summary>Gets the stable identity of this node inside one compiled graph.</summary>
  public TKey Key { get; }

  /// <summary>Gets the data this node requires from an earlier node of the same graph.</summary>
  public IReadOnlyList<Type> Reads { get; }

  /// <summary>Gets the data this node produces for later nodes of the same graph.</summary>
  public IReadOnlyList<Type> Writes { get; }
}
