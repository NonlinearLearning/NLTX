using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Terraria.Scheduling;

/// <summary>A complete group-closed selection of a static collaboration graph.</summary>
public sealed class DynamicPlan
{
  private DynamicPlan(
      StaticDAG staticGraph,
      IReadOnlyList<CollaborationGroupId> selectedGroups,
      IReadOnlyList<CollaborationGroupId> dependencyClosure,
      IReadOnlyList<ComponentId> components,
      IReadOnlyList<StaticDagNode> nodes,
      IReadOnlyList<Terraria.Scheduling.Dag.DagEdge<NodeId>> edges,
      GraphHash graphHash,
      PlanVersion planVersion)
  {
    StaticGraph = staticGraph;
    SelectedGroups = selectedGroups;
    DependencyClosure = dependencyClosure;
    Components = components;
    Nodes = nodes;
    Edges = edges;
    GraphHash = graphHash;
    PlanVersion = planVersion;
  }

  public StaticDAG StaticGraph { get; }

  public IReadOnlyList<CollaborationGroupId> SelectedGroups { get; }

  public IReadOnlyList<CollaborationGroupId> DependencyClosure { get; }

  public IReadOnlyList<ComponentId> Components { get; }

  public IReadOnlyList<StaticDagNode> Nodes { get; }

  public IReadOnlyList<Terraria.Scheduling.Dag.DagEdge<NodeId>> Edges { get; }

  public GraphHash GraphHash { get; }

  public PlanVersion PlanVersion { get; }

  public bool ContainsGroup(CollaborationGroupId id) => DependencyClosure.Contains(id);

  public bool ContainsNode(NodeId id) => Nodes.Any(node => node.Id == id);

  public StaticDagNode GetNode(NodeId id)
  {
    return Nodes.FirstOrDefault(node => node.Id == id)
        ?? throw new KeyNotFoundException($"Node '{id}' is not active in this dynamic plan.");
  }

  public static DynamicPlan Select(StaticDAG staticGraph, IEnumerable<CollaborationGroupId> selectedGroups)
  {
    ArgumentNullException.ThrowIfNull(staticGraph);
    ArgumentNullException.ThrowIfNull(selectedGroups);

    HashSet<CollaborationGroupId> selected = [];
    foreach (CollaborationGroupId group in selectedGroups)
    {
      if (!selected.Add(group))
      {
        continue;
      }

      if (!staticGraph.Groups.ContainsKey(group))
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.MissingDependency,
            $"Dynamic plan selected unregistered collaboration group '{group}'.");
      }
    }

    HashSet<CollaborationGroupId> closure = [];
    foreach (CollaborationGroupId group in selected)
    {
      AddClosure(staticGraph.Groups, group, closure);
    }

    List<CollaborationGroupId> orderedSelected = selected.OrderBy(static item => item.Value,
        StringComparer.Ordinal).ToList();
    List<CollaborationGroupId> orderedClosure = closure.OrderBy(static item => item.Value,
        StringComparer.Ordinal).ToList();
    HashSet<CollaborationGroupId> active = [.. orderedClosure];
    List<StaticDagNode> nodes = staticGraph.Nodes
        .Where(node => active.Contains(node.GroupId))
        .OrderBy(static node => node.Id.Value, StringComparer.Ordinal)
        .ToList();
    HashSet<NodeId> activeNodes = [.. nodes.Select(static node => node.Id)];
    List<Terraria.Scheduling.Dag.DagEdge<NodeId>> edges = staticGraph.Edges
        .Where(edge => activeNodes.Contains(edge.From) && activeNodes.Contains(edge.To))
        .OrderBy(static edge => edge.From.Value, StringComparer.Ordinal)
        .ThenBy(static edge => edge.To.Value, StringComparer.Ordinal)
        .ToList();
    List<ComponentId> components = orderedClosure
        .SelectMany(groupId => staticGraph.Groups[groupId].Components)
        .Concat(nodes
        .SelectMany(static node => node.FreshReads
            .Concat(node.ProducedWrites)
            .Concat(node.RuntimeReads)
            .Concat(node.RuntimeWrites)))
        .Distinct()
        .OrderBy(static id => id.Value)
        .ToList();

    StringBuilder canonical = new();
    canonical.Append("STATIC|").Append(staticGraph.GraphHash).Append('|');
    canonical.Append(string.Join(',', orderedSelected)).Append('|');
    canonical.Append(string.Join(',', orderedClosure)).Append('|');
    canonical.Append(string.Join(',', nodes.Select(static node => node.Id))).Append('|');
    canonical.Append(string.Join(';', edges.Select(static edge => $"{edge.From}>{edge.To}")));
    GraphHash hash = new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))));
    PlanVersion version = StaticDAG.VersionFromHash(hash);

    return new DynamicPlan(
        staticGraph,
        Array.AsReadOnly(orderedSelected.ToArray()),
        Array.AsReadOnly(orderedClosure.ToArray()),
        Array.AsReadOnly(components.ToArray()),
        Array.AsReadOnly(nodes.ToArray()),
        Array.AsReadOnly(edges.ToArray()),
        hash,
        version);
  }

  private static void AddClosure(
      IReadOnlyDictionary<CollaborationGroupId, CollaborationGroupManifest> groups,
      CollaborationGroupId group,
      HashSet<CollaborationGroupId> closure)
  {
    if (!closure.Add(group))
    {
      return;
    }

    if (!groups.TryGetValue(group, out CollaborationGroupManifest? manifest))
    {
      throw new CollaborationGraphException(
          CollaborationGraphFailureKind.MissingDependency,
          $"Collaboration group '{group}' is not registered.");
    }

    foreach (CollaborationGroupId dependency in manifest.Dependencies)
    {
      AddClosure(groups, dependency, closure);
    }
  }
}

/// <summary>Named alias for callers that use the acronym spelling from the design document.</summary>
public sealed class DynamicDAG
{
  private DynamicDAG(DynamicPlan plan)
  {
    Plan = plan;
  }

  public DynamicPlan Plan { get; }

  public IReadOnlyList<CollaborationGroupId> SelectedGroups => Plan.SelectedGroups;

  public IReadOnlyList<CollaborationGroupId> DependencyClosure => Plan.DependencyClosure;

  public IReadOnlyList<StaticDagNode> Nodes => Plan.Nodes;

  public IReadOnlyList<Terraria.Scheduling.Dag.DagEdge<NodeId>> Edges => Plan.Edges;

  public GraphHash GraphHash => Plan.GraphHash;

  public PlanVersion PlanVersion => Plan.PlanVersion;

  public static DynamicDAG Select(StaticDAG staticGraph, IEnumerable<CollaborationGroupId> selectedGroups)
      => new(DynamicPlan.Select(staticGraph, selectedGroups));
}

/// <summary>
/// Owns the current plan and accepts replacements only between ticks. A pending plan is immutable,
/// so all systems in one tick observe the same selection.
/// </summary>
public sealed class DynamicPlanController
{
  private DynamicPlan? _pending;
  private bool _inTick;

  public DynamicPlanController(DynamicPlan initialPlan)
  {
    CurrentPlan = initialPlan ?? throw new ArgumentNullException(nameof(initialPlan));
  }

  public DynamicPlan CurrentPlan { get; private set; }

  public bool IsInTick => _inTick;

  public bool HasPendingPlan => _pending is not null;

  /// <summary>Queues a validated plan for the next tick boundary.</summary>
  public void RequestPlan(DynamicPlan plan)
  {
    ArgumentNullException.ThrowIfNull(plan);
    if (_inTick)
    {
      throw new InvalidOperationException(
          "A dynamic scheduling plan cannot change in the middle of a tick.");
    }

    _pending = plan;
  }

  /// <summary>Starts a tick and atomically applies the pending plan, if any.</summary>
  public DynamicPlan BeginTick()
  {
    if (_inTick)
    {
      throw new InvalidOperationException("The dynamic scheduling plan is already in a tick.");
    }

    if (_pending is not null)
    {
      CurrentPlan = _pending;
      _pending = null;
    }

    _inTick = true;
    return CurrentPlan;
  }

  public void EndTick()
  {
    if (!_inTick)
    {
      throw new InvalidOperationException("The dynamic scheduling plan is not in a tick.");
    }

    _inTick = false;
  }
}

