using System;
using System.Collections.Generic;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Unshared.Session;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Unshared.Chat;

/// <summary>
/// Turns chat lines typed by entities into delivered chat facts, ported from Version4's chat
/// pipeline (<c>ChatMessage</c>, <c>ChatCommandProcessor</c> and <c>ChatHelper</c>).
/// </summary>
/// <remarks>
/// Admission is the capability component alone: an entity may speak exactly when it declares
/// <see cref="ChatSenderComponent"/>. The request carries the client's own command id, which is
/// re-expressed as a server line by <see cref="ChatClientCommandRules.ComposeLine"/>; that line is
/// then either broadcast on <see cref="ChatChannel.Say"/> or looked up in the command catalog,
/// gated by the operator bit, and answered privately when it is a request for information.
/// <para>
/// Every drained request lands in exactly one <see cref="ChatDiagnostics"/> bucket, so a line that
/// never reaches the world is explainable without reading logs.
/// </para>
/// </remarks>
public sealed class ChatSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private const string HelpCommandName = "help";
  private const string PlayingCommandName = "playing";
  private const string RollCommandName = "roll";

  private readonly IEntityRuntimeResolver _resolver;
  private readonly ISessionPlayerSource _players;
  private readonly ChatCommandCatalog _commands;
  private readonly ChatStore _store;
  private readonly ChatRateLimiter _rateLimiter;
  private ChatBroadcastQueueComponent? _broadcasts;
  private Counters _counters;

  public ChatSystem(
      ArchWorld ecsWorld,
      IEntityRuntimeResolver resolver,
      ISessionPlayerSource players,
      ChatCommandCatalog commands,
      ChatStore store,
      ChatRateLimiter? rateLimiter = null)
      : base(ecsWorld ?? throw new ArgumentNullException(nameof(ecsWorld)))
  {
    _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    _players = players ?? throw new ArgumentNullException(nameof(players));
    _commands = commands ?? throw new ArgumentNullException(nameof(commands));
    _store = store ?? throw new ArgumentNullException(nameof(store));
    _rateLimiter = rateLimiter ?? new ChatRateLimiter();
  }

  /// <summary>How many lines this system has accepted or refused, by reason.</summary>
  public ChatDiagnostics Diagnostics => new(
      _counters.Accepted,
      _counters.RejectedNoCapability,
      _counters.RejectedStaleSender,
      _counters.RejectedEmptyText,
      _counters.RejectedTextTooLong,
      _counters.RejectedRateLimited,
      _counters.RejectedUnknownCommand,
      _counters.RejectedOperatorRequired,
      _counters.RejectedParty);

  // 在查询之外解析队列实体：Require 内部本身要跑一次查询。
  private ChatBroadcastQueueComponent Broadcasts
    => _broadcasts ??= ChatBroadcastQueue.Require(World);

  public override void Update(in EcsServerTickContext context)
  {
    IReadOnlyList<ChatMessageRequest> requests = ChatMessageRequestQueue.Require(World).Drain();
    if (requests.Count == 0)
    {
      return;
    }

    ChatBroadcastQueueComponent broadcasts = Broadcasts;
    for (int index = 0; index < requests.Count; index++)
    {
      Apply(requests[index], context.Tick, broadcasts);
    }
  }

  private void Apply(
      in ChatMessageRequest request,
      long tick,
      ChatBroadcastQueueComponent broadcasts)
  {
    if (!_resolver.TryResolve(request.Sender, out ArchEntity sender) ||
        sender == ArchEntity.Null || !World.IsAlive(sender))
    {
      _counters.RejectedStaleSender++;
      return;
    }

    if (!World.Has<ChatSenderComponent>(sender))
    {
      _counters.RejectedNoCapability++;
      return;
    }

    ChatSenderComponent speaker = World.Get<ChatSenderComponent>(sender);
    if (!speaker.IsValid)
    {
      _counters.RejectedNoCapability++;
      return;
    }

    // 队伍频道需要队伍状态，尚未建模：明确回绝，而不是把队伍私聊广播成公开行。
    if (request.Command == ChatClientCommand.Party)
    {
      Reply(
          speaker,
          request.Sender,
          "Party chat is not available on this server.",
          tick,
          broadcasts);
      _counters.RejectedParty++;
      return;
    }

    string line = ChatClientCommandRules.ComposeLine(request.Command, request.Text);
    if (!ChatTextRules.TryNormalize(line, out string text, out ChatTextFailure failure))
    {
      if (failure == ChatTextFailure.TooLong)
      {
        Reply(speaker, request.Sender, ChatTextRules.FormatTooLong(), tick, broadcasts);
        _counters.RejectedTextTooLong++;
        return;
      }

      _counters.RejectedEmptyText++;
      return;
    }

    // 速率预算按完整运行时句柄计（含 generation）：槽位复用的新玩家不会继承上一位的窗口。
    if (!_rateLimiter.TryAdmit(request.Sender, tick))
    {
      Reply(
          speaker,
          request.Sender,
          $"You are sending messages too quickly (maximum {ChatRateLimiter.MaximumLinesPerWindow} " +
              $"per {ChatRateLimiter.WindowTicks} ticks).",
          tick,
          broadcasts);
      _counters.RejectedRateLimited++;
      return;
    }

    if (ChatTextRules.TryParseCommand(text, out string name, out string arguments))
    {
      ApplyCommand(speaker, request.Sender, sender.Id, name, arguments, tick, broadcasts);
      return;
    }

    Publish(
        speaker,
        ChatChannel.Say,
        ChatColor.PlayerText,
        text,
        tick,
        broadcasts,
        onlyFor: null);
    _counters.Accepted++;
  }

  private void ApplyCommand(
      in ChatSenderComponent speaker,
      EntityRuntimeHandle senderHandle,
      int senderId,
      string name,
      string arguments,
      long tick,
      ChatBroadcastQueueComponent broadcasts)
  {
    if (!_commands.TryGet(name, out ChatCommand definition))
    {
      Reply(speaker, senderHandle, $"Unknown command: /{name}", tick, broadcasts);
      _counters.RejectedUnknownCommand++;
      return;
    }

    if (definition.RequiresOperator && !speaker.IsOperator)
    {
      Reply(speaker, senderHandle, $"/{name} requires an operator", tick, broadcasts);
      _counters.RejectedOperatorRequired++;
      return;
    }

    switch (name)
    {
      case ChatCommandRules.DefaultCommandName:
        if (arguments.Length == 0)
        {
          Reply(speaker, senderHandle, $"Usage: /{name} <message>", tick, broadcasts);
          _counters.RejectedEmptyText++;
          return;
        }

        Publish(
            speaker,
            ChatChannel.Say,
            ChatColor.PlayerText,
            arguments,
            tick,
            broadcasts,
            onlyFor: null);
        _counters.Accepted++;
        return;
      case HelpCommandName:
        Reply(speaker, senderHandle, ChatCommandRules.FormatHelp(_commands), tick, broadcasts);
        _counters.Accepted++;
        return;
      case PlayingCommandName:
        int online = _players.Snapshot().Length;
        Reply(speaker, senderHandle, ChatCommandRules.FormatPlayerCount(online), tick, broadcasts);
        _counters.Accepted++;
        return;
      case RollCommandName:
        Publish(
            speaker,
            ChatChannel.Announce,
            ChatColor.World,
            $"rolled a {ChatCommandRules.Roll(tick, senderId)}",
            tick,
            broadcasts,
            onlyFor: null);
        _counters.Accepted++;
        return;
      default:
        Reply(
            speaker,
            senderHandle,
            $"Command /{name} is registered but has no server handler.",
            tick,
            broadcasts);
        _counters.Accepted++;
        return;
    }
  }

  private void Reply(
      in ChatSenderComponent speaker,
      EntityRuntimeHandle senderHandle,
      string text,
      long tick,
      ChatBroadcastQueueComponent broadcasts)
    => Publish(
        speaker,
        ChatChannel.Private,
        ChatColor.ServerMessage,
        text,
        tick,
        broadcasts,
        onlyFor: senderHandle);

  private void Publish(
      in ChatSenderComponent speaker,
      ChatChannel channel,
      ChatColor color,
      string text,
      long tick,
      ChatBroadcastQueueComponent broadcasts,
      EntityRuntimeHandle? onlyFor)
  {
    broadcasts.Enqueue(new ChatBroadcast(
        channel,
        speaker.DisplayName,
        text,
        ChatNetTextFrame.ServerAuthorId,
        color,
        onlyFor,
        tick));
    // 私有回复不进入历史：历史是给后来者读的公开行。
    if (onlyFor is null)
    {
      _store.Record(new ChatMessage(
          channel,
          speaker.DisplayName,
          text,
          ChatNetTextFrame.ServerAuthorId,
          tick));
    }
  }

  private struct Counters
  {
    public long Accepted;
    public long RejectedNoCapability;
    public long RejectedStaleSender;
    public long RejectedEmptyText;
    public long RejectedTextTooLong;
    public long RejectedRateLimited;
    public long RejectedUnknownCommand;
    public long RejectedOperatorRequired;
    public long RejectedParty;
  }
}