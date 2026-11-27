using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Terraria.Scheduling.Dag;

namespace Terraria.Scheduling;

/// <summary>Stable failure categories emitted while validating a collaboration graph.</summary>
public enum CollaborationGraphFailureKind : byte
{
  UnknownComponent = 0,
  DuplicateGroup = 1,
  DuplicateNode = 2,
  UnknownNode = 3,
  DuplicateEdge = 4,
  ConflictingEdge = 5,
  MissingDependency = 6,
  Cycle = 7,
  InvalidReadWrite = 8,
  OwnerConflict = 9,
  RuntimeAccessConflict = 10,
}

/// <summary>Stable, structured rejection from a static or dynamic collaboration graph.</summary>
public sealed class CollaborationGraphException : InvalidOperationException
{
  public CollaborationGraphException(CollaborationGraphFailureKind kind, string message)
      : base(message)
  {
    Kind = kind;
  }

  public CollaborationGraphFailureKind Kind { get; }
}

/// <summary>One atomic collaboration group manifest.</summary>
public sealed record CollaborationGroupManifest
{
  public CollaborationGroupManifest(
      CollaborationGroupId id,
      int version,
      IReadOnlyList<ComponentId> components,
      IReadOnlyList<NodeId> nodes,
      IReadOnlyList<DagEdge<NodeId>> edges,
      IReadOnlyList<CollaborationGroupId> dependencies,
      IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> freshReads,
      IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> producedWrites,
      IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> runtimeReads,
      IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> runtimeWrites)
  {
    if (!id.IsValid)
    {
      throw new ArgumentException("The collaboration group id must be valid.", nameof(id));
    }

    if (version < 1)
    {
      throw new ArgumentOutOfRangeException(nameof(version));
    }

    ArgumentNullException.ThrowIfNull(components);
    ArgumentNullException.ThrowIfNull(nodes);
    ArgumentNullException.ThrowIfNull(edges);
    ArgumentNullException.ThrowIfNull(dependencies);
    ArgumentNullException.ThrowIfNull(freshReads);
    ArgumentNullException.ThrowIfNull(producedWrites);
    ArgumentNullException.ThrowIfNull(runtimeReads);
    ArgumentNullException.ThrowIfNull(runtimeWrites);

    Id = id;
    Version = version;
    Components = Copy(components);
    Nodes = Copy(nodes);
    Edges = Copy(edges);
    Dependencies = Copy(dependencies);
    FreshReads = CopyMap(freshReads);
    ProducedWrites = CopyMap(producedWrites);
    RuntimeReads = CopyMap(runtimeReads);
    RuntimeWrites = CopyMap(runtimeWrites);
  }

  public CollaborationGroupId Id { get; }

  public int Version { get; }

  public IReadOnlyList<ComponentId> Components { get; }

  public IReadOnlyList<NodeId> Nodes { get; }

  public IReadOnlyList<DagEdge<NodeId>> Edges { get; }

  public IReadOnlyList<CollaborationGroupId> Dependencies { get; }

  public IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> FreshReads { get; }

  public IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> ProducedWrites { get; }

  public IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> RuntimeReads { get; }

  public IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> RuntimeWrites { get; }

  private static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> source)
  {
    return Array.AsReadOnly(source.ToArray());
  }

  private static IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> CopyMap(
      IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> source)
  {
    Dictionary<NodeId, IReadOnlyList<ComponentId>> copy = [];
    foreach ((NodeId key, IReadOnlyList<ComponentId> value) in source)
    {
      if (!key.IsValid || value is null)
      {
        throw new ArgumentException("Manifest node maps cannot contain invalid entries.");
      }

      copy.Add(key, Array.AsReadOnly(value.ToArray()));
    }

    return new System.Collections.ObjectModel.ReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>>(
        copy);
  }
}

/// <summary>Registry of manifests. Registration is separate from entity composition.</summary>
public sealed class CollaborationGroupCatalog : IReadOnlyCollection<CollaborationGroupManifest>
{
  private readonly Dictionary<CollaborationGroupId, CollaborationGroupManifest> _groups = [];
  private bool _sealed;

  public int Count => _groups.Count;

  public IEnumerable<CollaborationGroupManifest> Groups => _groups.Values;

  public bool IsSealed => _sealed;

  public CollaborationGroupManifest Register(CollaborationGroupManifest manifest)
  {
    ArgumentNullException.ThrowIfNull(manifest);
    if (_sealed)
    {
      throw new InvalidOperationException("The collaboration group catalog is sealed.");
    }

    if (!_groups.TryAdd(manifest.Id, manifest))
    {
      throw new CollaborationGraphException(
          CollaborationGraphFailureKind.DuplicateGroup,
          $"Collaboration group '{manifest.Id}' is already registered.");
    }

    return manifest;
  }

  public void Seal() => _sealed = true;

  public bool TryGet(CollaborationGroupId id, out CollaborationGroupManifest manifest)
      => _groups.TryGetValue(id, out manifest!);

  public CollaborationGroupManifest GetRequired(CollaborationGroupId id)
  {
    return TryGet(id, out CollaborationGroupManifest? manifest)
        ? manifest
        : throw new CollaborationGraphException(
            CollaborationGraphFailureKind.MissingDependency,
            $"Collaboration group '{id}' is not registered.");
  }

  public StaticDAG CompileStatic(ComponentCatalog components)
  {
    ArgumentNullException.ThrowIfNull(components);
    return StaticDAG.Compile(components, _groups.Values.ToArray());
  }

  public IEnumerator<CollaborationGroupManifest> GetEnumerator() => _groups.Values.GetEnumerator();

  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>One fully expanded node in a static collaboration graph.</summary>
public sealed record StaticDagNode(
    NodeId Id,
    CollaborationGroupId GroupId,
    IReadOnlyList<ComponentId> FreshReads,
    IReadOnlyList<ComponentId> ProducedWrites,
    IReadOnlyList<ComponentId> RuntimeReads,
    IReadOnlyList<ComponentId> RuntimeWrites);

/// <summary>Closed union of all registered collaboration groups.</summary>
public sealed class StaticDAG
{
  private StaticDAG(
      ComponentCatalog components,
      IReadOnlyDictionary<CollaborationGroupId, CollaborationGroupManifest> groups,
      IReadOnlyList<ComponentId> componentIds,
      IReadOnlyList<StaticDagNode> nodes,
      IReadOnlyList<DagEdge<NodeId>> edges,
      GraphHash graphHash,
      PlanVersion planVersion)
  {
    ComponentCatalog = components;
    Groups = groups;
    Components = componentIds;
    Nodes = nodes;
    Edges = edges;
    GraphHash = graphHash;
    PlanVersion = planVersion;
  }

  public ComponentCatalog ComponentCatalog { get; }

  public IReadOnlyDictionary<CollaborationGroupId, CollaborationGroupManifest> Groups { get; }

  public IReadOnlyList<ComponentId> Components { get; }

  public IReadOnlyList<StaticDagNode> Nodes { get; }

  public IReadOnlyList<DagEdge<NodeId>> Edges { get; }

  public GraphHash GraphHash { get; }

  public PlanVersion PlanVersion { get; }

  public static StaticDAG Compile(
      ComponentCatalog components,
      IReadOnlyCollection<CollaborationGroupManifest> manifests)
  {
    ArgumentNullException.ThrowIfNull(components);
    ArgumentNullException.ThrowIfNull(manifests);

    Dictionary<CollaborationGroupId, CollaborationGroupManifest> groups = [];
    foreach (CollaborationGroupManifest manifest in manifests)
    {
      ArgumentNullException.ThrowIfNull(manifest);
      if (!groups.TryAdd(manifest.Id, manifest))
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.DuplicateGroup,
            $"Collaboration group '{manifest.Id}' is declared more than once.");
      }
    }

    ValidateDependencies(groups);
    Dictionary<NodeId, StaticDagNode> nodes = [];
    List<DagEdge<NodeId>> edges = [];
    HashSet<(NodeId From, NodeId To)> edgeSet = [];
    HashSet<(NodeId From, NodeId To)> reverseEdgeSet = [];
    HashSet<ComponentId> referencedComponents = [];

    foreach (CollaborationGroupManifest group in groups.Values.OrderBy(static item => item.Id.Value,
                 StringComparer.Ordinal))
    {
      HashSet<ComponentId> groupComponents = [.. group.Components];
      ValidateComponentList(components, group.Components, group.Id);
      foreach (ComponentId component in groupComponents)
      {
        referencedComponents.Add(component);
      }

      HashSet<NodeId> groupNodes = [];
      foreach (NodeId node in group.Nodes)
      {
        if (!groupNodes.Add(node))
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.DuplicateNode,
              $"Node '{node}' is repeated in collaboration group '{group.Id}'.");
        }

        if (nodes.ContainsKey(node))
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.DuplicateNode,
              $"Node '{node}' is declared by more than one collaboration group.");
        }

        IReadOnlyList<ComponentId> freshReads = MapFor(group.FreshReads, node);
        IReadOnlyList<ComponentId> producedWrites = MapFor(group.ProducedWrites, node);
        IReadOnlyList<ComponentId> runtimeReads = MapFor(group.RuntimeReads, node);
        IReadOnlyList<ComponentId> runtimeWrites = MapFor(group.RuntimeWrites, node);
        ValidateNodeComponents(
            components,
            groupComponents,
            group.Id,
            node,
            freshReads,
            producedWrites,
            runtimeReads,
            runtimeWrites);
        nodes.Add(
            node,
            new StaticDagNode(
                node,
                group.Id,
                freshReads,
                producedWrites,
                runtimeReads,
                runtimeWrites));
      }

      foreach (DagEdge<NodeId> edge in group.Edges)
      {
        bool fromKnown = nodes.ContainsKey(edge.From) || IsDependencyNode(groups, group, edge.From);
        bool toKnown = nodes.ContainsKey(edge.To) || IsDependencyNode(groups, group, edge.To);
        if (!fromKnown || !toKnown)
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.UnknownNode,
              $"Group '{group.Id}' edge '{edge.From} -> {edge.To}' names a node outside the "
              + "group or its dependency closure.");
        }

        if (!edgeSet.Add((edge.From, edge.To)))
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.DuplicateEdge,
              $"Edge '{edge.From} -> {edge.To}' is declared more than once.");
        }

        if (reverseEdgeSet.Contains((edge.From, edge.To)))
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.ConflictingEdge,
              $"Edges '{edge.From} -> {edge.To}' and '{edge.To} -> {edge.From}' conflict.");
        }

        reverseEdgeSet.Add((edge.To, edge.From));
        edges.Add(edge);
      }
    }

    ValidateAcyclic(nodes.Keys.ToArray(), edges);
    ValidateOwners(components, nodes.Values);

    List<ComponentId> orderedComponents = referencedComponents.OrderBy(static item => item.Value).ToList();
    List<StaticDagNode> orderedNodes = nodes.Values.OrderBy(static item => item.Id.Value,
        StringComparer.Ordinal).ToList();
    List<DagEdge<NodeId>> orderedEdges = edges.OrderBy(static item => item.From.Value,
        StringComparer.Ordinal).ThenBy(static item => item.To.Value, StringComparer.Ordinal).ToList();
    GraphHash hash = ComputeHash(components, groups.Values, orderedComponents, orderedNodes, orderedEdges);
    PlanVersion planVersion = VersionFromHash(hash);
    Dictionary<CollaborationGroupId, CollaborationGroupManifest> readOnlyGroups =
        new(groups);
    return new StaticDAG(
        components,
        new System.Collections.ObjectModel.ReadOnlyDictionary<CollaborationGroupId,
            CollaborationGroupManifest>(readOnlyGroups),
        Array.AsReadOnly(orderedComponents.ToArray()),
        Array.AsReadOnly(orderedNodes.ToArray()),
        Array.AsReadOnly(orderedEdges.ToArray()),
        hash,
        planVersion);
  }

  private static void ValidateDependencies(
      IReadOnlyDictionary<CollaborationGroupId, CollaborationGroupManifest> groups)
  {
    Dictionary<CollaborationGroupId, int> state = [];
    foreach (CollaborationGroupManifest group in groups.Values)
    {
      Visit(group.Id);
    }

    void Visit(CollaborationGroupId id)
    {
      if (state.TryGetValue(id, out int current))
      {
        if (current == 1)
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.Cycle,
              $"Collaboration group dependency cycle includes '{id}'.");
        }

        return;
      }

      if (!groups.TryGetValue(id, out CollaborationGroupManifest? group))
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.MissingDependency,
            $"Collaboration group '{id}' is missing from the catalog.");
      }

      state[id] = 1;
      foreach (CollaborationGroupId dependency in group.Dependencies)
      {
        Visit(dependency);
      }

      state[id] = 2;
    }
  }

  private static bool IsDependencyNode(
      IReadOnlyDictionary<CollaborationGroupId, CollaborationGroupManifest> groups,
      CollaborationGroupManifest group,
      NodeId node)
  {
    HashSet<CollaborationGroupId> visited = [];
    return Visit(group.Dependencies);

    bool Visit(IEnumerable<CollaborationGroupId> dependencies)
    {
      foreach (CollaborationGroupId dependency in dependencies)
      {
        if (!visited.Add(dependency) || !groups.TryGetValue(dependency, out CollaborationGroupManifest? manifest))
        {
          continue;
        }

        if (manifest.Nodes.Contains(node))
        {
          return true;
        }

        if (Visit(manifest.Dependencies))
        {
          return true;
        }
      }

      return false;
    }
  }

  private static void ValidateComponentList(
      ComponentCatalog components,
      IReadOnlyList<ComponentId> ids,
      CollaborationGroupId group)
  {
    HashSet<ComponentId> seen = [];
    foreach (ComponentId id in ids)
    {
      if (!seen.Add(id))
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.InvalidReadWrite,
            $"Component '{id}' is repeated in collaboration group '{group}'.");
      }

      if (!components.TryGet(id, out ComponentDescriptor? descriptor) || descriptor.IsTombstone)
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.UnknownComponent,
            $"Collaboration group '{group}' references unknown or tombstoned component '{id}'.");
      }
    }
  }

  private static void ValidateNodeComponents(
      ComponentCatalog components,
      HashSet<ComponentId> groupComponents,
      CollaborationGroupId group,
      NodeId node,
      params IReadOnlyList<ComponentId>[] maps)
  {
    foreach (IReadOnlyList<ComponentId> map in maps)
    {
      HashSet<ComponentId> seen = [];
      foreach (ComponentId id in map)
      {
        if (!seen.Add(id) || !groupComponents.Contains(id))
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.InvalidReadWrite,
              $"Node '{node}' in group '{group}' references a component outside its component set "
              + "or repeats a component.");
        }

        ComponentDescriptor descriptor = components.GetRequired(id);
        if (descriptor.IsTombstone)
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.UnknownComponent,
              $"Node '{node}' in group '{group}' references tombstoned component '{id}'.");
        }
      }
    }

    IReadOnlyList<ComponentId> runtimeReads = maps[2];
    IReadOnlyList<ComponentId> runtimeWrites = maps[3];
    foreach (ComponentId id in runtimeReads)
    {
      if (!components.GetRequired(id).CanRuntimeRead)
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.RuntimeAccessConflict,
            $"Node '{node}' declares RuntimeRead for component '{id}', but its catalog descriptor "
            + "does not allow runtime reads.");
      }
    }

    foreach (ComponentId id in runtimeWrites)
    {
      if (!components.GetRequired(id).CanRuntimeWrite)
      {
        throw new CollaborationGraphException(
            CollaborationGraphFailureKind.RuntimeAccessConflict,
            $"Node '{node}' declares RuntimeWrite for component '{id}', but its catalog descriptor "
            + "does not allow runtime writes.");
      }
    }
  }

  private static void ValidateOwners(ComponentCatalog components, IEnumerable<StaticDagNode> nodes)
  {
    Dictionary<ComponentId, ComponentOwner> owners = [];
    foreach (StaticDagNode node in nodes)
    {
      foreach (ComponentId component in node.ProducedWrites.Concat(node.RuntimeWrites))
      {
        ComponentOwner owner = components.GetRequired(component).Owner;
        if (owners.TryGetValue(component, out ComponentOwner existing) && existing != owner)
        {
          throw new CollaborationGraphException(
              CollaborationGraphFailureKind.OwnerConflict,
              $"Component '{component}' has owners '{existing}' and '{owner}'.");
        }

        owners[component] = owner;
      }
    }
  }

  private static IReadOnlyList<ComponentId> MapFor(
      IReadOnlyDictionary<NodeId, IReadOnlyList<ComponentId>> map,
      NodeId node)
  {
    return map.TryGetValue(node, out IReadOnlyList<ComponentId>? value)
        ? value
        : Array.Empty<ComponentId>();
  }

  internal static GraphHash ComputeHash(
      ComponentCatalog components,
      IEnumerable<CollaborationGroupManifest> groups,
      IEnumerable<ComponentId> componentIds,
      IEnumerable<StaticDagNode> nodes,
      IEnumerable<DagEdge<NodeId>> edges)
  {
    StringBuilder canonical = new();
    foreach (ComponentId id in componentIds.OrderBy(static item => item.Value))
    {
      ComponentDescriptor descriptor = components.GetRequired(id);
      canonical.Append("C|").Append(id.Value).Append('|')
          .Append(descriptor.Name).Append('|').Append(descriptor.SchemaVersion).Append('|')
          .Append(descriptor.RuntimeType.AssemblyQualifiedName).Append('|')
          .Append(descriptor.Storage).Append('|').Append(descriptor.Owner).Append('|')
          .Append(descriptor.RuntimeAccess).Append('\n');
    }

    foreach (CollaborationGroupManifest group in groups.OrderBy(static item => item.Id.Value,
                 StringComparer.Ordinal))
    {
      canonical.Append("G|").Append(group.Id).Append('|').Append(group.Version).Append('|')
          .Append(string.Join(',', group.Components.OrderBy(static item => item.Value))).Append('|')
          .Append(string.Join(',', group.Nodes.OrderBy(static item => item.Value,
              StringComparer.Ordinal))).Append('|')
          .Append(string.Join(',', group.Dependencies.OrderBy(static item => item.Value,
              StringComparer.Ordinal))).Append('\n');
    }

    foreach (StaticDagNode node in nodes.OrderBy(static item => item.Id.Value, StringComparer.Ordinal))
    {
      canonical.Append("N|").Append(node.Id).Append('|').Append(node.GroupId).Append('|')
          .Append(string.Join(',', node.FreshReads.OrderBy(static item => item.Value))).Append('|')
          .Append(string.Join(',', node.ProducedWrites.OrderBy(static item => item.Value))).Append('|')
          .Append(string.Join(',', node.RuntimeReads.OrderBy(static item => item.Value))).Append('|')
          .Append(string.Join(',', node.RuntimeWrites.OrderBy(static item => item.Value))).Append('\n');
    }

    foreach (DagEdge<NodeId> edge in edges.OrderBy(static item => item.From.Value, StringComparer.Ordinal)
                 .ThenBy(static item => item.To.Value, StringComparer.Ordinal))
    {
      canonical.Append("E|").Append(edge.From).Append('|').Append(edge.To).Append('\n');
    }

    return new GraphHash(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))));
  }

  internal static PlanVersion VersionFromHash(GraphHash hash)
  {
    byte[] bytes = Convert.FromHexString(hash.Value);
    long value = BitConverter.ToInt64(bytes, 0) & long.MaxValue;
    return new PlanVersion(value == 0 ? 1 : value);
  }

  private static void ValidateAcyclic(IReadOnlyList<NodeId> nodes, IReadOnlyList<DagEdge<NodeId>> edges)
  {
    DagSchedule<NodeId> schedule = DagCompiler.Compile(
        nodes.Select(static node => new DagNode<NodeId>(node, Array.Empty<Type>(), Array.Empty<Type>()))
            .ToArray(),
        edges);
    if (schedule.HasErrors)
    {
      DagDiagnostic? cycle = schedule.Diagnostics.FirstOrDefault(static item =>
          item.Code == DagDiagnosticCode.Cycle);
      if (cycle is not null)
      {
        throw new CollaborationGraphException(CollaborationGraphFailureKind.Cycle, cycle.Message);
      }
    }
  }
}

