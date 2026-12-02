using System.Collections.Generic;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Network;

/// <summary>Drives `Evaluate → Accept` over this tick's ordered ingress candidates.</summary>
/// <remarks>
/// 顺序来自准备节点冻结的全局候选表，而不是 ECS 会话查询顺序：同一批里前面那条握手推进的阶段，
/// 后面那条包必须读到。每条消息至多评估一次、按来源序号消费一次。
/// <para>
/// 放行之后立即交给协作层：网关只回答"能不能交"，请求由协作层写进目标域队列，领域节点在
/// 自己的调度位置提交。丢弃的包在这里结束，既不产生请求也不产生出站意图。
/// </para>
/// <para>
/// 没有网关时仍然走同一份候选表，只是把包直接交给包处理器：日程、顺序与来源序号校验不变，
/// 少掉的只有通用准入与协作层分类。这样验证宿主与探针不会绕开候选顺序另走一条老路。
/// </para>
/// </remarks>
public sealed class CommunicationSessionTickSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  /// <summary>Bound on messages one session may hand over per tick; the rest defers to the next tick.</summary>
  public const int DefaultHandoffBudgetPerSession = 64;

  /// <summary>Ticks a message may wait for its session entity to pass the structural barrier.</summary>
  public const int MaximumSessionDeferrals = 2;

  private readonly ICommunicationPacketHandler _handler;
  private readonly ICommunicationIngressGateway? _gateway;
  private readonly IServerCoordinationIngress? _coordination;
  private readonly CommunicationIngressPreparationSystem? _preparation;
  private readonly int _handoffBudgetPerSession;
  private readonly QueryDescription _sessionQuery = new QueryDescription().WithAll<
      CommunicationSessionComponent,
      CommunicationOutboundMessageBufferComponent>();
  private readonly QueryDescription _bufferQuery = new QueryDescription().WithAll<
      CommunicationInboundMessageBufferComponent>();
  private readonly Dictionary<SessionEpochKey, SessionView> _sessionViews = [];

  public CommunicationSessionTickSystem(
      ArchWorld world,
      ICommunicationPacketHandler handler,
      ICommunicationIngressGateway? gateway = null,
      IServerCoordinationIngress? coordination = null,
      CommunicationIngressPreparationSystem? preparation = null,
      int handoffBudgetPerSession = DefaultHandoffBudgetPerSession)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(handoffBudgetPerSession);
    _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    _gateway = gateway;
    _coordination = coordination;
    _preparation = preparation;
    _handoffBudgetPerSession = handoffBudgetPerSession;
  }

  public long AllowedCount { get; private set; }

  public long DroppedCount { get; private set; }

  public long ClosedCount { get; private set; }

  public long HandedOverCount { get; private set; }

  public long DeferredCount { get; private set; }

  public long RejectedCount { get; private set; }

  public long UnknownCount { get; private set; }

  /// <summary>Packets handed straight to the packet handler because no gateway is bound.</summary>
  public long LegacyHandledCount { get; private set; }

  public override void Update(in EcsServerTickContext context)
  {
    long tick = context.Tick;
    CommunicationIngressCandidateBufferComponent? candidates =
        _preparation?.Candidates ?? FindCandidateBuffer();
    if (candidates is null)
    {
      DriveSessionInboundBuffers(tick);
      return;
    }

    _sessionViews.Clear();
    Dictionary<(ulong Epoch, byte MessageId), int> handedOver = [];
    for (int index = 0; index < candidates.Count;)
    {
      CommunicationIngressCandidate candidate = candidates.Candidates[index];
      CommunicationIngressEvent ingressEvent = candidate.Event;
      if (!TryGetSession(
              ingressEvent.Epoch,
              out CommunicationSessionComponent? session,
              out CommunicationOutboundMessageBufferComponent? outbound) ||
          session is null ||
          outbound is null)
      {
        // 新建会话的实体要等结构屏障之后才可查询，所以查不到不等于丢弃：首包最早延到 T+1。
        // 超过延期上限仍然查不到，说明来源已经关闭或从未开通，此时才消费掉它。
        if (candidate.DeferralCount < MaximumSessionDeferrals)
        {
          candidates.Retain(index);
          DeferredCount++;
          continue;
        }

        candidates.TakeAt(index);
        DroppedCount++;
        continue;
      }

      // 来源序号只消费一次：延期回来的同一条消息已经验过序，重验会把它判成重复包。
      if (candidate.DeferralCount == 0 && !session.AcceptInbound(ingressEvent.PacketSequence))
      {
        candidates.TakeAt(index);
        DroppedCount++;
        continue;
      }

      ReadOnlyMemory<byte> frameBytes = ingressEvent.FrameBytes;
      if (ingressEvent.PayloadOffset > frameBytes.Length)
      {
        candidates.TakeAt(index);
        DroppedCount++;
        continue;
      }

      var envelope = new InboundPacketEnvelope(
          ingressEvent.Epoch,
          ingressEvent.PacketSequence,
          ingressEvent.ReceivedAt,
          ingressEvent.MessageId,
          ingressEvent.ModuleId,
          frameBytes,
          session.Stage.ToString(),
          null,
          null,
          null);
      var packet = new InboundCommunicationPacket(
          envelope,
          new InboundPacketFrame(
              ingressEvent.MessageId,
              ingressEvent.ModuleId,
              frameBytes,
              frameBytes[ingressEvent.PayloadOffset..]));

      (ulong Epoch, byte MessageId) budgetKey = (ingressEvent.Epoch.Value, ingressEvent.MessageId);
      handedOver.TryGetValue(budgetKey, out int used);
      if (used >= _handoffBudgetPerSession)
      {
        // 预算耗尽：保留在候选顺序里的原位置，下一轮仍是同一个全局序号。
        candidates.Retain(index);
        DeferredCount++;
        continue;
      }

      handedOver[budgetKey] = used + 1;
      if (_gateway is null || _coordination is null)
      {
        IReadOnlyList<OutboundPacketIntent> intents = _handler.Handle(packet, session, tick);
        ArgumentNullException.ThrowIfNull(intents);
        foreach (OutboundPacketIntent intent in intents)
        {
          outbound.Enqueue(intent);
        }

        LegacyHandledCount++;
        candidates.TakeAt(index);
        continue;
      }

      GatewayFilterResult decision = _gateway.Evaluate(new GatewayFilterInput(
          packet,
          ingressEvent.IngressSequence,
          session.Stage,
          session.Player is not null,
          tick));
      if (decision.Outcome == GatewayFilterOutcome.Dropped)
      {
        candidates.TakeAt(index);
        DroppedCount++;
        continue;
      }

      if (decision.Outcome == GatewayFilterOutcome.Closed)
      {
        candidates.TakeAt(index);
        ClosedCount++;
        continue;
      }

      AllowedCount++;
      ServerCoordinationResult result = _coordination.Accept(new ServerCoordinationInput(
          packet,
          session,
          ingressEvent.IngressSequence,
          new IngressTickAssignment(candidate.IngressTick, tick, candidate.DeferralCount)));
      switch (result.Outcome)
      {
        case ServerCoordinationOutcome.Accepted:
          candidates.TakeAt(index);
          HandedOverCount += result.HandedOverRequestCount;
          foreach (OutboundPacketIntent intent in result.Outbound)
          {
            outbound.Enqueue(intent);
          }

          break;
        case ServerCoordinationOutcome.Deferred:
          candidates.Retain(index);
          DeferredCount++;
          break;
        case ServerCoordinationOutcome.Rejected:
          candidates.TakeAt(index);
          RejectedCount++;
          break;
        case ServerCoordinationOutcome.OutcomeUnknown:
          candidates.TakeAt(index);
          UnknownCount++;
          break;
        default:
          throw new ArgumentOutOfRangeException(nameof(result));
      }
    }
  }

  private readonly struct SessionEpochKey : IEquatable<SessionEpochKey>
  {
    public SessionEpochKey(Terraria.Unshared.Session.SessionEpoch epoch)
    {
      Value = epoch.Value;
    }

    public ulong Value { get; }

    public bool Equals(SessionEpochKey other) => Value == other.Value;

    public override bool Equals(object? obj) => obj is SessionEpochKey other && Equals(other);

    public override int GetHashCode() => Value.GetHashCode();
  }

  private sealed record SessionView(
      CommunicationSessionComponent Session,
      CommunicationInboundMessageBufferComponent Inbound,
      CommunicationOutboundMessageBufferComponent Outbound);

  /// <summary>
  /// Resolves a session, preferring the preparation node because a just-opened session only becomes
  /// queryable after the structural barrier.
  /// </summary>
  private bool TryGetSession(
      Terraria.Unshared.Session.SessionEpoch epoch,
      out CommunicationSessionComponent? session,
      out CommunicationOutboundMessageBufferComponent? outbound)
  {
    session = null;
    outbound = null;
    if (_preparation is not null &&
        _preparation.TryGetSession(epoch, out session, out _, out outbound))
    {
      return true;
    }

    if (_sessionViews.TryGetValue(new SessionEpochKey(epoch), out SessionView? view))
    {
      session = view.Session;
      outbound = view.Outbound;
      return true;
    }

    return TryCollectSessionViews(epoch, out session, out outbound);
  }

  private bool TryCollectSessionViews(
      Terraria.Unshared.Session.SessionEpoch epoch,
      out CommunicationSessionComponent? session,
      out CommunicationOutboundMessageBufferComponent? outbound)
  {
    RefreshSessionViews();
    if (_sessionViews.TryGetValue(new SessionEpochKey(epoch), out SessionView? view))
    {
      session = view.Session;
      outbound = view.Outbound;
      return true;
    }

    session = null;
    outbound = null;
    return false;
  }

  private void RefreshSessionViews()
  {
    World.Query(
        in _sessionQuery,
        (ArchEntity entity,
            ref CommunicationSessionComponent candidate,
            ref CommunicationOutboundMessageBufferComponent candidateOutbound) =>
        {
          if (!World.TryGet(entity, out CommunicationInboundMessageBufferComponent? inbound))
          {
            return;
          }

          _sessionViews[new SessionEpochKey(candidate.Epoch)] =
              new SessionView(candidate, inbound, candidateOutbound);
        });
  }

  private CommunicationIngressCandidateBufferComponent? FindCandidateBuffer()
  {
    return CommunicationIngressCandidateBuffer.TryFind(World, out CommunicationIngressCandidateBufferComponent? found)
        ? found
        : null;
  }

  /// <summary>
  /// Fallback for a host that has neither a preparation node nor a candidate buffer: drain the
  /// per-session inbound buffers this tick, exactly as the pre-gateway boundary did.
  /// </summary>
  private void DriveSessionInboundBuffers(long tick)
  {
    World.Query(
        in _sessionQuery,
        (ArchEntity entity,
            ref CommunicationSessionComponent session,
            ref CommunicationOutboundMessageBufferComponent outbound) =>
        {
          if (!World.TryGet(entity, out CommunicationInboundMessageBufferComponent? inbound))
          {
            return;
          }

          while (inbound.TryDequeue(out InboundCommunicationPacket? packet))
          {
            if (packet is null || packet.Envelope.Epoch != session.Epoch)
            {
              continue;
            }

            IReadOnlyList<OutboundPacketIntent> intents = _handler.Handle(packet, session, tick);
            ArgumentNullException.ThrowIfNull(intents);
            foreach (OutboundPacketIntent intent in intents)
            {
              outbound.Enqueue(intent);
            }

            LegacyHandledCount++;
          }
        });
  }
}
