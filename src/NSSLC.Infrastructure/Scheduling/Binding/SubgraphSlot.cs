using System;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>One externally bindable slot of a declared boundary.</summary>
/// <remarks>
/// The slot is the boundary's own statement of what a caller may bind: which component, under which
/// role, on which source node. A boundary's external binding signature is the multiset of these
/// components, so a boundary containing <c>a,b</c> is not a candidate for <c>Add(a)</c>.
/// <para>
/// An optional slot may be left unbound. Optionality is a declared rule, never inferred: a call
/// that omits it binds fewer components, and the record shows exactly which slots stayed empty.
/// </para>
/// </remarks>
public readonly record struct SubgraphSlot
{
  /// <summary>Creates a slot.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="component"/> is invalid.</exception>
  /// <exception cref="ArgumentException"><paramref name="slot"/> is invalid.</exception>
  public SubgraphSlot(
      ComponentId component,
      ComponentSlotId slot,
      NodeId node,
      bool isOptional = false)
  {
    if (!component.IsValid)
    {
      throw new ArgumentOutOfRangeException(nameof(component));
    }

    if (!slot.IsValid)
    {
      throw new ArgumentException("A subgraph slot needs a valid slot identity.", nameof(slot));
    }

    Component = component;
    Slot = slot;
    Node = node;
    IsOptional = isOptional;
  }

  /// <summary>Gets the component this slot exposes.</summary>
  public ComponentId Component { get; }

  /// <summary>Gets the role identity of this slot.</summary>
  public ComponentSlotId Slot { get; }

  /// <summary>Gets the source node that owns this slot.</summary>
  public NodeId Node { get; }

  /// <summary>Gets whether a call may leave this slot unbound.</summary>
  public bool IsOptional { get; }

  /// <inheritdoc/>
  public override string ToString() =>
      IsOptional ? $"{Component}@{Slot}@{Node}?" : $"{Component}@{Slot}@{Node}";
}
