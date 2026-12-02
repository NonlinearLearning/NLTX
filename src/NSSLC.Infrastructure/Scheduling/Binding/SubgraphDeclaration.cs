using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>A source definition the caller may bind subgraphs of with <c>Add</c>.</summary>
/// <remarks>
/// The declaration owns the source graph's version, its component identity source, the binding
/// boundaries its author allowed and the ports the host promises to satisfy. It resolves a binding
/// list to at most one checked contract; it never creates an entity, runs a factory, mutates a world
/// or sends anything.
/// <para>
/// The finder consults two indexes — the exact signature index and a component inverted index — and
/// confirms every hit against the full match rule. Reaching the same boundary along both paths is
/// one candidate, not two. When several different boundaries match, the call is rejected with every
/// locatable candidate; there is no first, largest or smallest winner. A search that runs out of
/// budget reports an incomplete check instead of returning the one candidate it happened to reach.
/// </para>
/// </remarks>
public sealed class SubgraphDeclaration
{
  private readonly IReadOnlyList<SubgraphBoundary> _boundaries;
  private readonly ComponentCatalog _catalog;
  private readonly HashSet<ComponentId> _providedPorts;
  private readonly int _searchBudget;
  private readonly Dictionary<string, List<SubgraphBoundary>> _bySignature =
      new(StringComparer.Ordinal);
  private readonly Dictionary<ComponentId, List<SubgraphBoundary>> _byComponent = [];

  /// <summary>Creates a declaration.</summary>
  /// <param name="catalog">The component identity source these boundaries are declared against.</param>
  /// <param name="definitionId">The declared definition id.</param>
  /// <param name="version">The declared definition version; must be positive.</param>
  /// <param name="boundaries">The explicit binding boundaries.</param>
  /// <param name="providedPorts">Components the host promises to supply through declared ports.</param>
  /// <param name="searchBudget">
  /// How many boundaries the finder may examine before reporting an incomplete check.
  /// Zero means no budget.
  /// </param>
  /// <exception cref="ArgumentNullException">
  /// <paramref name="catalog"/> or <paramref name="boundaries"/> is null.
  /// </exception>
  /// <exception cref="ArgumentException">
  /// The definition id is empty, the version is not positive, no boundary is declared, or one
  /// subgraph id is declared twice.
  /// </exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="searchBudget"/> is negative.</exception>
  public SubgraphDeclaration(
      ComponentCatalog catalog,
      string definitionId,
      long version,
      IEnumerable<SubgraphBoundary> boundaries,
      IEnumerable<ComponentId>? providedPorts = null,
      int searchBudget = 0)
  {
    ArgumentNullException.ThrowIfNull(catalog);
    if (string.IsNullOrWhiteSpace(definitionId))
    {
      throw new ArgumentException("A definition needs an id.", nameof(definitionId));
    }

    if (version <= 0)
    {
      throw new ArgumentOutOfRangeException(nameof(version), "A definition version is positive.");
    }

    if (searchBudget < 0)
    {
      throw new ArgumentOutOfRangeException(
          nameof(searchBudget), "A search budget is zero or positive.");
    }

    ArgumentNullException.ThrowIfNull(boundaries);

    List<SubgraphBoundary> copy = [.. boundaries];
    if (copy.Count == 0)
    {
      throw new ArgumentException("A definition must declare a boundary.", nameof(boundaries));
    }

    HashSet<SubgraphId> seen = [];
    foreach (SubgraphBoundary boundary in copy)
    {
      ArgumentNullException.ThrowIfNull(boundary, nameof(boundaries));
      if (!seen.Add(boundary.Id))
      {
        throw new ArgumentException(
            $"Subgraph '{boundary.Id}' is declared twice.", nameof(boundaries));
      }

      if (!_bySignature.TryGetValue(boundary.SignatureKey, out List<SubgraphBoundary>? bucket))
      {
        bucket = [];
        _bySignature.Add(boundary.SignatureKey, bucket);
      }

      bucket.Add(boundary);

      foreach (ComponentId component in boundary.SignatureComponents)
      {
        if (!_byComponent.TryGetValue(component, out List<SubgraphBoundary>? reached))
        {
          reached = [];
          _byComponent.Add(component, reached);
        }

        if (!reached.Contains(boundary))
        {
          reached.Add(boundary);
        }
      }
    }

    _catalog = catalog;
    _boundaries = copy.AsReadOnly();
    _providedPorts = providedPorts is null ? [] : [.. providedPorts];
    _searchBudget = searchBudget;
    DefinitionId = definitionId.Trim();
    Version = version;
  }

  /// <summary>Gets the declared definition id.</summary>
  public string DefinitionId { get; }

  /// <summary>Gets the declared definition version.</summary>
  public long Version { get; }

  /// <summary>Gets every declared boundary, in declaration order.</summary>
  public IReadOnlyList<SubgraphBoundary> Boundaries => _boundaries;

  /// <summary>Gets the components the host promises through declared ports.</summary>
  public IReadOnlyCollection<ComponentId> ProvidedPorts => _providedPorts;

  /// <summary>Resolves one component identity to the runtime type the catalog registered.</summary>
  /// <param name="component">The component identity to resolve.</param>
  /// <param name="runtimeType">The registered runtime type, when available.</param>
  /// <returns>True when the catalog offers a non-tombstone entry for this component.</returns>
  public bool TryGetRuntimeType(ComponentId component, out Type runtimeType)
  {
    if (_catalog.TryGet(component, out ComponentDescriptor descriptor) &&
        !descriptor.IsTombstone)
    {
      runtimeType = descriptor.RuntimeType;
      return true;
    }

    runtimeType = typeof(void);
    return false;
  }

  /// <summary>Resolves a binding list against this declaration's current version.</summary>
  /// <param name="bindings">The items one <c>Add</c> call carries.</param>
  /// <returns>The closed outcome; a rejection carries no bindable record.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="bindings"/> is null.</exception>
  public SubgraphBindingResult Add(params ComponentBinding[] bindings) =>
      Add(Version, bindings);

  /// <summary>Resolves a binding list against this declaration's current version.</summary>
  /// <param name="bindings">The items one <c>Add</c> call carries.</param>
  /// <returns>The closed outcome; a rejection carries no bindable record.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="bindings"/> is null.</exception>
  public SubgraphBindingResult Add(IReadOnlyList<ComponentBinding> bindings) =>
      Add(Version, bindings);

  /// <summary>Resolves a binding list that was written against a specific definition version.</summary>
  /// <param name="declaredVersion">The version the caller resolved its items against.</param>
  /// <param name="bindings">The items one <c>Add</c> call carries.</param>
  /// <returns>The closed outcome; a rejection carries no bindable record.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="bindings"/> is null.</exception>
  public SubgraphBindingResult Add(long declaredVersion, IReadOnlyList<ComponentBinding> bindings)
  {
    ArgumentNullException.ThrowIfNull(bindings);

    if (declaredVersion != Version)
    {
      return Reject(new SubgraphBindingDiagnostic(
          SubgraphBindingDiagnosticCode.StaleDefinitionVersion,
          $"Binding was declared against version {declaredVersion}, but definition " +
          $"'{DefinitionId}' is at version {Version}."));
    }

    if (bindings.Count == 0)
    {
      return Reject(new SubgraphBindingDiagnostic(
          SubgraphBindingDiagnosticCode.EmptyBindingList,
          "A binding call carries at least one item."));
    }

    List<SubgraphBindingDiagnostic> findings = [];
    CollectUnknownComponents(bindings, findings);
    if (findings.Count != 0)
    {
      return SubgraphBindingResult.Rejected.Create(findings);
    }

    CollectDuplicateConflicts(bindings, findings);
    if (findings.Count != 0)
    {
      return SubgraphBindingResult.Rejected.Create(findings);
    }

    NormalizedBindingKey key = NormalizedBindingKey.Create(bindings);
    bool budgetExhausted;
    List<SubgraphBoundary> candidates = FindCandidates(key, out budgetExhausted);

    if (budgetExhausted)
    {
      return Reject(new SubgraphBindingDiagnostic(
          SubgraphBindingDiagnosticCode.SearchBudgetExceeded,
          $"The search budget of {_searchBudget} was exhausted before every candidate was checked.")
      {
        Components = key.Components,
      });
    }

    if (candidates.Count == 0)
    {
      return Reject(new SubgraphBindingDiagnostic(
          SubgraphBindingDiagnosticCode.NoMatchingSubgraph,
          $"No declared boundary matches {key.Canonical}.")
      {
        Components = key.Components,
      });
    }

    if (candidates.Count > 1)
    {
      List<SubgraphId> ids = new(candidates.Count);
      foreach (SubgraphBoundary candidate in candidates)
      {
        ids.Add(candidate.Id);
      }

      return Reject(new SubgraphBindingDiagnostic(
          SubgraphBindingDiagnosticCode.AmbiguousSubgraph,
          $"{candidates.Count} declared boundaries match {key.Canonical}.")
      {
        Components = key.Components,
        Candidates = ids.AsReadOnly(),
      });
    }

    SubgraphBoundary boundary = candidates[0];
    SubgraphBindingDiagnostic? dependency = CheckDependencies(boundary);
    if (dependency is not null)
    {
      return Reject(dependency);
    }

    if (!TryPlace(boundary, key, out List<BoundBinding> placed, out SubgraphBindingDiagnostic? mapping))
    {
      return Reject(mapping!);
    }

    return new SubgraphBindingResult.Success(
        new SubgraphBindingRecord(boundary.Id, Version, key, placed));
  }

  private static SubgraphBindingResult Reject(SubgraphBindingDiagnostic diagnostic) =>
      SubgraphBindingResult.Rejected.Create([diagnostic]);

  private void CollectUnknownComponents(
      IReadOnlyList<ComponentBinding> bindings,
      List<SubgraphBindingDiagnostic> findings)
  {
    HashSet<ComponentId> reported = [];
    foreach (ComponentBinding binding in bindings)
    {
      ArgumentNullException.ThrowIfNull(binding, nameof(bindings));
      if (reported.Contains(binding.Component))
      {
        continue;
      }

      if (!_catalog.TryGet(binding.Component, out ComponentDescriptor descriptor) ||
          descriptor.IsTombstone)
      {
        reported.Add(binding.Component);
        findings.Add(new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.UnknownComponent,
            $"Component '{binding.Component}' is not an available catalog entry.")
        {
          Components = [binding.Component],
        });
      }
    }
  }

  private static void CollectDuplicateConflicts(
      IReadOnlyList<ComponentBinding> bindings,
      List<SubgraphBindingDiagnostic> findings)
  {
    for (int left = 0; left < bindings.Count; left++)
    {
      for (int right = left + 1; right < bindings.Count; right++)
      {
        ComponentBinding first = bindings[left];
        ComponentBinding second = bindings[right];

        // Two slotless items are two positional requests; only a shared explicit slot can conflict.
        if (first.Component != second.Component ||
            first.Slot is not { } sharedSlot ||
            second.Slot != sharedSlot)
        {
          continue;
        }

        if (string.Equals(
            first.StaticDescription, second.StaticDescription, StringComparison.Ordinal))
        {
          continue;
        }

        findings.Add(new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.DuplicateBindingConflict,
            $"Component '{first.Component}' binds slot '{sharedSlot}' twice with descriptions " +
            "that are not provably equal.")
        {
          Components = [first.Component],
          Slots = [sharedSlot],
        });
      }
    }
  }

  private List<SubgraphBoundary> FindCandidates(NormalizedBindingKey key, out bool budgetExhausted)
  {
    budgetExhausted = false;
    HashSet<SubgraphId> reached = [];

    if (_bySignature.TryGetValue(key.Canonical, out List<SubgraphBoundary>? exact))
    {
      foreach (SubgraphBoundary boundary in exact)
      {
        reached.Add(boundary.Id);
      }
    }

    if (key.Components.Count != 0 &&
        _byComponent.TryGetValue(key.Components[0], out List<SubgraphBoundary>? narrowed))
    {
      foreach (SubgraphBoundary boundary in narrowed)
      {
        reached.Add(boundary.Id);
      }
    }

    List<SubgraphBoundary> matches = [];
    int examined = 0;
    foreach (SubgraphBoundary boundary in _boundaries)
    {
      examined++;
      if (_searchBudget > 0 && examined > _searchBudget)
      {
        budgetExhausted = true;
        return [];
      }

      if (reached.Contains(boundary.Id) && Matches(boundary, key))
      {
        matches.Add(boundary);
      }
    }

    return matches;
  }

  private static bool Matches(SubgraphBoundary boundary, NormalizedBindingKey key)
  {
    Dictionary<ComponentId, int> requested = CountByComponent(key.Components);

    foreach (KeyValuePair<ComponentId, int> entry in requested)
    {
      int required = boundary.RequiredCountOf(entry.Key);
      int optional = boundary.OptionalCountOf(entry.Key);
      if (entry.Value < required || entry.Value > required + optional)
      {
        return false;
      }
    }

    foreach (SubgraphSlot slot in boundary.Slots)
    {
      if (slot.IsOptional)
      {
        continue;
      }

      if (!requested.ContainsKey(slot.Component))
      {
        return false;
      }
    }

    return true;
  }

  private static Dictionary<ComponentId, int> CountByComponent(IReadOnlyList<ComponentId> components)
  {
    Dictionary<ComponentId, int> counts = [];
    foreach (ComponentId component in components)
    {
      counts.TryGetValue(component, out int count);
      counts[component] = count + 1;
    }

    return counts;
  }

  private SubgraphBindingDiagnostic? CheckDependencies(SubgraphBoundary boundary)
  {
    foreach (ComponentId required in boundary.RequiredComponents)
    {
      bool ported = false;
      foreach (SubgraphExternalPort port in boundary.ExternalPorts)
      {
        if (port.Component == required)
        {
          ported = true;
          break;
        }
      }

      if (!ported)
      {
        return new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.UnsatisfiedDependency,
            $"Boundary '{boundary.Id}' needs '{required}' but declares no port for it.")
        {
          Components = [required],
          Candidates = [boundary.Id],
        };
      }
    }

    foreach (SubgraphExternalPort port in boundary.ExternalPorts)
    {
      if (!_providedPorts.Contains(port.Component))
      {
        return new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.UnsatisfiedExternalPort,
            $"Boundary '{boundary.Id}' declares port '{port.Component}' provided by " +
            $"'{port.Provider}', but the host supplies no such component.")
        {
          Components = [port.Component],
          Candidates = [boundary.Id],
        };
      }
    }

    return null;
  }

  private static bool TryPlace(
      SubgraphBoundary boundary,
      NormalizedBindingKey key,
      out List<BoundBinding> placed,
      out SubgraphBindingDiagnostic? diagnostic)
  {
    List<BoundBinding> assignments = [];
    HashSet<ComponentSlotId> used = [];
    placed = assignments;
    diagnostic = null;

    foreach (ComponentBinding item in key.Items)
    {
      List<SubgraphSlot> slots = [];
      foreach (SubgraphSlot slot in boundary.Slots)
      {
        if (slot.Component == item.Component && !used.Contains(slot.Slot))
        {
          slots.Add(slot);
        }
      }

      // Prefer a mandatory slot so an omitted optional slot really stays empty.
      slots.Sort(static (left, right) => left.IsOptional.CompareTo(right.IsOptional));

      if (slots.Count == 0)
      {
        diagnostic = new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.UnsatisfiedSlotConstraint,
            $"Component '{item.Component}' has no remaining slot in '{boundary.Id}'.")
        {
          Components = [item.Component],
        };
        return false;
      }

      int mandatory = 0;
      foreach (SubgraphSlot slot in slots)
      {
        if (!slot.IsOptional)
        {
          mandatory++;
        }
      }

      if (slots.Count == 1 || mandatory <= 1)
      {
        SubgraphSlot only = slots[0];
        if (item.Slot is { } constrained && constrained != only.Slot)
        {
          diagnostic = new SubgraphBindingDiagnostic(
              SubgraphBindingDiagnosticCode.UnsatisfiedSlotConstraint,
              $"Item constrains slot '{constrained}' but '{boundary.Id}' exposes '{only.Slot}'.")
          {
            Components = [item.Component],
            Candidates = [boundary.Id],
            Slots = [constrained],
          };
          return false;
        }

        used.Add(only.Slot);
        assignments.Add(new BoundBinding(item, only));
        continue;
      }

      if (item.Slot is not { } requested)
      {
        List<ComponentSlotId> open = new(slots.Count);
        foreach (SubgraphSlot slot in slots)
        {
          open.Add(slot.Slot);
        }

        diagnostic = new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.AmbiguousSlotMapping,
            $"Component '{item.Component}' occupies {slots.Count} mandatory slots in " +
            $"'{boundary.Id}' and the item does not say which one it means.")
        {
          Components = [item.Component],
          Candidates = [boundary.Id],
          Slots = open.AsReadOnly(),
        };
        return false;
      }

      SubgraphSlot? chosen = null;
      foreach (SubgraphSlot slot in slots)
      {
        if (slot.Slot == requested)
        {
          chosen = slot;
          break;
        }
      }

      if (chosen is not { } match)
      {
        diagnostic = new SubgraphBindingDiagnostic(
            SubgraphBindingDiagnosticCode.UnsatisfiedSlotConstraint,
            $"Slot '{requested}' is not open on '{boundary.Id}' for '{item.Component}'.")
        {
          Components = [item.Component],
          Candidates = [boundary.Id],
          Slots = [requested],
        };
        return false;
      }

      used.Add(match.Slot);
      assignments.Add(new BoundBinding(item, match));
    }

    return true;
  }
}
