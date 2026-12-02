using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>One binding boundary a source definition allows <c>Add</c> to select.</summary>
/// <remarks>
/// A boundary is declared, never inferred: the nodes it covers, the slots it exposes, the components
/// it needs and the ports it hands off are all part of the contract. Two boundaries may share a
/// signature and still be different subgraphs; that case is reported as ambiguity instead of being
/// resolved by a hidden priority.
/// </remarks>
public sealed record SubgraphBoundary
{
  /// <summary>Creates a boundary.</summary>
  /// <exception cref="ArgumentException">
  /// The boundary has no slot, no node, a repeated slot id, a repeated node, a required component
  /// that no slot and no port can satisfy, or two ports for one component.
  /// </exception>
  public SubgraphBoundary(
      SubgraphId id,
      IEnumerable<SubgraphSlot> slots,
      IEnumerable<NodeId> nodes,
      IEnumerable<SubgraphExternalPort>? externalPorts = null,
      IEnumerable<ComponentId>? requiredComponents = null)
  {
    if (!id.IsValid)
    {
      throw new ArgumentException("A boundary needs a valid subgraph id.", nameof(id));
    }

    ArgumentNullException.ThrowIfNull(slots);
    ArgumentNullException.ThrowIfNull(nodes);

    List<SubgraphSlot> slotCopy = [.. slots];
    if (slotCopy.Count == 0)
    {
      throw new ArgumentException(
          "A boundary must expose at least one bindable slot.", nameof(slots));
    }

    HashSet<ComponentSlotId> seenSlots = [];
    foreach (SubgraphSlot slot in slotCopy)
    {
      if (!seenSlots.Add(slot.Slot))
      {
        throw new ArgumentException(
            $"Boundary '{id}' declares slot '{slot.Slot}' twice.", nameof(slots));
      }
    }

    List<NodeId> nodeCopy = [.. nodes];
    if (nodeCopy.Count == 0)
    {
      throw new ArgumentException("A boundary must cover at least one node.", nameof(nodes));
    }

    HashSet<NodeId> seenNodes = [.. nodeCopy];
    if (seenNodes.Count != nodeCopy.Count)
    {
      throw new ArgumentException(
          $"Boundary '{id}' covers the same node twice.", nameof(nodes));
    }

    List<SubgraphExternalPort> portCopy = externalPorts is null ? [] : [.. externalPorts];
    HashSet<ComponentId> portComponents = [];
    foreach (SubgraphExternalPort port in portCopy)
    {
      if (!portComponents.Add(port.Component))
      {
        throw new ArgumentException(
            $"Boundary '{id}' declares two ports for '{port.Component}'.", nameof(externalPorts));
      }
    }

    List<ComponentId> signature = new(slotCopy.Count);
    foreach (SubgraphSlot slot in slotCopy)
    {
      signature.Add(slot.Component);
    }

    signature.Sort();

    List<ComponentId> needs = [];
    HashSet<ComponentId> exposed = [.. signature];
    foreach (ComponentId required in requiredComponents ?? [])
    {
      if (portComponents.Contains(required))
      {
        throw new ArgumentException(
            $"Boundary '{id}' lists '{required}' both as a port and as a required component.",
            nameof(requiredComponents));
      }

      if (!exposed.Contains(required) && !needs.Contains(required))
      {
        needs.Add(required);
      }
    }

    needs.Sort();

    Id = id;
    Slots = slotCopy.AsReadOnly();
    Nodes = nodeCopy.AsReadOnly();
    ExternalPorts = portCopy.AsReadOnly();
    RequiredComponents = needs.AsReadOnly();
    SignatureComponents = signature.AsReadOnly();
    SignatureKey = NormalizedBindingKey.BuildCanonical(signature);
    RequiredComponentCount = CountRequired(slotCopy);
    OptionalComponentCount = slotCopy.Count - RequiredComponentCount;
  }

  /// <summary>Gets the declared identity.</summary>
  public SubgraphId Id { get; }

  /// <summary>Gets the bindable slots, in declaration order.</summary>
  public IReadOnlyList<SubgraphSlot> Slots { get; }

  /// <summary>Gets the source nodes this boundary covers, in declaration order.</summary>
  public IReadOnlyList<NodeId> Nodes { get; }

  /// <summary>Gets every declared external port, in declaration order.</summary>
  public IReadOnlyList<SubgraphExternalPort> ExternalPorts { get; }

  /// <summary>Gets the components this boundary needs but does not expose.</summary>
  /// <remarks>
  /// Every entry must be covered by a declared port. The resolver never adds these components to
  /// the call and never walks ancestors looking for something that would do.
  /// </remarks>
  public IReadOnlyList<ComponentId> RequiredComponents { get; }

  /// <summary>Gets the external binding signature as a component multiset.</summary>
  public IReadOnlyList<ComponentId> SignatureComponents { get; }

  /// <summary>Gets the index text of the signature.</summary>
  public string SignatureKey { get; }

  /// <summary>Gets how many slots must be bound.</summary>
  public int RequiredComponentCount { get; }

  /// <summary>Gets how many slots may be left unbound.</summary>
  public int OptionalComponentCount { get; }

  /// <summary>Gets how many of <paramref name="component"/>'s slots must be bound.</summary>
  /// <param name="component">The component to count.</param>
  /// <returns>The required occurrence count.</returns>
  public int RequiredCountOf(ComponentId component)
  {
    return CountOf(Slots, component, optionalOnly: false);
  }

  /// <summary>Gets how many of <paramref name="component"/>'s slots are optional.</summary>
  /// <param name="component">The component to count.</param>
  /// <returns>The optional occurrence count.</returns>
  public int OptionalCountOf(ComponentId component) =>
      CountOf(Slots, component, optionalOnly: true);

  /// <inheritdoc/>
  public override string ToString() => $"{Id} {SignatureKey}";

  private static int CountRequired(IReadOnlyList<SubgraphSlot> slots)
  {
    int count = 0;
    foreach (SubgraphSlot slot in slots)
    {
      if (!slot.IsOptional)
      {
        count++;
      }
    }

    return count;
  }

  private static int CountOf(
      IReadOnlyList<SubgraphSlot> slots,
      ComponentId component,
      bool optionalOnly)
  {
    int count = 0;
    foreach (SubgraphSlot slot in slots)
    {
      if (slot.Component == component && slot.IsOptional == optionalOnly)
      {
        count++;
      }
    }

    return count;
  }
}
