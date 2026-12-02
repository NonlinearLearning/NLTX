using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Terraria.Network;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Items;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;
using Terraria.Unshared.Chat;
using Terraria.Unshared.Session;

// Chat loopback verification（type: chain + rule + contract）：
//   1. 客户端帧布局按 Terraria.Chat.ChatMessage.Serialize 构造（模块 id + ChatCommandId + Text），
//      服务端解码还原命令名与文本，含 /help 这类"文本为空"的命令帧。
//   2. 坏帧给出稳定的 ChatFrameRejection，不抛出、不进入 Chat 请求队列。
//   3. 阶段闸门与 stale epoch：未 Active 的会话、关闭后的会话发聊天都不进 Chat 域。
//   4. 闭环：客户端帧 -> ingress -> 会话 tick -> GameCommunicationAdapter -> ChatMessageRequest
//      -> ChatSystem -> ChatBroadcast -> ChatNetworkProjectionSystem -> 会话出站缓冲。
//      断言公开行到两个 Active 会话、私有回复只到发起者、投影帧符合参考出站布局。
//   5. 服务端规则：速率限制（窗口内上限、窗口到期恢复）、超长文本私有回绝、Party 私有回绝、
//      历史只记公开行、诊断分类互斥。
int failures = 0;

void Check(string name, bool ok, string detail)
{
  Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} | {detail}");
  if (!ok)
  {
    failures++;
  }
}

// ---- 1. 客户端帧布局 ----
byte[] sayFrame = EncodeClientChatFrame("Say", "hello world");
byte[] expectedSay =
[
  1, 0,
  3, (byte)'S', (byte)'a', (byte)'y',
  11, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', (byte)' ',
  (byte)'w', (byte)'o', (byte)'r', (byte)'l', (byte)'d',
];
Check(
    "client-frame-layout",
    BytesEqual(sayFrame, expectedSay),
    $"bytes={Convert.ToHexString(sayFrame)}");

bool sayDecoded = ChatNetTextFrame.TryDecodeClientMessage(
    sayFrame, out string sayCommand, out string sayText, out ChatFrameRejection sayRejection);
Check(
    "decode-say-frame",
    sayDecoded && sayRejection == ChatFrameRejection.None &&
        sayCommand == "Say" && sayText == "hello world",
    $"command={sayCommand} text={sayText} rejection={sayRejection}");

bool helpDecoded = ChatNetTextFrame.TryDecodeClientMessage(
    EncodeClientChatFrame("Help", string.Empty),
    out string helpCommand,
    out string helpText,
    out ChatFrameRejection helpRejection);
Check(
    "decode-empty-text-command-frame",
    helpDecoded && helpRejection == ChatFrameRejection.None &&
        helpCommand == "Help" && helpText.Length == 0,
    $"command={helpCommand} textLength={helpText.Length} rejection={helpRejection}");

bool utf8Decoded = ChatNetTextFrame.TryDecodeClientMessage(
    EncodeClientChatFrame("Say", "中文聊天")
        .AsSpan()
        .ToArray(),
    out string utf8Command,
    out string utf8Text,
    out _);
Check(
    "decode-utf8-text",
    utf8Decoded && utf8Command == "Say" && utf8Text == "中文聊天",
    $"command={utf8Command} text={utf8Text}");

// ---- 2. 坏帧分类 ----
Check(
    "reject-unsupported-module",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [2, 0, 1, (byte)'x'], out _, out _, out ChatFrameRejection moduleRejection) &&
        moduleRejection == ChatFrameRejection.UnsupportedModule,
    $"rejection={moduleRejection}");

Check(
    "reject-truncated-text",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [1, 0, 3, (byte)'S', (byte)'a', (byte)'y', 10, (byte)'a'],
        out _, out _, out ChatFrameRejection truncatedRejection) &&
        truncatedRejection == ChatFrameRejection.Truncated,
    $"rejection={truncatedRejection}");

Check(
    "reject-short-payload",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [1], out _, out _, out ChatFrameRejection shortRejection) &&
        shortRejection == ChatFrameRejection.Truncated,
    $"rejection={shortRejection}");

Check(
    "reject-trailing-bytes",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [.. EncodeClientChatFrame("Say", "hi"), 0xFF],
        out _, out _, out ChatFrameRejection trailingRejection) &&
        trailingRejection == ChatFrameRejection.TrailingBytes,
    $"rejection={trailingRejection}");

Check(
    "reject-invalid-utf8",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [1, 0, 3, (byte)'S', (byte)'a', (byte)'y', 1, 0xC3],
        out _, out _, out ChatFrameRejection utf8Rejection) &&
        utf8Rejection == ChatFrameRejection.InvalidUtf8,
    $"rejection={utf8Rejection}");

Check(
    "reject-overlong-command-name",
    !ChatNetTextFrame.TryDecodeClientMessage(
        EncodeClientChatFrame(new string('a', ChatTextRules.MaximumCommandNameLength + 1), "hi"),
        out _, out _, out ChatFrameRejection overlongNameRejection) &&
        overlongNameRejection == ChatFrameRejection.CommandNameTooLong,
    $"rejection={overlongNameRejection}");

// ---- 3. 客户端命令名映射 ----
Check(
    "client-command-table-covers-reference-names",
    ChatClientCommandRules.TryResolve("Say", out ChatClientCommand sayId) &&
        sayId == ChatClientCommand.Say &&
        ChatClientCommandRules.TryResolve("party", out ChatClientCommand partyId) &&
        partyId == ChatClientCommand.Party &&
        ChatClientCommandRules.TryResolve("Help", out ChatClientCommand helpId) &&
        helpId == ChatClientCommand.Help &&
        ChatClientCommandRules.TryResolve("Playing", out ChatClientCommand playingId) &&
        playingId == ChatClientCommand.Playing &&
        ChatClientCommandRules.TryResolve("Roll", out ChatClientCommand rollId) &&
        rollId == ChatClientCommand.Roll,
    "Say/Party/Help/Playing/Roll 全部解析");

Check(
    "client-command-compose",
    ChatClientCommandRules.ComposeLine(ChatClientCommand.Say, "hi there") == "hi there" &&
        ChatClientCommandRules.ComposeLine(ChatClientCommand.Help, string.Empty) == "/help" &&
        ChatClientCommandRules.ComposeLine(ChatClientCommand.Playing, string.Empty) == "/playing" &&
        ChatClientCommandRules.ComposeLine(ChatClientCommand.Roll, string.Empty) == "/roll",
    "Say 原样；Help/Playing/Roll 重建为 /name");

// ---- 4. 搭链路 ----
using ArchWorld world = ArchWorld.Create();
_ = world.Create(new ChatMessageRequestQueueComponent());
_ = world.Create(new ChatBroadcastQueueComponent());

EntityRuntimeRegistry registry = new(worldScope: 1);
CombatAttackCatalog attacks = new();
attacks.Seal();
EmptyItemQuery worldItems = new();
GameCommunicationAdapter adapter = new(world, registry, attacks, worldItems);
CommunicationSessionIngress ingress = new();
TestSessionLifecycle lifecycle = new(world, registry);
CommunicationIngressPreparationSystem preparation = new(world, ingress, lifecycle);
CommunicationSessionTickSystem sessionTick = new(
    world, new TerrariaProtocolAdmissionHandler(adapter));
SessionPlayerSource sessionPlayers = new(world, registry);
ChatCommandCatalog commands = new();
commands.Register(new ChatCommand(ChatCommandRules.DefaultCommandName, "say", false));
commands.Register(new ChatCommand("help", "help", false));
commands.Register(new ChatCommand("playing", "players", false));
commands.Register(new ChatCommand("roll", "roll", false));
commands.Seal();
ChatStore store = new();
ChatSystem chat = new(world, registry, sessionPlayers, commands, store);
ChatNetworkProjectionSystem projection = new(world, registry);
ChatBroadcastQueueComponent broadcastQueue = ChatBroadcastQueue.Require(world);

const int Version4HeaderBytes = 3;
long sequence = 0;
SessionEpoch firstEpoch = SessionEpoch.Create(11);
SessionEpoch secondEpoch = SessionEpoch.Create(12);
SessionEpoch zombieEpoch = SessionEpoch.Create(99);
ingress.TryOpen(firstEpoch);
ingress.TryOpen(secondEpoch);

void Ingress_(SessionEpoch epoch, byte messageId, byte[] payload)
{
  long value = ++sequence;
  byte[] frame = EncodeVersion4Frame(messageId, payload);
  CommunicationIngressEnqueueResult result = ingress.TryEnqueuePacket(
      epoch,
      new PacketSequence(value),
      DateTimeOffset.UnixEpoch,
      messageId,
      messageId == ChatNetTextFrame.NetModulesMessageId ? ChatNetTextFrame.TextModuleId : null,
      frame,
      Version4HeaderBytes);
  if (result != CommunicationIngressEnqueueResult.Accepted)
  {
    throw new InvalidOperationException($"The ingress refused a test frame: {result}.");
  }
}

void ChatFrame(SessionEpoch epoch, string commandName, string text)
  => Ingress_(epoch, ChatNetTextFrame.NetModulesMessageId, EncodeClientChatFrame(commandName, text));

// 每个 tick 只跑一次，保证 ingress -> 会话 -> Chat 域 -> 投影 的顺序与生产一致。
// 生产宿主每 tick 新建一个结构缓冲，屏障处播放一次；这里驱动同样的两段顺序。
void Tick(long tickValue)
{
  using EcsServerCommandBuffer commands = new();
  EcsServerTickContext context = new(world, tickValue, 1f / 60f, commands);
  preparation.Update(context);
  sessionTick.Update(context);
  preparation.CommitPendingClosures(commands);
  commands.Playback(world);
}

void Join(SessionEpoch epoch)
{
  Ingress_(epoch, 1, EncodeTerrariaString("Terraria319"));
  Ingress_(epoch, 6, []);
  Ingress_(epoch, 8, new byte[9]);
  Ingress_(epoch, 12, [0]);
}

// 跑完 Chat 域与投影，并返回本轮 Chat 域产出的广播事实（取出后立即按序放回，供投影消费）。
IReadOnlyList<ChatBroadcast> RunChat(long tickValue)
{
  EcsServerTickContext context = new(world, tickValue, 1f / 60f);
  chat.Update(context);
  IReadOnlyList<ChatBroadcast> broadcasts = broadcastQueue.Drain();
  for (int index = 0; index < broadcasts.Count; index++)
  {
    broadcastQueue.Enqueue(broadcasts[index]);
  }

  projection.Update(context);
  return broadcasts;
}

Join(firstEpoch);
Join(secondEpoch);
Tick(1);
Tick(2);
_ = DrainOutbound(world);
bool firstActive = TryStage(world, firstEpoch, out CommunicationSessionStage firstStage) &&
    firstStage == CommunicationSessionStage.Active;
bool secondActive = TryStage(world, secondEpoch, out CommunicationSessionStage secondStage) &&
    secondStage == CommunicationSessionStage.Active;
Check(
    "handshake-reaches-active",
    firstActive && secondActive,
    $"first={firstStage} second={secondStage}");

// ---- 5. 阶段闸门 ----
// 已 Active 之后再打开一个会话，它在 Connected 阶段就发聊天。
SessionEpoch freshEpoch = SessionEpoch.Create(13);
ingress.TryOpen(freshEpoch);
ChatFrame(freshEpoch, "Say", "too early");
Tick(3);
Check(
    "chat-before-active-stage-is-dropped",
    ChatMessageRequestQueue.Require(world).Count == 0,
    $"queued={ChatMessageRequestQueue.Require(world).Count}");

// stale epoch：关闭一个从未打开的会话，再用它的 epoch 发帧。
SessionEpoch closedEpoch = SessionEpoch.Create(98);
ingress.TryClose(new ConnectionClosed(closedEpoch, "test"));
ChatFrame(closedEpoch, "Say", "stale");
Tick(4);
Check(
    "stale-epoch-frame-does-not-reach-the-domain",
    ChatMessageRequestQueue.Require(world).Count == 0,
    $"queued={ChatMessageRequestQueue.Require(world).Count}");

// ---- 6. 坏帧不进入 Chat 域 ----
Ingress_(firstEpoch, ChatNetTextFrame.NetModulesMessageId, [1, 0, 3, (byte)'S', (byte)'a', (byte)'y', 9, (byte)'x']);
Ingress_(firstEpoch, ChatNetTextFrame.NetModulesMessageId, [7, 0, 1, (byte)'x']);
Tick(5);
Check(
    "malformed-chat-frames-do-not-enter-the-domain",
    ChatMessageRequestQueue.Require(world).Count == 0,
    $"queued={ChatMessageRequestQueue.Require(world).Count}");

// ---- 7. 公开消息到两个 Active 会话 ----
ChatFrame(firstEpoch, "Say", "hello world");
Tick(6);
ChatMessageRequestQueueComponent requestQueue = ChatMessageRequestQueue.Require(world);
IReadOnlyList<ChatMessageRequest> pending = requestQueue.Drain();
Check(
    "client-frame-becomes-chat-request",
    pending.Count == 1 && pending[0].Command == ChatClientCommand.Say &&
        pending[0].Text == "hello world",
    $"count={pending.Count} command={(pending.Count > 0 ? pending[0].Command.ToString() : "-")}");
for (int index = 0; index < pending.Count; index++)
{
  requestQueue.Enqueue(pending[index]);
}

IReadOnlyList<ChatBroadcast> publicBroadcasts = RunChat(7);
Dictionary<SessionEpoch, List<OutboundPacketIntent>> publicOutbound = DrainOutbound(world);
Check(
    "public-line-broadcasts-to-every-active-session",
    publicBroadcasts.Count == 1 && publicBroadcasts[0].Message.Channel == ChatChannel.Say &&
        publicBroadcasts[0].OnlyFor is null &&
        publicBroadcasts[0].Message.Text == "hello world",
    $"count={publicBroadcasts.Count}");

Check(
    "public-line-reaches-both-active-sessions",
    CountOf(publicOutbound, firstEpoch) == 1 && CountOf(publicOutbound, secondEpoch) == 1 &&
        !publicOutbound.ContainsKey(freshEpoch),
    $"first={CountOf(publicOutbound, firstEpoch)} second={CountOf(publicOutbound, secondEpoch)} " +
        $"nonActive={CountOf(publicOutbound, freshEpoch)}");

byte authorId = 0;
string projectedText = string.Empty;
ChatColor projectedColor = default;
bool hasFirst = publicOutbound.TryGetValue(firstEpoch, out List<OutboundPacketIntent>? firstIntents);
bool frameShape = hasFirst &&
    firstIntents![0].MessageId == ChatNetTextFrame.NetModulesMessageId &&
    DecodeServerFrame(
        firstIntents[0].Payload.ToArray(),
        out authorId,
        out projectedText,
        out projectedColor);
Check(
    "projected-frame-matches-reference-server-layout",
    frameShape && authorId == ChatNetTextFrame.ServerAuthorId &&
        projectedText == "Player: hello world" && projectedColor == ChatColor.PlayerText,
    $"authorId={authorId} text={Describe(projectedText)}");

// ---- 8. 私有回复只到发起者 ----
ChatFrame(firstEpoch, "Help", string.Empty);
Tick(8);
IReadOnlyList<ChatBroadcast> helpBroadcasts = RunChat(9);
Dictionary<SessionEpoch, List<OutboundPacketIntent>> helpOutbound = DrainOutbound(world);
Check(
    "private-reply-is-targeted",
    helpBroadcasts.Count == 1 && helpBroadcasts[0].Message.Channel == ChatChannel.Private &&
        helpBroadcasts[0].OnlyFor is not null &&
        helpBroadcasts[0].Message.Text.StartsWith("Commands: ", StringComparison.Ordinal) &&
        CountOf(helpOutbound, firstEpoch) == 1 && !helpOutbound.ContainsKey(secondEpoch),
    $"count={helpBroadcasts.Count} first={CountOf(helpOutbound, firstEpoch)} " +
        $"second={CountOf(helpOutbound, secondEpoch)}");

Check(
    "private-reply-does-not-enter-public-history",
    store.Snapshot().Length == 1 && store.Snapshot()[0].Channel == ChatChannel.Say,
    $"history={store.Count}");

// ---- 9. 客户端 /playing、/roll 走到服务端命令表 ----
ChatFrame(firstEpoch, "Playing", string.Empty);
Tick(10);
IReadOnlyList<ChatBroadcast> playingBroadcasts = RunChat(11);
DrainOutbound(world);
Check(
    "client-playing-command-reaches-server-table",
    playingBroadcasts.Count == 1 && playingBroadcasts[0].Message.Channel == ChatChannel.Private &&
        playingBroadcasts[0].Message.Text == "Players online: 2",
    $"text={Describe(playingBroadcasts.Count > 0 ? playingBroadcasts[0].Message.Text : "-")}");

ChatFrame(firstEpoch, "Roll", string.Empty);
Tick(12);
IReadOnlyList<ChatBroadcast> rollBroadcasts = RunChat(13);
DrainOutbound(world);
Check(
    "client-roll-command-announces-publicly",
    rollBroadcasts.Count == 1 && rollBroadcasts[0].Message.Channel == ChatChannel.Announce &&
        rollBroadcasts[0].OnlyFor is null,
    $"channel={(rollBroadcasts.Count > 0 ? rollBroadcasts[0].Message.Channel.ToString() : "-")}");

// ---- 10. Party 私有回绝 ----
ChatFrame(firstEpoch, "Party", "team up");
Tick(14);
IReadOnlyList<ChatBroadcast> partyBroadcasts = RunChat(15);
Dictionary<SessionEpoch, List<OutboundPacketIntent>> partyOutbound = DrainOutbound(world);
Check(
    "party-channel-is-refused-privately",
    partyBroadcasts.Count == 1 && partyBroadcasts[0].Message.Channel == ChatChannel.Private &&
        partyBroadcasts[0].OnlyFor is not null &&
        partyBroadcasts[0].Message.Text == "Party chat is not available on this server." &&
        CountOf(partyOutbound, firstEpoch) == 1 && !partyOutbound.ContainsKey(secondEpoch),
    $"count={partyBroadcasts.Count}");

// ---- 11. 速率限制 ----
long rateTick = 100;
int admitted = 0;
int limited = 0;
for (int index = 0; index < ChatRateLimiter.MaximumLinesPerWindow + 2; index++)
{
  ChatFrame(firstEpoch, "Say", $"line {index}");
  Tick(rateTick);
  IReadOnlyList<ChatBroadcast> broadcasts = RunChat(rateTick);
  DrainOutbound(world);
  for (int broadcastIndex = 0; broadcastIndex < broadcasts.Count; broadcastIndex++)
  {
    if (broadcasts[broadcastIndex].Message.Channel == ChatChannel.Say)
    {
      admitted++;
    }
    else if (broadcasts[broadcastIndex].Message.Channel == ChatChannel.Private)
    {
      limited++;
    }
  }

  rateTick++;
}

Check(
    "rate-limit-admits-a-bounded-window",
    admitted == ChatRateLimiter.MaximumLinesPerWindow && limited == 2,
    $"admitted={admitted} limited={limited}");

long afterWindowTick = rateTick + ChatRateLimiter.WindowTicks;
ChatFrame(firstEpoch, "Say", "after the window");
Tick(afterWindowTick);
IReadOnlyList<ChatBroadcast> afterWindow = RunChat(afterWindowTick);
DrainOutbound(world);
Check(
    "rate-limit-window-expires",
    afterWindow.Count == 1 && afterWindow[0].Message.Channel == ChatChannel.Say,
    $"count={afterWindow.Count}");

// ---- 12. 超长文本私有回绝 ----
long tooLongTick = afterWindowTick + 1;
ChatFrame(firstEpoch, "Say", new string('x', ChatTextRules.MaximumLength + 1));
Tick(tooLongTick);
IReadOnlyList<ChatBroadcast> tooLong = RunChat(tooLongTick);
DrainOutbound(world);
Check(
    "overlong-text-is-refused-privately",
    tooLong.Count == 1 && tooLong[0].Message.Channel == ChatChannel.Private &&
        tooLong[0].Message.Text == ChatTextRules.FormatTooLong(),
    $"text={Describe(tooLong.Count > 0 ? tooLong[0].Message.Text : "-")}");

// ---- 13. 诊断分类 ----
ChatDiagnostics diagnostics = chat.Diagnostics;
Check(
    "diagnostics-partition-every-request",
    diagnostics.Accepted == 10 && diagnostics.RejectedRateLimited == 2 &&
        diagnostics.RejectedTextTooLong == 1 && diagnostics.RejectedParty == 1 &&
        diagnostics.RejectedStaleSender == 0 && diagnostics.RejectedNoCapability == 0,
    $"accepted={diagnostics.Accepted} rateLimited={diagnostics.RejectedRateLimited} " +
        $"tooLong={diagnostics.RejectedTextTooLong} party={diagnostics.RejectedParty} " +
        $"total={diagnostics.Total}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: a client text-module frame reaches ChatSystem through the session ingress and comes " +
      "back as a reference-layout server frame for exactly the addressed sessions; stage, " +
      "stale-epoch, malformed-frame, rate and length boundaries are classified.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

// ---------- helpers ----------

static byte[] EncodeClientChatFrame(string commandName, string text)
{
  using MemoryStream stream = new();
  using (BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true))
  {
    writer.Write(ChatNetTextFrame.TextModuleId);
    writer.Write(commandName);
    writer.Write(text);
  }

  return stream.ToArray();
}

static byte[] EncodeVersion4Frame(byte messageId, byte[] payload)
{
  byte[] frame = new byte[Version4HeaderBytes + payload.Length];
  BinaryPrimitives.WriteUInt16LittleEndian(frame, checked((ushort)frame.Length));
  frame[2] = messageId;
  payload.CopyTo(frame, Version4HeaderBytes);
  return frame;
}

static byte[] EncodeTerrariaString(string value)
{
  byte[] bytes = Encoding.UTF8.GetBytes(value);
  using MemoryStream stream = new();
  uint remaining = checked((uint)bytes.Length);
  while (remaining >= 0x80)
  {
    stream.WriteByte((byte)(remaining | 0x80));
    remaining >>= 7;
  }

  stream.WriteByte((byte)remaining);
  stream.Write(bytes);
  return stream.ToArray();
}

static bool DecodeServerFrame(
    byte[] payload,
    out byte authorId,
    out string text,
    out ChatColor color)
{
  authorId = 0;
  text = string.Empty;
  color = default;
  if (payload.Length < 4 ||
      BinaryPrimitives.ReadUInt16LittleEndian(payload) != ChatNetTextFrame.TextModuleId)
  {
    return false;
  }

  int offset = sizeof(ushort);
  authorId = payload[offset++];
  if (payload[offset++] != 0)
  {
    return false;
  }

  int byteCount = 0;
  int shift = 0;
  while (true)
  {
    if (offset >= payload.Length || shift > 28)
    {
      return false;
    }

    byte current = payload[offset++];
    byteCount |= (current & 0x7F) << shift;
    if ((current & 0x80) == 0)
    {
      break;
    }

    shift += 7;
  }

  if (byteCount < 0 || byteCount > payload.Length - offset)
  {
    return false;
  }

  text = Encoding.UTF8.GetString(payload, offset, byteCount);
  offset += byteCount;
  if (payload.Length - offset != 3)
  {
    return false;
  }

  color = new ChatColor(payload[offset], payload[offset + 1], payload[offset + 2]);
  return true;
}

static Dictionary<SessionEpoch, List<OutboundPacketIntent>> DrainOutbound(ArchWorld target)
{
  Dictionary<SessionEpoch, List<OutboundPacketIntent>> result = [];
  QueryDescription query = new QueryDescription().WithAll<
      CommunicationSessionComponent,
      CommunicationOutboundMessageBufferComponent>();
  target.Query(
      in query,
      (ref CommunicationSessionComponent session,
          ref CommunicationOutboundMessageBufferComponent buffer) =>
      {
        List<OutboundPacketIntent> intents = [];
        while (buffer.TryDequeue(out OutboundPacketIntent? intent))
        {
          if (intent is not null)
          {
            intents.Add(intent);
          }
        }

        if (intents.Count > 0)
        {
          result[session.Epoch] = intents;
        }
      });
  return result;
}

static int CountOf(Dictionary<SessionEpoch, List<OutboundPacketIntent>> map, SessionEpoch epoch)
  => map.TryGetValue(epoch, out List<OutboundPacketIntent>? list) ? list.Count : 0;

static bool TryStage(ArchWorld target, SessionEpoch epoch, out CommunicationSessionStage stage)
{
  CommunicationSessionStage found = CommunicationSessionStage.Connected;
  bool matched = false;
  QueryDescription query = new QueryDescription().WithAll<CommunicationSessionComponent>();
  target.Query(in query, (ref CommunicationSessionComponent candidate) =>
  {
    if (candidate.Epoch == epoch)
    {
      found = candidate.Stage;
      matched = true;
    }
  });
  stage = found;
  return matched;
}

static bool BytesEqual(byte[] left, byte[] right)
{
  if (left.Length != right.Length)
  {
    return false;
  }

  for (int index = 0; index < left.Length; index++)
  {
    if (left[index] != right[index])
    {
      return false;
    }
  }

  return true;
}

static string Describe(string value) => value.Replace("\n", "\\n", StringComparison.Ordinal);

internal sealed class EmptyItemQuery : IItemQuery
{
  public bool TryGet(short slot, out ItemState? item)
  {
    item = null;
    return false;
  }
}

/// <summary>每个会话创建一名带聊天能力的玩家，等价于生产宿主的会话玩家生命周期。</summary>
internal sealed class TestSessionLifecycle : ICommunicationSessionPlayerLifecycle
{
  private readonly ArchWorld _world;
  private readonly EntityRuntimeRegistry _registry;

  public TestSessionLifecycle(ArchWorld world, EntityRuntimeRegistry registry)
  {
    _world = world;
    _registry = registry;
  }

  public EntityRuntimeHandle CreatePlayer(SessionEpoch epoch, EcsServerCommandBuffer commands)
  {
    _ = epoch;
    _ = commands;
    EntityUuid id = EntityUuid.Create();
    EntityRuntimeHandle handle = _registry.Allocate(id);
    var entity = _world.Create(
        new EntityIdentityComponent(id),
        new ChatSenderComponent(ChatSpeakerKind.Player, "Player", false),
        new LocationComponent(Vector2.Zero),
        new ColliderComponent(new Vector2(16f, 32f)));
    _registry.Register(handle, entity);
    return handle;
  }

  public void DestroyPlayer(
      SessionEpoch epoch,
      EntityRuntimeHandle player,
      EcsServerCommandBuffer commands)
  {
    _ = epoch;
    _ = commands;
    if (_registry.Remove(player, out Arch.Core.Entity entity))
    {
      _world.Destroy(entity);
    }
  }
}