using System;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>One dependency a boundary hands off to an external provider.</summary>
/// <remarks>
/// A port is declared, not discovered: the source definition names the component and the provider
/// that must supply it. The resolver verifies the port instead of walking ancestors and guessing
/// what the subgraph would have needed.
/// </remarks>
public readonly record struct SubgraphExternalPort
{
  /// <summary>Creates a port.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="component"/> is invalid.</exception>
  /// <exception cref="ArgumentException"><paramref name="provider"/> is empty whitespace.</exception>
  public SubgraphExternalPort(ComponentId component, string provider)
  {
    if (!component.IsValid)
    {
      throw new ArgumentOutOfRangeException(nameof(component));
    }

    if (string.IsNullOrWhiteSpace(provider))
    {
      throw new ArgumentException("A port needs a provider identity.", nameof(provider));
    }

    Component = component;
    Provider = provider.Trim();
  }

  /// <summary>Gets the component the provider must supply.</summary>
  public ComponentId Component { get; }

  /// <summary>Gets the declared provider identity.</summary>
  public string Provider { get; }

  /// <inheritdoc/>
  public override string ToString() => $"{Component}<-{Provider}";
}
