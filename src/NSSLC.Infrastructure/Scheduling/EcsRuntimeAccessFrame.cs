using System;
using System.Collections.Generic;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;

namespace Terraria.Scheduling;

/// <summary>Runtime read/write declaration bound to one node in one dynamic plan.</summary>
public sealed record RuntimeAccessDeclaration
{
  public RuntimeAccessDeclaration(
      NodeId nodeId,
      CollaborationGroupId groupId,
      IReadOnlyCollection<ComponentId> runtimeReads,
      IReadOnlyCollection<ComponentId> runtimeWrites)
  {
    NodeId = nodeId;
    GroupId = groupId;
    RuntimeReads = Copy(runtimeReads, nameof(runtimeReads));
    RuntimeWrites = Copy(runtimeWrites, nameof(runtimeWrites));
  }

  public NodeId NodeId { get; }

  public CollaborationGroupId GroupId { get; }

  public IReadOnlySet<ComponentId> RuntimeReads { get; }

  public IReadOnlySet<ComponentId> RuntimeWrites { get; }

  private static IReadOnlySet<ComponentId> Copy(
      IReadOnlyCollection<ComponentId> values,
      string parameterName)
  {
    ArgumentNullException.ThrowIfNull(values);
    HashSet<ComponentId> copy = [];
    foreach (ComponentId value in values)
    {
      copy.Add(value);
    }

    return copy;
  }
}

/// <summary>Stable diagnostic for a runtime access contract violation.</summary>
public sealed class EcsRuntimeAccessException : InvalidOperationException
{
  public EcsRuntimeAccessException(
      string operation,
      NodeId nodeId,
      CollaborationGroupId groupId,
      ComponentId componentId,
      ArchEntity entity,
      long tick,
      PlanVersion planVersion,
      string message)
      : base(message)
  {
    Operation = operation;
    NodeId = nodeId;
    GroupId = groupId;
    ComponentId = componentId;
    Entity = entity;
    Tick = tick;
    PlanVersion = planVersion;
  }

  public string Operation { get; }

  public NodeId NodeId { get; }

  public CollaborationGroupId GroupId { get; }

  public ComponentId ComponentId { get; }

  public ArchEntity Entity { get; }

  public long Tick { get; }

  public PlanVersion PlanVersion { get; }
}

/// <summary>
/// Typed runtime component port for one active node. A frame is single-tick and invalidatable;
/// callers cannot carry it across a plan or tick boundary.
/// </summary>
public sealed class EcsRuntimeAccessFrame : IEcsRuntimeAccess, IDisposable
{
  private readonly ComponentCatalog _catalog;
  private readonly IDictionary<ComponentId, object> _ownerStates;
  private bool _valid = true;

  public EcsRuntimeAccessFrame(
      ArchWorld world,
      ComponentCatalog catalog,
      long tick,
      PlanVersion planVersion,
      GraphHash graphHash,
      NodeId nodeId,
      CollaborationGroupId groupId,
      IReadOnlyCollection<ComponentId> runtimeReads,
      IReadOnlyCollection<ComponentId> runtimeWrites,
      IDictionary<ComponentId, object>? ownerStates = null)
  {
    World = world ?? throw new ArgumentNullException(nameof(world));
    _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    if (tick < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(tick));
    }

    if (!planVersion.IsValid)
    {
      throw new ArgumentOutOfRangeException(nameof(planVersion));
    }

    if (!graphHash.IsValid)
    {
      throw new ArgumentException("The graph hash must be valid.", nameof(graphHash));
    }

    Declaration = new RuntimeAccessDeclaration(nodeId, groupId, runtimeReads, runtimeWrites);
    _ownerStates = ownerStates ?? new Dictionary<ComponentId, object>();
    Tick = tick;
    PlanVersion = planVersion;
    GraphHash = graphHash;
  }

  public ArchWorld World { get; }

  public long Tick { get; }

  public PlanVersion PlanVersion { get; }

  public GraphHash GraphHash { get; }

  public NodeId NodeId => Declaration.NodeId;

  public CollaborationGroupId GroupId => Declaration.GroupId;

  public RuntimeAccessDeclaration Declaration { get; }

  public bool IsValid => _valid;

  public static EcsRuntimeAccessFrame Create(
      ArchWorld world,
      ComponentCatalog catalog,
      DynamicPlan plan,
      long tick,
      NodeId nodeId)
  {
    ArgumentNullException.ThrowIfNull(plan);
    StaticDagNode node = plan.GetNode(nodeId);
    return new EcsRuntimeAccessFrame(
        world,
        catalog,
        tick,
        plan.PlanVersion,
        plan.GraphHash,
        node.Id,
        node.GroupId,
        node.RuntimeReads,
        node.RuntimeWrites);
  }

  /// <summary>Creates another node lease over the same plan identity and tick.</summary>
  public EcsRuntimeAccessFrame For(NodeId nodeId, CollaborationGroupId groupId,
      IReadOnlyCollection<ComponentId> runtimeReads,
      IReadOnlyCollection<ComponentId> runtimeWrites)
  {
    EnsureValid("For");
    return new EcsRuntimeAccessFrame(
        World,
        _catalog,
        Tick,
        PlanVersion,
        GraphHash,
        nodeId,
        groupId,
        runtimeReads,
        runtimeWrites,
        _ownerStates);
  }

  /// <summary>
  /// Gets owner-local mutable state shared by leases for the same component during one tick.
  /// The state is discarded with the frame and cannot cross a tick boundary.
  /// </summary>
  public TState GetOrCreateOwnerState<TState>(ComponentId componentId, Func<TState> factory)
      where TState : class
  {
    EnsureValid("GetOrCreateOwnerState");
    ArgumentNullException.ThrowIfNull(factory);
    if (_ownerStates.TryGetValue(componentId, out object? existing))
    {
      if (existing is TState state)
      {
        return state;
      }

      throw new InvalidOperationException(
          $"Component owner state '{componentId}' is already registered as '{existing.GetType()}'.");
    }

    TState created = factory();
    _ownerStates.Add(componentId, created);
    return created;
  }

  public T Read<T>(ArchEntity entity) where T : unmanaged
  {
    ComponentId id = ValidateOperation<T>(entity, "Read", write: false);
    if (!World.Has<T>(entity))
    {
      throw CreateException(
          "Read",
          id,
          entity,
          $"Entity '{entity}' does not have component '{id}'.");
    }

    return World.Get<T>(entity);
  }

  public bool TryRead<T>(ArchEntity entity, out T value) where T : unmanaged
  {
    ComponentId id = ValidateOperation<T>(entity, "TryRead", write: false);
    if (!World.Has<T>(entity))
    {
      value = default!;
      return false;
    }

    value = World.Get<T>(entity);
    _ = id;
    return true;
  }

  public void Write<T>(ArchEntity entity, in T value) where T : unmanaged
  {
    ComponentId id = ValidateOperation<T>(entity, "Write", write: true);
    if (!World.Has<T>(entity))
    {
      throw CreateException(
          "Write",
          id,
          entity,
          $"Entity '{entity}' does not have component '{id}'; runtime access cannot change structure.");
    }

    World.Get<T>(entity) = value;
  }

  /// <summary>Invalidates this lease at a tick or dynamic-plan boundary.</summary>
  public void Invalidate() => _valid = false;

  public void Dispose() => Invalidate();

  private ComponentId ValidateOperation<T>(ArchEntity entity, string operation, bool write)
  {
    EnsureValid(operation);
    ComponentId id = ResolveComponent<T>(operation, entity);
    IReadOnlySet<ComponentId> declared = write
        ? Declaration.RuntimeWrites
        : Declaration.RuntimeReads;
    if (!declared.Contains(id))
    {
      throw CreateException(
          operation,
          id,
          entity,
          $"Node '{NodeId}' in group '{GroupId}' has no Runtime{(write ? "Write" : "Read")} "
          + $"declaration for component '{id}'.");
    }

    ComponentDescriptor descriptor = _catalog.GetRequired(id);
    if ((write && !descriptor.CanRuntimeWrite) || (!write && !descriptor.CanRuntimeRead))
    {
      throw CreateException(
          operation,
          id,
          entity,
          $"Component '{id}' does not allow runtime {(write ? "writes" : "reads")}.");
    }

    if (entity == ArchEntity.Null || !World.IsAlive(entity))
    {
      throw CreateException(operation, id, entity, $"Entity '{entity}' is not alive in the bound world.");
    }

    return id;
  }

  private ComponentId ResolveComponent<T>(string operation, ArchEntity entity)
  {
    if (!_catalog.TryGetByRuntimeType(typeof(T), out ComponentDescriptor? descriptor) ||
        descriptor.IsTombstone)
    {
      throw new EcsRuntimeAccessException(
          operation,
          NodeId,
          GroupId,
          default,
          entity,
          Tick,
          PlanVersion,
          $"Runtime type '{typeof(T)}' is not registered in the component catalog "
          + $"for node '{NodeId}' and group '{GroupId}'.");
    }

    return descriptor.Id;
  }

  private EcsRuntimeAccessException CreateException(
      string operation,
      ComponentId componentId,
      ArchEntity entity,
      string detail)
  {
    return new EcsRuntimeAccessException(
        operation,
        NodeId,
        GroupId,
        componentId,
        entity,
        Tick,
        PlanVersion,
        $"Scheduling runtime access violation: {detail} (node={NodeId}, group={GroupId}, "
        + $"component={componentId}, entity={entity}, tick={Tick}, plan={PlanVersion}).");
  }

  private void EnsureValid(string operation)
  {
    if (!_valid)
    {
      throw new InvalidOperationException(
          $"Runtime access lease for node '{NodeId}' and plan '{PlanVersion}' is expired "
          + $"during '{operation}'.");
    }
  }
}

/// <summary>Typed value access contract used by scheduling ports.</summary>
public interface IEcsRuntimeAccess
{
  T Read<T>(ArchEntity entity) where T : unmanaged;

  bool TryRead<T>(ArchEntity entity, out T value) where T : unmanaged;

  void Write<T>(ArchEntity entity, in T value) where T : unmanaged;
}

