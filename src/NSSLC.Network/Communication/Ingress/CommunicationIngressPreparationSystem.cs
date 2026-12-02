using System.Collections.Generic;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;
using Terraria.Unshared.Session;

namespace Terraria.Network;

/// <summary>Consumes transport ingress and records session structure changes for Commit.</summary>
/// <remarks>
/// 准备节点不调用任何玩法适配器：它把本轮入站事件按全局序号排成有序候选，并把开通、关闭这类
/// 结构事实录进命令缓冲。真正的 `Evaluate → Accept` 由会话节点按候选顺序驱动。
/// <para>
/// 截止上界在入站队列的锁内取一次：窗口开始后新到的包属于下一轮，否则同一 tick 的处理量
/// 随网络抖动变化，"T 内可见"也就无法判定。
/// </para>
/// </remarks>
public sealed class CommunicationIngressPreparationSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  /// <summary>Upper bound on candidates taken per tick; the ordered tail stays for the next tick.</summary>
  public const int DefaultMaximumCandidatesPerTick = 256;

  private sealed class PendingSession
  {
    public required ArchEntity Entity { get; init; }
    public required CommunicationSessionComponent Session { get; init; }
    public required CommunicationInboundMessageBufferComponent Inbound { get; init; }
    public required CommunicationOutboundMessageBufferComponent Outbound { get; init; }
    public EntityRuntimeHandle? Player { get; set; }
    public bool Closing { get; set; }
  }

  private readonly CommunicationSessionIngress _ingress;
  private readonly ICommunicationSessionPlayerLifecycle? _playerLifecycle;
  private readonly int _maximumCandidatesPerTick;
  private readonly Dictionary<SessionEpoch, ArchEntity> _sessions = [];
  private readonly Dictionary<SessionEpoch, PendingSession> _pendingSessions = [];
  private readonly HashSet<SessionEpoch> _closedEpochs = [];
  private readonly List<SessionEpoch> _pendingClose = [];
  private CommunicationIngressCandidateBufferComponent? _candidates;

  public CommunicationIngressPreparationSystem(
      ArchWorld world,
      CommunicationSessionIngress ingress,
      ICommunicationSessionPlayerLifecycle? playerLifecycle = null,
      int maximumCandidatesPerTick = DefaultMaximumCandidatesPerTick)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCandidatesPerTick);
    _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
    _playerLifecycle = playerLifecycle;
    _maximumCandidatesPerTick = maximumCandidatesPerTick;
    // 候选缓冲是入站适配器自己的状态，不是领域队列：它在组合期保证存在，
    // 免得每个宿主都要记住创建它，而漏建的表现是一 tick 内所有包静默消失。
    _candidates = CommunicationIngressCandidateBuffer.Ensure(World);
  }

  public int ActiveSessionCount => _sessions.Count;
  public int PendingSessionCount => _pendingSessions.Count;
  public int PendingCloseCount => _pendingClose.Count;
  public long DiscardedEventCount { get; private set; }

  /// <summary>The candidate buffer this preparation fills and the session node consumes.</summary>
  public CommunicationIngressCandidateBufferComponent Candidates =>
      _candidates ??= CommunicationIngressCandidateBuffer.Ensure(World);

  public override void Update(in EcsServerTickContext context)
  {
    EcsServerCommandBuffer commands = context.CommandBuffer;
    CommunicationIngressCandidateBufferComponent candidates = Candidates;
    candidates.Begin(_ingress.CutoffIngressSequence());
    int taken = 0;
    while (taken < _maximumCandidatesPerTick &&
        _ingress.TryDequeue(out CommunicationIngressEvent? ingressEvent))
    {
      if (ingressEvent is null)
      {
        continue;
      }

      switch (ingressEvent.Kind)
      {
        case CommunicationIngressEventKind.Open:
          HandleOpen(ingressEvent.Epoch, commands);
          break;
        case CommunicationIngressEventKind.Packet:
          candidates.Add(new CommunicationIngressCandidate(ingressEvent, context.Tick));
          taken++;
          break;
        case CommunicationIngressEventKind.Close:
          HandleClose(ingressEvent.Epoch);
          break;
        default:
          DiscardedEventCount++;
          break;
      }
    }
  }

  /// <summary>
  /// Resolves the session an event belongs to, preferring the not-yet-published one because its
  /// entity only becomes visible after the structural barrier.
  /// </summary>
  public bool TryGetSession(
      SessionEpoch epoch,
      out CommunicationSessionComponent? session,
      out CommunicationInboundMessageBufferComponent? buffer,
      out CommunicationOutboundMessageBufferComponent? outbound)
  {
    session = null;
    buffer = null;
    outbound = null;
    if (_pendingSessions.TryGetValue(epoch, out PendingSession? pending))
    {
      session = pending.Session;
      buffer = pending.Inbound;
      outbound = pending.Outbound;
      return true;
    }

    if (!_sessions.TryGetValue(epoch, out ArchEntity entity) ||
        !World.IsAlive(entity) ||
        !World.TryGet(entity, out session) ||
        !World.TryGet(entity, out buffer) ||
        !World.TryGet(entity, out outbound) ||
        session is null ||
        buffer is null ||
        outbound is null)
    {
      session = null;
      buffer = null;
      outbound = null;
      return false;
    }

    return true;
  }

  public void CommitPendingClosures(EcsServerCommandBuffer commands)
  {
    ArgumentNullException.ThrowIfNull(commands);
    foreach (SessionEpoch epoch in _pendingClose.ToArray())
    {
      if (_pendingSessions.Remove(epoch, out PendingSession? pending))
      {
        DestroyPendingSession(epoch, pending, commands);
        _closedEpochs.Add(epoch);
        continue;
      }

      if (!_sessions.Remove(epoch, out ArchEntity entity))
      {
        continue;
      }

      if (World.IsAlive(entity) &&
          World.TryGet(entity, out CommunicationSessionComponent? session) &&
          session?.Player is EntityRuntimeHandle player)
      {
        try
        {
          _playerLifecycle?.DestroyPlayer(epoch, player, commands);
        }
        finally
        {
          session.UnbindPlayer(player);
        }
      }

      if (World.IsAlive(entity))
      {
        commands.Destroy(entity);
      }
      _closedEpochs.Add(epoch);
    }

    _pendingClose.Clear();
  }

  public void CloseAllSessions(EcsServerCommandBuffer commands)
  {
    ArgumentNullException.ThrowIfNull(commands);
    foreach (SessionEpoch epoch in _pendingSessions.Keys.ToArray())
    {
      HandleClose(epoch);
    }

    foreach (SessionEpoch epoch in _sessions.Keys.ToArray())
    {
      HandleClose(epoch);
    }

    CommitPendingClosures(commands);
  }

  private void HandleOpen(SessionEpoch epoch, EcsServerCommandBuffer commands)
  {
    if (!epoch.IsValid || _sessions.ContainsKey(epoch) ||
        _pendingSessions.ContainsKey(epoch) || _closedEpochs.Contains(epoch))
    {
      DiscardedEventCount++;
      return;
    }

    CommunicationSessionComponent session = new(epoch);
    CommunicationInboundMessageBufferComponent inbound = new();
    CommunicationOutboundMessageBufferComponent outbound = new();
    ArchEntity entity = commands.Create(
        (ComponentType)typeof(CommunicationSessionComponent),
        (ComponentType)typeof(CommunicationInboundMessageBufferComponent),
        (ComponentType)typeof(CommunicationOutboundMessageBufferComponent));
    commands.Set(entity, session);
    commands.Set(entity, inbound);
    commands.Set(entity, outbound);

    PendingSession pending = new()
    {
      Entity = entity,
      Session = session,
      Inbound = inbound,
      Outbound = outbound
    };
    _pendingSessions.Add(epoch, pending);

    try
    {
      if (_playerLifecycle is not null)
      {
        pending.Player = _playerLifecycle.CreatePlayer(epoch, commands);
        if (!session.BindPlayer(pending.Player.Value))
        {
          throw new InvalidOperationException("The deferred player could not be bound to its session.");
        }
        commands.Set(entity, session);
      }

      commands.RegisterAfterPlayback(_ =>
      {
        if (pending.Closing || !_pendingSessions.Remove(epoch))
        {
          return;
        }

        _sessions[epoch] = commands.Resolve(pending.Entity);
      });
      commands.RegisterOnDiscard(() =>
      {
        _pendingSessions.Remove(epoch);
        _closedEpochs.Add(epoch);
      });
    }
    catch
    {
      _pendingSessions.Remove(epoch);
      if (!commands.WasDestroyed(entity))
      {
        commands.Destroy(entity);
      }
      throw;
    }
  }

  private void HandleClose(SessionEpoch epoch)
  {
    if (_pendingSessions.TryGetValue(epoch, out PendingSession? pending))
    {
      if (!pending.Closing)
      {
        pending.Closing = true;
        pending.Session.TryAdvance(CommunicationSessionStage.Closing);
        pending.Session.TryAdvance(CommunicationSessionStage.Closed);
        _pendingClose.Add(epoch);
      }
      return;
    }

    if (!_sessions.TryGetValue(epoch, out ArchEntity entity) ||
        !World.IsAlive(entity) ||
        !World.TryGet(entity, out CommunicationSessionComponent? session) ||
        session is null)
    {
      _closedEpochs.Add(epoch);
      DiscardedEventCount++;
      return;
    }

    if (_pendingClose.Contains(epoch))
    {
      return;
    }

    session.TryAdvance(CommunicationSessionStage.Closing);
    session.TryAdvance(CommunicationSessionStage.Closed);
    _pendingClose.Add(epoch);
  }

  private void DestroyPendingSession(
      SessionEpoch epoch,
      PendingSession pending,
      EcsServerCommandBuffer commands)
  {
    if (pending.Player is EntityRuntimeHandle player)
    {
      _playerLifecycle?.DestroyPlayer(epoch, player, commands);
      pending.Session.UnbindPlayer(player);
    }

    if (!commands.WasDestroyed(pending.Entity))
    {
      commands.Destroy(pending.Entity);
    }
  }
}
