using System;
using System.Collections.Generic;
using Terraria.Scheduling;

namespace Terraria.Scheduling.Binding;

/// <summary>Stable identity of one <c>Add</c> finding.</summary>
/// <remarks>
/// Codes are append-only: a new finding gets a new member, an existing member never changes meaning,
/// and callers switch on the code instead of matching message text.
/// </remarks>
public enum SubgraphBindingDiagnosticCode : byte
{
  /// <summary>The call carried no binding item.</summary>
  EmptyBindingList = 0,

  /// <summary>A binding item names a component the catalog does not offer.</summary>
  UnknownComponent = 1,

  /// <summary>No declared boundary exposes exactly this binding signature.</summary>
  NoMatchingSubgraph = 2,

  /// <summary>More than one declared boundary exposes this signature.</summary>
  AmbiguousSubgraph = 3,

  /// <summary>A component occupies several slots and the call cannot say which one it means.</summary>
  AmbiguousSlotMapping = 4,

  /// <summary>Two items bind the same slot with descriptions that are not provably equal.</summary>
  DuplicateBindingConflict = 5,

  /// <summary>The call was made against a definition version other than the current one.</summary>
  StaleDefinitionVersion = 6,

  /// <summary>An item constrains a slot the selected boundary does not expose.</summary>
  UnsatisfiedSlotConstraint = 7,

  /// <summary>The selected boundary needs a component that neither a slot nor a port covers.</summary>
  UnsatisfiedDependency = 8,

  /// <summary>The selected boundary declares a port no provided component satisfies.</summary>
  UnsatisfiedExternalPort = 9,

  /// <summary>The search stopped at its budget before it could enumerate every candidate.</summary>
  SearchBudgetExceeded = 10,

  /// <summary>The registry is sealed and takes no further binding.</summary>
  RegistrySealed = 11,

  /// <summary>The subgraph is already bound with a different static description.</summary>
  ConflictingRegistration = 12,
}

/// <summary>One finding about a rejected <c>Add</c>.</summary>
/// <remarks>
/// The payload is typed rather than textual: the components, candidate subgraphs and slots are the
/// objects the resolver reasoned about, so a caller can act on them without parsing the message.
/// </remarks>
public sealed record SubgraphBindingDiagnostic(
    SubgraphBindingDiagnosticCode Code,
    string Message)
{
  /// <summary>Gets the components the finding is about, ascending.</summary>
  public IReadOnlyList<ComponentId> Components { get; init; } = Array.Empty<ComponentId>();

  /// <summary>Gets every locatable candidate, in declaration order.</summary>
  public IReadOnlyList<SubgraphId> Candidates { get; init; } = Array.Empty<SubgraphId>();

  /// <summary>Gets the slots the finding is about, when there are any.</summary>
  public IReadOnlyList<ComponentSlotId> Slots { get; init; } = Array.Empty<ComponentSlotId>();

  /// <inheritdoc/>
  public override string ToString() => $"{Code} {Message}";
}
