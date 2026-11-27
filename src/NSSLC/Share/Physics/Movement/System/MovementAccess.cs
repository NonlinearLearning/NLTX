using System;
using System.Collections.Generic;
using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using Terraria.Scheduling;

namespace Terraria.Share.Movement;

/// <summary>Stable outcome of a MovementAccess write.</summary>
public enum MovementWriteStatus : byte
{
  Applied = 0,
  RejectedByPriority = 1,
  StaleTick = 2,
  InvalidEntity = 3,
  MissingMovementIntent = 4,
}

/// <summary>Result of a MovementAccess write, including the selected value when applied.</summary>
public readonly record struct MovementWriteResult(
    MovementWriteStatus Status,
    MovementIntent? AppliedIntent,
    MovementIntent? CurrentIntent)
{
  public bool IsApplied => Status == MovementWriteStatus.Applied;

  public static MovementWriteResult Applied(MovementIntent intent)
      => new(MovementWriteStatus.Applied, intent, intent);

  public static MovementWriteResult Rejected(MovementWriteStatus status, MovementIntent current)
      => new(status, null, current);

  public static MovementWriteResult Failed(MovementWriteStatus status)
      => new(status, null, null);
}

/// <summary>Movement port exposed by an active runtime access frame.</summary>
public interface IMovementAccess
{
  MovementIntent Read(ArchEntity entity);

  bool TryRead(ArchEntity entity, out MovementIntent intent);

  MovementWriteResult Write(ArchEntity entity, in MovementIntent intent);
}

/// <summary>
/// The sole logical writer for MovementIntent. Producers receive a node-bound port and submit
/// values directly; the owner applies the deterministic arbitration key before writing the value.
/// </summary>
public sealed class MovementAccess : IMovementAccess
{
  private const int InputSourceRank = 10;
  private const int AiSourceRank = 20;
  private const int MountSourceRank = 30;
  private const int ExternalForceSourceRank = 40;
  private const int TeleportSourceRank = 50;

  private readonly EcsRuntimeAccessFrame _frame;
  private readonly ComponentId _movementIntentId;
  private readonly int _stableNodeOrder;
  private readonly MovementArbitrationState _state;

  public MovementAccess(
      EcsRuntimeAccessFrame frame,
      ComponentId movementIntentId,
      int stableNodeOrder,
      MovementArbitrationState? state = null)
  {
    _frame = frame ?? throw new ArgumentNullException(nameof(frame));
    if (!movementIntentId.IsValid)
    {
      throw new ArgumentOutOfRangeException(nameof(movementIntentId));
    }

    if (stableNodeOrder < 0)
    {
      throw new ArgumentOutOfRangeException(nameof(stableNodeOrder));
    }

    _movementIntentId = movementIntentId;
    _stableNodeOrder = stableNodeOrder;
    _state = state ?? _frame.GetOrCreateOwnerState(
        _movementIntentId,
        static () => new MovementArbitrationState());
  }

  /// <summary>Creates another node-bound port sharing this owner's arbitration state.</summary>
  public MovementAccess ForNode(EcsRuntimeAccessFrame frame, int stableNodeOrder)
  {
    return new MovementAccess(frame, _movementIntentId, stableNodeOrder, _state);
  }

  public EcsRuntimeAccessFrame Frame => _frame;

  public MovementIntent Read(ArchEntity entity)
  {
    return _frame.Read<MovementIntent>(entity);
  }

  public bool TryRead(ArchEntity entity, out MovementIntent intent)
  {
    return _frame.TryRead(entity, out intent);
  }

  public MovementWriteResult Write(ArchEntity entity, in MovementIntent intent)
  {
    _state.BeginTick(_frame.Tick);
    if (intent.Tick != _frame.Tick)
    {
      return MovementWriteResult.Failed(MovementWriteStatus.StaleTick);
    }

    if (entity == ArchEntity.Null || !_frame.World.IsAlive(entity))
    {
      return MovementWriteResult.Failed(MovementWriteStatus.InvalidEntity);
    }

    // The frame performs the declaration and catalog checks before any value write.
    if (!_frame.World.Has<MovementIntent>(entity))
    {
      return MovementWriteResult.Failed(MovementWriteStatus.MissingMovementIntent);
    }

    MovementWriteStamp candidate = new(
        intent.Priority,
        SourceRank(intent.Source),
        _stableNodeOrder,
        _state.NextAccessSequence(),
        intent);
    if (_state.TryGet(entity, out MovementWriteStamp current) &&
        Compare(candidate, current) <= 0)
    {
      return MovementWriteResult.Rejected(MovementWriteStatus.RejectedByPriority, current.Intent);
    }

    _frame.Write(entity, in intent);
    _state.Set(entity, candidate);
    return MovementWriteResult.Applied(intent);
  }

  public void ClearTick()
  {
    _state.Clear();
  }

  private static int Compare(in MovementWriteStamp left, in MovementWriteStamp right)
  {
    int comparison = left.Priority.CompareTo(right.Priority);
    if (comparison != 0)
    {
      return comparison;
    }

    comparison = left.SourceRank.CompareTo(right.SourceRank);
    if (comparison != 0)
    {
      return comparison;
    }

    comparison = left.StableNodeOrder.CompareTo(right.StableNodeOrder);
    return comparison != 0
        ? comparison
        : left.AccessSequence.CompareTo(right.AccessSequence);
  }

  private static int SourceRank(MovementIntentSource source)
  {
    return source switch
    {
      MovementIntentSource.Input => InputSourceRank,
      MovementIntentSource.Ai => AiSourceRank,
      MovementIntentSource.Mount => MountSourceRank,
      MovementIntentSource.ExternalForce => ExternalForceSourceRank,
      MovementIntentSource.Teleport => TeleportSourceRank,
      _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown movement source."),
    };
  }

}

/// <summary>Shared per-tick arbitration state used by node-bound Movement ports.</summary>
public sealed class MovementArbitrationState
{
  private readonly Dictionary<ArchEntity, MovementWriteStamp> _stamps = [];
  private long _nextAccessSequence;
  private long _tick = -1;

  internal void BeginTick(long tick)
  {
    if (_tick == tick)
    {
      return;
    }

    if (tick < _tick)
    {
      throw new InvalidOperationException("Movement arbitration cannot move backwards in time.");
    }

    _tick = tick;
    _stamps.Clear();
    _nextAccessSequence = 0;
  }

  internal long NextAccessSequence() => ++_nextAccessSequence;

  internal bool TryGet(ArchEntity entity, out MovementWriteStamp stamp) =>
      _stamps.TryGetValue(entity, out stamp);

  internal void Set(ArchEntity entity, MovementWriteStamp stamp) => _stamps[entity] = stamp;

  internal void Clear()
  {
    _stamps.Clear();
    _nextAccessSequence = 0;
    _tick = -1;
  }
}

internal readonly record struct MovementWriteStamp(
    int Priority,
    int SourceRank,
    int StableNodeOrder,
    long AccessSequence,
    MovementIntent Intent);

