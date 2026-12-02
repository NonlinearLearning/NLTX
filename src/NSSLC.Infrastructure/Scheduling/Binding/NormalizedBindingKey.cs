using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>The canonical lookup key of one <c>Add</c> call.</summary>
/// <remarks>
/// Normalization sorts by stable component identity and preserves multiplicity, so <c>Add(A,B)</c>
/// and <c>Add(B,A)</c> produce the same key. Only items that pin the same explicit slot with the
/// same static description collapse: an item that names no slot is a positional request for one
/// more binding, so <c>Add(a, a)</c> asks for two <c>a</c> bindings instead of being merged into one
/// and silently losing an argument. Position is kept only in <see cref="Items"/> for diagnostics and
/// never decides which subgraph is chosen.
/// </remarks>
public sealed class NormalizedBindingKey
{
  private NormalizedBindingKey(
      IReadOnlyList<ComponentBinding> items,
      IReadOnlyList<ComponentId> components,
      string canonical)
  {
    Items = items;
    Components = components;
    Canonical = canonical;
  }

  /// <summary>Gets the collapsed binding items in canonical order.</summary>
  public IReadOnlyList<ComponentBinding> Items { get; }

  /// <summary>Gets the component multiset, ascending by identity.</summary>
  public IReadOnlyList<ComponentId> Components { get; }

  /// <summary>Gets the stable text form used for indexing.</summary>
  /// <remarks>
  /// The text is an index hint, never an equality proof: a hash or text hit is always confirmed by
  /// comparing <see cref="Components"/> and the slot constraints in full.
  /// </remarks>
  public string Canonical { get; }

  /// <summary>Normalizes a binding list.</summary>
  /// <param name="bindings">The items to normalize; may be empty.</param>
  /// <returns>The canonical key.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="bindings"/> is null.</exception>
  public static NormalizedBindingKey Create(IEnumerable<ComponentBinding> bindings)
  {
    ArgumentNullException.ThrowIfNull(bindings);

    List<ComponentBinding> collapsed = [];
    foreach (ComponentBinding binding in bindings)
    {
      ArgumentNullException.ThrowIfNull(binding, nameof(bindings));
      if (!IsRepeatOfAnExistingItem(collapsed, binding))
      {
        collapsed.Add(binding);
      }
    }

    collapsed.Sort(CompareBindings);

    List<ComponentId> components = new(collapsed.Count);
    foreach (ComponentBinding binding in collapsed)
    {
      components.Add(binding.Component);
    }

    components.Sort();

    return new NormalizedBindingKey(
        collapsed.AsReadOnly(), components.AsReadOnly(), BuildCanonical(components));
  }

  /// <inheritdoc/>
  public override string ToString() => Canonical;

  internal static string BuildCanonical(IReadOnlyList<ComponentId> components)
  {
    if (components.Count == 0)
    {
      return "{}";
    }

    System.Text.StringBuilder text = new();
    text.Append('{');
    for (int index = 0; index < components.Count; index++)
    {
      if (index != 0)
      {
        text.Append(',');
      }

      text.Append(components[index].Value);
    }

    return text.Append('}').ToString();
  }

  private static bool IsRepeatOfAnExistingItem(
      List<ComponentBinding> collapsed,
      ComponentBinding binding)
  {
    // A slotless item states no slot, so two of them are two requests, not one repeated request.
    if (binding.Slot is not { } slot)
    {
      return false;
    }

    foreach (ComponentBinding existing in collapsed)
    {
      if (existing.Slot is { } existingSlot &&
          existing.Component == binding.Component &&
          existingSlot == slot &&
          string.Equals(
              existing.StaticDescription, binding.StaticDescription, StringComparison.Ordinal))
      {
        return true;
      }
    }

    return false;
  }

  private static int CompareBindings(ComponentBinding left, ComponentBinding right)
  {
    int byComponent = left.Component.CompareTo(right.Component);
    if (byComponent != 0)
    {
      return byComponent;
    }

    int bySlot = string.CompareOrdinal(
        left.Slot?.Value ?? string.Empty, right.Slot?.Value ?? string.Empty);
    if (bySlot != 0)
    {
      return bySlot;
    }

    return string.CompareOrdinal(
        left.StaticDescription ?? string.Empty, right.StaticDescription ?? string.Empty);
  }
}
