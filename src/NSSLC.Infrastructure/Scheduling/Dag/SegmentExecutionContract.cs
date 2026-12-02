using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>The execution facts a compiled graph cannot carry itself.</summary>
/// <remarks>
/// Whether a node restructures entities, and whether a node needs an entity created earlier in the
/// same tick, are claims about implementations, not about dependencies. Keeping them here is what
/// lets <see cref="SegmentDag"/> stay a pure ordering product: change a role and the graph hash does
/// not move, because the graph did not change.
/// <para>
/// Both sets are hand-maintained on purpose. Nothing in the code can tell whether a system creates
/// entities, and a wrong guess in either direction is exactly the tick that silently drops entities
/// or silently reads last tick's world.
/// </para>
/// </remarks>
public sealed class SegmentExecutionContract
{
  private SegmentExecutionContract(
      IReadOnlyList<SegmentNodeRef> structuralWriters,
      IReadOnlyList<SegmentNodeRef> freshEntityReaders,
      SegmentBarrierPolicy barrierPolicy)
  {
    StructuralWriters = structuralWriters;
    FreshEntityReaders = freshEntityReaders;
    BarrierPolicy = barrierPolicy;
  }

  /// <summary>
  /// The derivation rules this build implements: level = longest predecessor chain, one barrier
  /// behind the last structural writer, tie-break by canonical node identity.
  /// </summary>
  public const string DerivationVersion = "segment-plan/1";

  /// <summary>Gets the nodes that create, destroy or restructure entities.</summary>
  public IReadOnlyList<SegmentNodeRef> StructuralWriters { get; }

  /// <summary>Gets the nodes that require an entity created earlier in the same tick.</summary>
  public IReadOnlyList<SegmentNodeRef> FreshEntityReaders { get; }

  /// <summary>Gets which valid barrier position this executor prefers.</summary>
  public SegmentBarrierPolicy BarrierPolicy { get; }

  /// <summary>Creates a contract, copying and de-duplicating both sets.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SegmentExecutionContract Create(
      IEnumerable<SegmentNodeRef> structuralWriters,
      IEnumerable<SegmentNodeRef> freshEntityReaders)
  {
    ArgumentNullException.ThrowIfNull(structuralWriters);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);
    return Create(structuralWriters, freshEntityReaders, SegmentBarrierPolicy.Latest);
  }

  /// <summary>Creates a contract with an explicit barrier policy.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SegmentExecutionContract Create(
      IEnumerable<SegmentNodeRef> structuralWriters,
      IEnumerable<SegmentNodeRef> freshEntityReaders,
      SegmentBarrierPolicy barrierPolicy)
  {
    ArgumentNullException.ThrowIfNull(structuralWriters);
    ArgumentNullException.ThrowIfNull(freshEntityReaders);
    return new SegmentExecutionContract(
        Deduplicate(structuralWriters, nameof(structuralWriters)),
        Deduplicate(freshEntityReaders, nameof(freshEntityReaders)),
        barrierPolicy);
  }

  /// <summary>Creates a contract with no roles declared.</summary>
  public static SegmentExecutionContract Empty { get; } =
      new(Array.Empty<SegmentNodeRef>(), Array.Empty<SegmentNodeRef>(), SegmentBarrierPolicy.Latest);

  private static IReadOnlyList<SegmentNodeRef> Deduplicate(
      IEnumerable<SegmentNodeRef> nodes,
      string parameterName)
  {
    List<SegmentNodeRef> copy = [];
    HashSet<SegmentNodeRef> seen = [];
    foreach (SegmentNodeRef? node in nodes)
    {
      if (node is null)
      {
        throw new ArgumentException("A contract entry cannot be null.", parameterName);
      }

      if (seen.Add(node))
      {
        copy.Add(node);
      }
    }

    return copy.AsReadOnly();
  }
}
