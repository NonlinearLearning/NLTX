using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>One binding item placed on the boundary slot it means.</summary>
/// <remarks>
/// The pair is the evidence that the item and the slot are related: a caller may re-read the same
/// component under two roles, so the item alone does not identify what was bound.
/// </remarks>
public readonly record struct BoundBinding(ComponentBinding Item, SubgraphSlot Slot)
{
  /// <inheritdoc/>
  public override string ToString() => $"{Item} -> {Slot.Slot}@{Slot.Node}";
}

/// <summary>The static contract one successful <c>Add</c> produces.</summary>
/// <remarks>
/// This is the registration payload, not an entity. It carries the definition version it was
/// resolved against, so a later change of definition cannot silently reinterpret it, and it carries
/// no component instance, factory result or world state.
/// </remarks>
public sealed record SubgraphBindingRecord
{
  /// <summary>Creates a record.</summary>
  /// <exception cref="ArgumentException"><paramref name="bindings"/> is empty.</exception>
  public SubgraphBindingRecord(
      SubgraphId subgraph,
      long definitionVersion,
      NormalizedBindingKey key,
      IEnumerable<BoundBinding> bindings)
  {
    ArgumentNullException.ThrowIfNull(key);

    List<BoundBinding> copy = [.. bindings];
    if (copy.Count == 0)
    {
      throw new ArgumentException(
          "A binding record must place at least one item.", nameof(bindings));
    }

    Subgraph = subgraph;
    DefinitionVersion = definitionVersion;
    Key = key;
    Bindings = copy.AsReadOnly();
  }

  /// <summary>Gets the selected boundary.</summary>
  public SubgraphId Subgraph { get; }

  /// <summary>Gets the definition version this record was resolved against.</summary>
  public long DefinitionVersion { get; }

  /// <summary>Gets the normalized key the call produced.</summary>
  public NormalizedBindingKey Key { get; }

  /// <summary>Gets every item with the slot it was placed on.</summary>
  public IReadOnlyList<BoundBinding> Bindings { get; }

  /// <inheritdoc/>
  public override string ToString() =>
      $"{Subgraph} v{DefinitionVersion} {Key.Canonical}";
}
