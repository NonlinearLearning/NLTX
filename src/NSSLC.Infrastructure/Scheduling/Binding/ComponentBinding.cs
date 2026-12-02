using System;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>One component binding item passed to <c>Add</c>.</summary>
/// <remarks>
/// The item names a component identity and may constrain the slot it means. The static description
/// is what the caller can keep comparable at declaration time; it is not the factory itself and it
/// is never executed here. Two items are the same binding only when all three parts agree.
/// </remarks>
public sealed record ComponentBinding
{
  /// <summary>Creates a binding item.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="component"/> is invalid.</exception>
  /// <exception cref="ArgumentException"><paramref name="slot"/> is present but invalid.</exception>
  public ComponentBinding(
      ComponentId component,
      ComponentSlotId? slot = null,
      string? staticDescription = null)
  {
    if (!component.IsValid)
    {
      throw new ArgumentOutOfRangeException(
          nameof(component), "A binding item needs a valid component identity.");
    }

    if (slot is { IsValid: false })
    {
      throw new ArgumentException(
          "A binding slot, when present, must contain text.", nameof(slot));
    }

    Component = component;
    Slot = slot;
    StaticDescription = string.IsNullOrWhiteSpace(staticDescription)
        ? null
        : staticDescription.Trim();
  }

  /// <summary>Gets the component identity this item binds.</summary>
  public ComponentId Component { get; }

  /// <summary>Gets the slot this item constrains, when the caller constrains one.</summary>
  public ComponentSlotId? Slot { get; }

  /// <summary>Gets the comparable static description of the factory or parameters.</summary>
  /// <remarks>
  /// A null description means the caller supplied nothing comparable. Two nulls are equal; two
  /// different texts are not provably the same binding.
  /// </remarks>
  public string? StaticDescription { get; }

  /// <inheritdoc/>
  public override string ToString()
  {
    string text = Component.ToString();
    if (Slot is { } slot)
    {
      text += "@" + slot;
    }

    return StaticDescription is null ? text : text + "(" + StaticDescription + ")";
  }
}
