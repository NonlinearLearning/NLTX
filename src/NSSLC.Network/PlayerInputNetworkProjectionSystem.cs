using System.Buffers.Binary;
using System.Collections.Generic;
using Arch.Core;
using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;
using Terraria.Unshared.Player;

namespace Terraria.Network;

/// <summary>
/// Turns player input commit facts into the authoritative slot echo the client receives.
/// </summary>
/// <remarks>
/// 改造前，包 5 在适配器入队时就用客户端发来的 payload 回显，修订恒为 <c>Initial</c>：
/// 被库存规则拒绝的写入也会得到一份"成功"回显，客户端于是把服务器从未采纳的值显示出来。
/// 现在回显只在提交成功之后生成，载荷来自提交事实里的权威槽值，修订取该事实的来源序号。
/// <para>
/// 目标会话由玩家句柄解析，而不是沿用原包的来源：回显是"你这一格的权威值"，只发给拥有
/// 该玩家的会话。
/// </para>
/// </remarks>
public sealed class PlayerInputNetworkProjectionSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private const int SyncEquipmentPayloadLength = 9;

  private readonly QueryDescription _sessionQuery = new QueryDescription().WithAll<
      CommunicationSessionComponent,
      CommunicationOutboundMessageBufferComponent>();
  private PlayerInputCommitFactQueueComponent? _facts;

  public PlayerInputNetworkProjectionSystem(ArchWorld ecsWorld)
      : base(ecsWorld ?? throw new System.ArgumentNullException(nameof(ecsWorld)))
  {
  }

  /// <summary>Echoes produced by this projection; <c>0</c> when nothing was committed.</summary>
  public long EchoCount { get; private set; }

  private PlayerInputCommitFactQueueComponent Facts =>
      _facts ??= PlayerInputCommitFactQueue.Require(World);

  public override void Update(in EcsServerTickContext context)
  {
    _ = context;
    IReadOnlyList<PlayerInputCommitFact> facts = Facts.Drain();
    if (facts.Count == 0)
    {
      return;
    }

    // 按玩家句柄建表而不是按会话：回显只发给拥有该玩家的会话，
    // 否则同一格的槽值会被广播给其他玩家。
    Dictionary<Terraria.Share.Relationships.EntityRuntimeHandle, Target> targets = [];
    World.Query(
        in _sessionQuery,
        (ref CommunicationSessionComponent session,
            ref CommunicationOutboundMessageBufferComponent outbound) =>
        {
          if (session.Stage == CommunicationSessionStage.Active &&
              session.Player is Terraria.Share.Relationships.EntityRuntimeHandle handle)
          {
            targets[handle] = new Target(session.Epoch, outbound);
          }
        });

    if (targets.Count == 0)
    {
      return;
    }

    for (int index = 0; index < facts.Count; index++)
    {
      PlayerInputCommitFact fact = facts[index];
      if (!fact.Succeeded || fact.Kind != PlayerInputRequestKind.SetInventorySlot)
      {
        // 拒绝不产生回显：客户端保留它自己的预测值，等待下一次权威快照纠正。
        continue;
      }

      if (!targets.TryGetValue(fact.Player, out Target target))
      {
        continue;
      }

      target.Outbound.Enqueue(new OutboundPacketIntent(
          [target.Epoch],
          null,
          GameCommunicationAdapter.SyncEquipmentMessageId,
          EncodeSlot(fact),
          new CommitVersion(
              fact.IngressSequence > 0 ? fact.IngressSequence : CommitVersion.Initial.Value)));
      EchoCount++;
    }
  }

  private sealed record Target(
      Terraria.Unshared.Session.SessionEpoch Epoch,
      CommunicationOutboundMessageBufferComponent Outbound);

  /// <summary>Reference packet 5 layout: slot, stack, prefix, item type, then the client's flags.</summary>
  private static byte[] EncodeSlot(in PlayerInputCommitFact fact)
  {
    byte[] payload = new byte[SyncEquipmentPayloadLength];
    payload[0] = 0; // The player slot is scoped to the receiving session.
    BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(1), checked((short)fact.Slot));
    BinaryPrimitives.WriteInt16LittleEndian(
        payload.AsSpan(3), checked((short)Math.Clamp(fact.Stack, 0, short.MaxValue)));
    payload[5] = fact.Prefix;
    BinaryPrimitives.WriteInt16LittleEndian(
        payload.AsSpan(6), checked((short)Math.Clamp(fact.ItemType, 0, short.MaxValue)));
    payload[8] = 0;
    return payload;
  }
}