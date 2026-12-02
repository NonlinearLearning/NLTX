using System;

namespace Terraria.Scheduling.Dag;

/// <summary>Stable identity of one network processing node.</summary>
/// <remarks>
/// See <see cref="LogicalNodeId"/> for why the two node kinds do not share one id type.
/// </remarks>
public readonly record struct NetworkNodeId
{
  /// <summary>Creates an id.</summary>
  /// <exception cref="ArgumentException"><paramref name="value"/> is empty whitespace.</exception>
  public NetworkNodeId(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException(
          "A network node id must contain non-whitespace text.", nameof(value));
    }

    Value = value.Trim();
  }

  /// <summary>Gets the declared identity.</summary>
  public string Value { get; }

  /// <summary>Gets whether this value can be used as a node identity.</summary>
  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  /// <inheritdoc/>
  public override string ToString() => Value ?? string.Empty;

  public static implicit operator NetworkNodeId(string value) => new(value);
}
