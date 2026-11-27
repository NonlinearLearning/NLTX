using System;
using System.Collections.Generic;
using System.Linq;

namespace Terraria.Scheduling;

/// <summary>Stable description of one component semantic and its runtime storage.</summary>
public sealed record ComponentDescriptor
{
  public ComponentDescriptor(
      ComponentId id,
      Type runtimeType,
      string name,
      int schemaVersion,
      ComponentStorageKind storage,
      ComponentOwner owner,
      bool isTombstone = false,
      RuntimeAccessCapability runtimeAccess = RuntimeAccessCapability.ReadWrite)
  {
    if (!id.IsValid)
    {
      throw new ArgumentOutOfRangeException(nameof(id));
    }

    ArgumentNullException.ThrowIfNull(runtimeType);
    if (runtimeType.ContainsGenericParameters)
    {
      throw new ArgumentException(
          "A component runtime type cannot contain open generic parameters.", nameof(runtimeType));
    }

    if (string.IsNullOrWhiteSpace(name))
    {
      throw new ArgumentException("A component name must contain text.", nameof(name));
    }

    if (schemaVersion < 1)
    {
      throw new ArgumentOutOfRangeException(nameof(schemaVersion));
    }

    if (!owner.IsValid)
    {
      throw new ArgumentException("A component owner must be valid.", nameof(owner));
    }

    Id = id;
    RuntimeType = runtimeType;
    Name = name.Trim();
    SchemaVersion = schemaVersion;
    Storage = storage;
    Owner = owner;
    IsTombstone = isTombstone;
    RuntimeAccess = isTombstone ? RuntimeAccessCapability.None : runtimeAccess;
  }

  public ComponentId Id { get; }

  public Type RuntimeType { get; }

  public string Name { get; }

  public int SchemaVersion { get; }

  public ComponentStorageKind Storage { get; }

  public ComponentOwner Owner { get; }

  public bool IsTombstone { get; }

  public RuntimeAccessCapability RuntimeAccess { get; }

  public bool CanRuntimeRead => (RuntimeAccess & RuntimeAccessCapability.Read) != 0;

  public bool CanRuntimeWrite => (RuntimeAccess & RuntimeAccessCapability.Write) != 0;
}

/// <summary>
/// Append-only catalog of component identities. Registration is a declaration boundary; it never
/// adds or removes a component from an Arch entity.
/// </summary>
public sealed class ComponentCatalog : IReadOnlyCollection<ComponentDescriptor>
{
  private readonly Dictionary<ComponentId, ComponentDescriptor> _byId = [];
  private readonly Dictionary<string, ComponentId> _byName =
      new(StringComparer.Ordinal);
  private readonly Dictionary<Type, ComponentId> _byRuntimeType = [];
  private int _nextValue;
  private bool _sealed;

  public int Count => _byId.Count;

  public bool IsSealed => _sealed;

  public IEnumerable<ComponentDescriptor> Descriptors => _byId.Values;

  /// <summary>Prevents further registration while the static graph is being compiled.</summary>
  public void Seal() => _sealed = true;

  /// <summary>Registers a descriptor with its explicit, stable id.</summary>
  public ComponentDescriptor Register(ComponentDescriptor descriptor)
  {
    ArgumentNullException.ThrowIfNull(descriptor);
    EnsureMutable();
    if (!_byId.TryAdd(descriptor.Id, descriptor))
    {
      throw new ArgumentException(
          $"Component id '{descriptor.Id}' is already registered.", nameof(descriptor));
    }

    if (!_byName.TryAdd(descriptor.Name, descriptor.Id))
    {
      _byId.Remove(descriptor.Id);
      throw new ArgumentException(
          $"Component name '{descriptor.Name}' is already registered.", nameof(descriptor));
    }

    if (!descriptor.IsTombstone && !_byRuntimeType.TryAdd(descriptor.RuntimeType, descriptor.Id))
    {
      _byName.Remove(descriptor.Name);
      _byId.Remove(descriptor.Id);
      throw new ArgumentException(
          $"Runtime type '{descriptor.RuntimeType}' is already registered.", nameof(descriptor));
    }

    if (descriptor.Id.Value >= _nextValue)
    {
      _nextValue = checked(descriptor.Id.Value + 1);
    }

    return descriptor;
  }

  /// <summary>Registers a descriptor using a caller-supplied semantic name and runtime type.</summary>
  public ComponentDescriptor Register(
      ComponentId id,
      Type runtimeType,
      string name,
      int schemaVersion,
      ComponentStorageKind storage,
      ComponentOwner owner,
      RuntimeAccessCapability runtimeAccess = RuntimeAccessCapability.ReadWrite)
  {
    return Register(new ComponentDescriptor(
        id,
        runtimeType,
        name,
        schemaVersion,
        storage,
        owner,
        isTombstone: false,
        runtimeAccess));
  }

  public ComponentDescriptor Register<T>(
      ComponentId id,
      string name,
      int schemaVersion,
      ComponentStorageKind storage,
      ComponentOwner owner,
      RuntimeAccessCapability runtimeAccess = RuntimeAccessCapability.ReadWrite)
  {
    return Register(
        id,
        typeof(T),
        name,
        schemaVersion,
        storage,
        owner,
        runtimeAccess);
  }

  /// <summary>
  /// Allocates the next append-only identity. The allocation sequence belongs to this catalog and
  /// never reuses a removed or tombstoned value.
  /// </summary>
  public ComponentDescriptor Allocate(
      Type runtimeType,
      string name,
      int schemaVersion,
      ComponentStorageKind storage,
      ComponentOwner owner,
      RuntimeAccessCapability runtimeAccess = RuntimeAccessCapability.ReadWrite)
  {
    EnsureMutable();
    ComponentId id = new(_nextValue);
    return Register(id, runtimeType, name, schemaVersion, storage, owner, runtimeAccess);
  }

  public ComponentDescriptor Allocate<T>(
      string name,
      int schemaVersion,
      ComponentStorageKind storage,
      ComponentOwner owner,
      RuntimeAccessCapability runtimeAccess = RuntimeAccessCapability.ReadWrite)
  {
    return Allocate(typeof(T), name, schemaVersion, storage, owner, runtimeAccess);
  }

  /// <summary>Marks an existing component identity as deleted while retaining its history.</summary>
  public ComponentDescriptor Tombstone(ComponentId id)
  {
    EnsureMutable();
    ComponentDescriptor current = GetRequired(id);
    if (current.IsTombstone)
    {
      return current;
    }

    _byId[id] = new ComponentDescriptor(
        current.Id,
        current.RuntimeType,
        current.Name,
        current.SchemaVersion,
        current.Storage,
        current.Owner,
        isTombstone: true,
        RuntimeAccessCapability.None);
    _byRuntimeType.Remove(current.RuntimeType);
    return _byId[id];
  }

  public bool TryGet(ComponentId id, out ComponentDescriptor descriptor)
      => _byId.TryGetValue(id, out descriptor!);

  public ComponentDescriptor GetRequired(ComponentId id)
  {
    return _byId.TryGetValue(id, out ComponentDescriptor? descriptor)
        ? descriptor
        : throw new KeyNotFoundException($"Unknown component id '{id}'.");
  }

  public bool TryGetByName(string name, out ComponentDescriptor descriptor)
  {
    if (name is not null && _byName.TryGetValue(name, out ComponentId id))
    {
      descriptor = _byId[id];
      return true;
    }

    descriptor = null!;
    return false;
  }

  public bool TryGetByRuntimeType(Type runtimeType, out ComponentDescriptor descriptor)
  {
    if (runtimeType is not null && _byRuntimeType.TryGetValue(runtimeType, out ComponentId id))
    {
      descriptor = _byId[id];
      return true;
    }

    descriptor = null!;
    return false;
  }

  public IEnumerator<ComponentDescriptor> GetEnumerator() => _byId.Values.GetEnumerator();

  System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

  private void EnsureMutable()
  {
    if (_sealed)
    {
      throw new InvalidOperationException("The component catalog is sealed.");
    }
  }
}

