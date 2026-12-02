using System;

namespace Terraria.Scheduling.Dag;

/// <summary>Stable identity of one logical update node.</summary>
/// <remarks>
/// Deliberately a different type from <see cref="NetworkNodeId"/>: a logical update and a network
/// processor may carry the same text and are still different nodes, so the compiler never has to
/// infer which graph an id came from.
/// </remarks>
public readonly record struct LogicalNodeId
{
  /// <summary>Creates an id.</summary>
  /// <exception cref="ArgumentException"><paramref name="value"/> is empty whitespace.</exception>
  public LogicalNodeId(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException(
          "A logical node id must contain non-whitespace text.", nameof(value));
    }

    Value = value.Trim();
  }

  /// <summary>Gets the declared identity.</summary>
  public string Value { get; }

  /// <summary>Gets whether this value can be used as a node identity.</summary>
  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  /// <inheritdoc/>
  public override string ToString() => Value ?? string.Empty;

  public static implicit operator LogicalNodeId(string value) => new(value);
}
