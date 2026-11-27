using System;

namespace Terraria.Scheduling.Dag;

/// <summary>How strongly a <see cref="DagDiagnostic"/> rejects the compiled graph.</summary>
public enum DagDiagnosticSeverity : byte
{
  /// <summary>The graph cannot be executed as declared.</summary>
  Error = 0,

  /// <summary>The graph runs, but its order depends on something that is not declared.</summary>
  Warning = 1,

  /// <summary>Evidence about how the declared edges relate to the read and write sets.</summary>
  Info = 2,
}

/// <summary>Stable identity of one compile-time finding.</summary>
/// <remarks>
/// Codes are append-only: a new finding gets a new member, and an existing member never changes
/// meaning, so logs and verification baselines stay comparable across builds.
/// </remarks>
public enum DagDiagnosticCode : byte
{
  /// <summary>Two nodes share one key; the first declaration wins.</summary>
  DuplicateNode = 0,

  /// <summary>An edge endpoint is not part of the compiled node set.</summary>
  UnknownNode = 1,

  /// <summary>An edge starts and ends at the same node.</summary>
  SelfEdge = 2,

  /// <summary>The same ordered pair is declared more than once.</summary>
  DuplicateEdge = 3,

  /// <summary>The declared edges contain a cycle.</summary>
  Cycle = 4,

  /// <summary>A node has no declared edge in either direction.</summary>
  IsolatedNode = 5,

  /// <summary>A declared edge is also derivable from the read and write sets.</summary>
  DeclaredDataEdge = 6,

  /// <summary>A declared edge has no supporting read and write relationship.</summary>
  ControlEdge = 7,

  /// <summary>The read and write sets imply an edge that was never declared.</summary>
  UnorderedDataEdge = 8,

  /// <summary>An edge leaves its phase, where the phase boundary already orders both ends.</summary>
  CrossPhaseDependency = 9,

  /// <summary>An edge runs against the declaration order the nodes were given in.</summary>
  OrderConflict = 10,

  /// <summary>Two nodes of one wave share data, so they cannot actually run in parallel.</summary>
  SameLayerConflict = 11,

  /// <summary>The structural playback barrier is placed before a writer or after a reader.</summary>
  BarrierViolation = 12,
}

/// <summary>One compile-time finding about a compiled graph.</summary>
public sealed record DagDiagnostic(
    DagDiagnosticSeverity Severity,
    DagDiagnosticCode Code,
    string Message)
{
  /// <inheritdoc/>
  public override string ToString() => $"{Severity,-7} {Code,-20} {Message}";
}
