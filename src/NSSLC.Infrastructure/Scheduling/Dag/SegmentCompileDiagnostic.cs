using System;
using System.Collections.Generic;

namespace Terraria.Scheduling.Dag;

/// <summary>Stable identity of one compilation finding.</summary>
/// <remarks>
/// Codes are append-only: a new finding gets a new member, an existing member never changes
/// meaning, and callers switch on the code instead of matching message text.
/// </remarks>
public enum SegmentCompileDiagnosticCode : byte
{
  /// <summary>A node id carries no usable text.</summary>
  InvalidNodeIdentity = 0,

  /// <summary>The logical graph declares one node twice.</summary>
  DuplicateLogicalNode = 1,

  /// <summary>The network graph declares one node twice.</summary>
  DuplicateNetworkNode = 2,

  /// <summary>An edge names an endpoint the same graph does not declare.</summary>
  UnknownSourceEndpoint = 3,

  /// <summary>A source edge starts and ends at the same node.</summary>
  SourceSelfEdge = 4,

  /// <summary>A source graph declares one ordered pair twice.</summary>
  DuplicateSourceEdge = 5,

  /// <summary>A source graph's own edges contain a cycle.</summary>
  SourceCycle = 6,

  /// <summary>A network node of this compilation has no placement.</summary>
  MissingPlacement = 7,

  /// <summary>One network node is placed more than once.</summary>
  DuplicatePlacement = 8,

  /// <summary>A placement names a network node outside this compilation's network graph.</summary>
  UnknownPlacementNode = 9,

  /// <summary>A placement anchor does not name a direct logical edge.</summary>
  NonDirectPlacementEdge = 10,

  /// <summary>The merged graph contains a cycle.</summary>
  MergeCycle = 11,

  /// <summary>A placement carries no anchor.</summary>
  MissingPlacementAnchor = 12,
}

/// <summary>One finding about a rejected compilation.</summary>
/// <remarks>
/// The payload is typed, not textual: the nodes, the anchor and the edge path are the objects the
/// compiler reasoned about, so a caller can act on them without parsing the message.
/// </remarks>
public sealed record SegmentCompileDiagnostic(
    SegmentCompileDiagnosticCode Code,
    string Message)
{
  /// <summary>Gets the nodes this finding is about, in the compiler's order.</summary>
  public IReadOnlyList<SegmentNodeRef> Nodes { get; init; } = Array.Empty<SegmentNodeRef>();

  /// <summary>Gets the placement anchor this finding is about, when there is one.</summary>
  public NetworkAnchor? Anchor { get; init; }

  /// <summary>Gets the edge path that closed a cycle, with each edge's origin.</summary>
  public IReadOnlyList<SegmentDagEdge> Path { get; init; } = Array.Empty<SegmentDagEdge>();

  /// <inheritdoc/>
  public override string ToString() => $"{Code} {Message}";
}
