using System;

namespace Terraria.Scheduling;

/// <summary>Stable, process-local identity of one component semantic.</summary>
/// <remarks>
/// The value is supplied by the component catalog. It is deliberately separate from Arch's
/// runtime component handle, an entity id and a system node id. Values are append-only; callers
/// must not recycle a value after registering a tombstone.
/// </remarks>
public readonly record struct ComponentId(int Value) : IComparable<ComponentId>
{
  public bool IsValid => Value >= 0;

  public int CompareTo(ComponentId other) => Value.CompareTo(other.Value);

  public override string ToString() => $"component:{Value}";
}

/// <summary>Stable identity of one scheduling or runtime processing node.</summary>
public readonly record struct NodeId
{
  public NodeId(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException("A node id must contain non-whitespace text.", nameof(value));
    }

    Value = value.Trim();
  }

  public string Value { get; }

  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  public override string ToString() => Value;

  public static implicit operator NodeId(string value) => new(value);
}

/// <summary>Stable identity of one atomic collaboration group.</summary>
public readonly record struct CollaborationGroupId
{
  public CollaborationGroupId(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException(
          "A collaboration group id must contain non-whitespace text.", nameof(value));
    }

    Value = value.Trim();
  }

  public string Value { get; }

  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  public override string ToString() => Value;

  public static implicit operator CollaborationGroupId(string value) => new(value);
}

/// <summary>Identity of a compiled static or dynamic scheduling plan.</summary>
public readonly record struct PlanVersion(long Value) : IComparable<PlanVersion>
{
  public bool IsValid => Value > 0;

  public int CompareTo(PlanVersion other) => Value.CompareTo(other.Value);

  public override string ToString() => $"plan:{Value}";

  public static implicit operator PlanVersion(long value) => new(value);
  public static implicit operator long(PlanVersion version) => version.Value;
}

/// <summary>Deterministic hash of a manifest, static graph or dynamic plan.</summary>
public readonly record struct GraphHash
{
  public GraphHash(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException("A graph hash must contain text.", nameof(value));
    }

    Value = value.Trim();
  }

  public string Value { get; }

  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  public override string ToString() => Value;

  public static implicit operator GraphHash(string value) => new(value);
  public static implicit operator string(GraphHash hash) => hash.Value;
}

/// <summary>Stable owner identity for a component's final writes.</summary>
public readonly record struct ComponentOwner
{
  public ComponentOwner(string value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      throw new ArgumentException("A component owner must contain text.", nameof(value));
    }

    Value = value.Trim();
  }

  public string Value { get; }

  public bool IsValid => !string.IsNullOrWhiteSpace(Value);

  public override string ToString() => Value;

  public static implicit operator ComponentOwner(string value) => new(value);
}

[Flags]
public enum RuntimeAccessCapability : byte
{
  None = 0,
  Read = 1,
  Write = 2,
  ReadWrite = Read | Write,
}

public enum ComponentStorageKind : byte
{
  EntityValue = 0,
  WorldValue = 1,
  RequestValue = 2,
  ResultValue = 3,
}

