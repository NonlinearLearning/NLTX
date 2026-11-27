using System;
using System.Collections.Generic;
using Arch.System;
using Terraria.Scheduling;

namespace Terraria.Share.Entities;

/// <summary>
/// Associates one Arch system with its stable identity.
/// </summary>
/// <remarks>
/// A registration always carries a key. There is no keyless form and no synthetic identity: a
/// system that cannot name itself with a <see cref="ComponentSystemType"/> member cannot be
/// registered at all, which is what makes a registration set a closed, checkable collection rather
/// than a list that grows by whatever a caller happens to write down.
/// </remarks>
public sealed class EcsServerSystemRegistration
{
  /// <summary>Creates a registration.</summary>
  /// <param name="key">The closed-enum identity of this system.</param>
  /// <param name="system">The Arch system to run.</param>
  /// <param name="reason">Why this registration exists, in one sentence.</param>
  /// <param name="reads">Components this system needs from an earlier system of the same tick.</param>
  /// <param name="writes">Components this system produces for a later system of the same tick.</param>
  /// <param name="structurallyWrites">
  /// Whether this system creates, destroys or restructures entities. The barrier must run after
  /// every such system, so a wrong value here is a tick that silently drops entities.
  /// </param>
  /// <param name="readsFreshEntities">
  /// Whether this system needs an entity created earlier in the same tick. The barrier must run
  /// before every such system, so a wrong value here is a tick that silently reads last tick's world.
  /// </param>
  /// <exception cref="ArgumentOutOfRangeException">
  /// <paramref name="key"/> is not a defined member.
  /// </exception>
  /// <exception cref="ArgumentNullException"><paramref name="system"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="reason"/> is empty whitespace.</exception>
  public EcsServerSystemRegistration(
      ComponentSystemType key,
      ISystem<EcsServerTickContext> system,
      string? reason = null,
      IEnumerable<Type>? reads = null,
      IEnumerable<Type>? writes = null,
      bool structurallyWrites = false,
      bool readsFreshEntities = false,
      IEnumerable<ComponentId>? runtimeReads = null,
      IEnumerable<ComponentId>? runtimeWrites = null)
  {
    if (!Enum.IsDefined(key))
    {
      throw new ArgumentOutOfRangeException(nameof(key));
    }

    ArgumentNullException.ThrowIfNull(system);
    if (reason is not null && string.IsNullOrWhiteSpace(reason))
    {
      throw new ArgumentException(
          "The registration reason must be null or contain non-whitespace text.",
          nameof(reason));
    }

    Key = key;
    System = system;
    Reason = reason;
    Reads = CopyTypes(reads, nameof(reads));
    Writes = CopyTypes(writes, nameof(writes));
    RuntimeReads = CopyComponentIds(runtimeReads, nameof(runtimeReads));
    RuntimeWrites = CopyComponentIds(runtimeWrites, nameof(runtimeWrites));
    StructurallyWrites = structurallyWrites;
    ReadsFreshEntities = readsFreshEntities;
  }

  /// <summary>Gets the composition-root identity of this registration.</summary>
  public ComponentSystemType Key { get; }

  public ISystem<EcsServerTickContext> System { get; }

  /// <summary>Gets the human-readable reason for the dependency metadata.</summary>
  public string? Reason { get; }

  /// <summary>
  /// Gets the component types this registration requires from an earlier registration of the same
  /// phase, or an empty list when it declares none.
  /// </summary>
  /// <remarks>
  /// This is not a description of everything the system touches. It is only the set of reads that
  /// must observe a value produced earlier in the same tick. A read that tolerates the previous
  /// tick's value has to stay out, because declaring it would demand an edge the phase cannot
  /// satisfy without a cycle.
  /// </remarks>
  public IReadOnlyList<Type> Reads { get; }

  /// <summary>Gets the component types this registration produces for later registrations.</summary>
  public IReadOnlyList<Type> Writes { get; }

  /// <summary>Components this system may read from an existing entity at runtime.</summary>
  public IReadOnlyList<ComponentId> RuntimeReads { get; }

  /// <summary>Components this system may write on an existing entity at runtime.</summary>
  public IReadOnlyList<ComponentId> RuntimeWrites { get; }

  /// <summary>Legacy role metadata retained for source compatibility while the barrier contract is disabled.</summary>
  public bool StructurallyWrites { get; }

  /// <summary>Legacy role metadata retained for source compatibility while the barrier contract is disabled.</summary>
  public bool ReadsFreshEntities { get; }

  private static IReadOnlyList<Type> CopyTypes(
      IEnumerable<Type>? types,
      string parameterName)
  {
    if (types is null)
    {
      return Array.Empty<Type>();
    }

    List<Type> copied = [];
    HashSet<Type> seen = [];
    foreach (Type? type in types)
    {
      if (type is null)
      {
        throw new ArgumentException(
            "A declared read or write component type cannot be null.", parameterName);
      }

      if (!seen.Add(type))
      {
        throw new ArgumentException(
            $"Component type '{type.Name}' is repeated in one registration.", parameterName);
      }

      copied.Add(type);
    }

    return copied.AsReadOnly();
  }

  private static IReadOnlyList<ComponentId> CopyComponentIds(
      IEnumerable<ComponentId>? ids,
      string parameterName)
  {
    if (ids is null)
    {
      return Array.Empty<ComponentId>();
    }

    List<ComponentId> copied = [];
    HashSet<ComponentId> seen = [];
    foreach (ComponentId id in ids)
    {
      if (!id.IsValid)
      {
        throw new ArgumentException("Runtime access component ids must be valid.", parameterName);
      }

      if (!seen.Add(id))
      {
        throw new ArgumentException(
            $"Runtime access component id '{id}' is repeated.", parameterName);
      }

      copied.Add(id);
    }

    return copied.AsReadOnly();
  }
}
