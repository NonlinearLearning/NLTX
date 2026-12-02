using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>The sealed static information one definition version publishes to the runtime.</summary>
/// <remarks>
/// The registry is the "global" side of the design: it is scoped to one host assembly and one
/// definition version, it holds immutable structure only, and it never stores a component instance,
/// a queue or an entity. Sealing freezes it before anything reads it, so a binding cannot appear
/// halfway through a running host.
/// <para>
/// Registering the same binding twice is a no-op, because the caller may legitimately re-run the
/// same declaration. Registering a different binding for a subgraph that is already bound is a
/// conflict, not a replacement: silently swapping a contract would change what already-created
/// entities mean.
/// </para>
/// </remarks>
public sealed class SubgraphBindingRegistry
{
  private readonly Dictionary<SubgraphId, SubgraphBindingRecord> _records = [];
  private bool _sealed;

  /// <summary>Creates an empty registry for one definition version.</summary>
  /// <exception cref="ArgumentException"><paramref name="definitionId"/> is empty whitespace.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="version"/> is not positive.</exception>
  public SubgraphBindingRegistry(string definitionId, long version)
  {
    if (string.IsNullOrWhiteSpace(definitionId))
    {
      throw new ArgumentException("A registry needs a definition id.", nameof(definitionId));
    }

    if (version <= 0)
    {
      throw new ArgumentOutOfRangeException(nameof(version), "A registry version is positive.");
    }

    DefinitionId = definitionId.Trim();
    Version = version;
  }

  /// <summary>Gets the definition id this registry belongs to.</summary>
  public string DefinitionId { get; }

  /// <summary>Gets the definition version this registry belongs to.</summary>
  public long Version { get; }

  /// <summary>Gets how many subgraphs are bound.</summary>
  public int Count => _records.Count;

  /// <summary>Gets whether the registry refuses further registration.</summary>
  public bool IsSealed => _sealed;

  /// <summary>Gets every bound subgraph identity, ascending.</summary>
  public IReadOnlyCollection<SubgraphId> BoundSubgraphs
  {
    get
    {
      List<SubgraphId> ids = [.. _records.Keys];
      ids.Sort(static (left, right) => string.CompareOrdinal(left.Value, right.Value));
      return ids.AsReadOnly();
    }
  }

  /// <summary>Prevents further registration.</summary>
  public void Seal() => _sealed = true;

  /// <summary>Commits one resolved binding.</summary>
  /// <param name="result">The outcome of an <c>Add</c> call.</param>
  /// <returns>The closed registration outcome; a rejection leaves the registry unchanged.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="result"/> is null.</exception>
  public SubgraphRegistrationResult Register(SubgraphBindingResult result)
  {
    ArgumentNullException.ThrowIfNull(result);

    if (result is SubgraphBindingResult.Rejected rejected)
    {
      // Registering a refusal is not a commit; the caller keeps the original findings.
      return SubgraphRegistrationResult.Rejected.Create(rejected.Diagnostics);
    }

    SubgraphBindingRecord record = ((SubgraphBindingResult.Success)result).Record;

    if (record.DefinitionVersion != Version)
    {
      return SubgraphRegistrationResult.Rejected.Create(
      [
        new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.StaleDefinitionVersion,
            $"Binding targets version {record.DefinitionVersion}, but the registry holds " +
            $"version {Version}.")
        {
          Candidates = [record.Subgraph],
        },
      ]);
    }

    if (_sealed)
    {
      return SubgraphRegistrationResult.Rejected.Create(
      [
        new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.RegistrySealed,
            $"Registry '{DefinitionId}' is sealed and takes no further binding.")
        {
          Candidates = [record.Subgraph],
        },
      ]);
    }

    if (_records.TryGetValue(record.Subgraph, out SubgraphBindingRecord? existing))
    {
      if (HasSameContent(existing, record))
      {
        return new SubgraphRegistrationResult.Registered(existing, WasAlreadyPresent: true);
      }

      return SubgraphRegistrationResult.Rejected.Create(
      [
        new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.ConflictingRegistration,
            $"Subgraph '{record.Subgraph}' is already bound to a different contract.")
        {
          Candidates = [record.Subgraph],
        },
      ]);
    }

    _records.Add(record.Subgraph, record);
    return new SubgraphRegistrationResult.Registered(record, WasAlreadyPresent: false);
  }

  /// <summary>Reads one committed binding.</summary>
  /// <param name="subgraph">The subgraph to look up.</param>
  /// <param name="record">The committed binding, when present.</param>
  /// <returns>True when this subgraph is bound.</returns>
  public bool TryGet(SubgraphId subgraph, out SubgraphBindingRecord record)
  {
    return _records.TryGetValue(subgraph, out record!);
  }

  private static bool HasSameContent(SubgraphBindingRecord left, SubgraphBindingRecord right)
  {
    if (left.DefinitionVersion != right.DefinitionVersion ||
        left.Subgraph != right.Subgraph ||
        !string.Equals(left.Key.Canonical, right.Key.Canonical, StringComparison.Ordinal) ||
        left.Bindings.Count != right.Bindings.Count)
    {
      return false;
    }

    for (int index = 0; index < left.Bindings.Count; index++)
    {
      BoundBinding first = left.Bindings[index];
      BoundBinding second = right.Bindings[index];
      if (first.Slot != second.Slot ||
          first.Item.Component != second.Item.Component ||
          !string.Equals(
              first.Item.StaticDescription, second.Item.StaticDescription, StringComparison.Ordinal))
      {
        return false;
      }
    }

    return true;
  }
}
