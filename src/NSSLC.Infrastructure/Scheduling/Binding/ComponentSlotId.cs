using System;

namespace Terraria.Scheduling.Binding;

/// <summary>Stable identity of one component slot inside a declared boundary.</summary>
/// <remarks>
/// A slot is a role a component plays in a boundary, not a component type. The same component may
/// occupy two slots with different factories, which is why normalization never collapses a binding
/// list into a set of component types.
/// </remarks>
public readonly record struct ComponentSlotId
{
  /// <summary>Creates a slot id.</summary>
  /// <exception cref="ArgumentException"><paramref name="value"/> is empty whitespace.</exception>
  public ComponentSlotId(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException(
          "A component slot id must contain non-whitespace text.", nameof(value));
    }

    Value = value.Trim();
  }

  /// <summary>Gets the declared identity.</summary>
  public string Value { get; }

  /// <summary>Gets whether this value can be used as a slot identity.</summary>
  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  /// <inheritdoc/>
  public override string ToString() => Value ?? string.Empty;

  public static implicit operator ComponentSlotId(string value) => new(value);
}
