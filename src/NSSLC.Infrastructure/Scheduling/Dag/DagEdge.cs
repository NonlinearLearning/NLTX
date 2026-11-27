using System;

namespace Terraria.Scheduling.Dag;

/// <summary>
/// One directed ordering edge: <see cref="From"/> must run before <see cref="To"/>.
/// </summary>
/// <remarks>
/// This is the only place ordering is expressed. There is exactly one direction per edge and one
/// spelling per relation, so a schedule cannot contain two contradictory statements about the same
/// pair of nodes.
/// </remarks>
public readonly record struct DagEdge<TKey>(TKey From, TKey To)
    where TKey : notnull;
