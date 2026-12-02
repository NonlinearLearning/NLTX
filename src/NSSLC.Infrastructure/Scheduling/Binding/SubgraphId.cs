using System;

namespace Terraria.Scheduling.Binding;

/// <summary>Stable identity of one declared binding boundary in a source definition.</summary>
/// <remarks>
/// The identity is what a caller, a diagnostic and a registration record share. It is deliberately
/// separate from <see cref="Terraria.Scheduling.NodeId"/>: one boundary may cover several nodes and
/// one node may take part in several boundaries, so neither can stand for the other.
/// </remarks>
public readonly record struct SubgraphId
{
  /// <summary>Creates an id.</summary>
  /// <exception cref="ArgumentException"><paramref name="value"/> is empty whitespace.</exception>
  public SubgraphId(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException(
          "A subgraph id must contain non-whitespace text.", nameof(value));
    }

    Value = value.Trim();
  }

  /// <summary>Gets the declared identity.</summary>
  public string Value { get; }

  /// <summary>Gets whether this value can be used as a boundary identity.</summary>
  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  /// <inheritdoc/>
  public override string ToString() => Value ?? string.Empty;

  public static implicit operator SubgraphId(string value) => new(value);
}
