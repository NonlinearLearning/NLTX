using System;
using System.Collections.Generic;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Unshared.Chat;
using Terraria.Share.Combat;
using Terraria.Unshared.Session;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

// 聊天系统验证（type: rule + contract）：
//   1. 文本规则：归一、单行化、控制字符剔除与上限、长度上限、命令拆分。
//   2. 文本模块帧：出站布局按参考 SerializeServerMessage 逐字节对齐；入站按 ChatMessage.Serialize
//      的"命令名 + 文本"布局解码，坏帧给出稳定 ChatFrameRejection。
//   3. 客户端命令名 → 服务端行：Say/Party 保留文本，Help/Playing/Roll 重建为 /name。
//   4. 能力组件：只有声明 ChatSenderComponent 的实体能说话。
//   5. 广播事实：公开行进入历史，命令回复只发给说话者，操作员命令受权限位约束，速率与超长回绝。
int failures = 0;

void Check(string name, bool ok, string detail)
{
  Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} | {detail}");
  if (!ok)
  {
    failures++;
  }
}

// --- 1. 文本规则 ---
Check(
    "sanitize-collapses-whitespace",
    ChatTextRules.TrySanitize("  hello\r\nworld\t!", out string sanitized) && sanitized == "hello world !",
    $"value={Describe(sanitized)}");
Check(
    "sanitize-drops-control-characters",
    ChatTextRules.TrySanitize("a\u0001b", out string stripped) && stripped == "ab",
    $"value={Describe(stripped)}");
Check(
    "sanitize-rejects-empty",
    !ChatTextRules.TrySanitize("   ", out _) && !ChatTextRules.TrySanitize(null, out _),
    "空白与 null 都拒绝");
Check(
    "sanitize-rejects-overlong",
    !ChatTextRules.TrySanitize(new string('x', ChatTextRules.MaximumLength + 1), out _) &&
        ChatTextRules.TrySanitize(new string('x', ChatTextRules.MaximumLength), out _),
    $"上限 {ChatTextRules.MaximumLength} 字符");

Check(
    "command-parse-name-only",
    ChatTextRules.TryParseCommand("/help", out string helpName, out string helpArguments) &&
        helpName == "help" && helpArguments.Length == 0,
    $"{helpName}|{Describe(helpArguments)}");
Check(
    "command-parse-with-arguments",
    ChatTextRules.TryParseCommand("/say hi there", out string sayName, out string sayArguments) &&
        sayName == "say" && sayArguments == "hi there",
    $"{sayName}|{Describe(sayArguments)}");
Check(
    "command-parse-lowercases",
    ChatTextRules.TryParseCommand("/Roll 5", out string rollName, out string rollArguments) &&
        rollName == "roll" && rollArguments == "5",
    $"{rollName}|{Describe(rollArguments)}");
Check(
    "command-parse-ignores-plain-text",
    !ChatTextRules.TryParseCommand("hello", out _, out _) &&
        !ChatTextRules.TryParseCommand("/", out _, out _),
    "无前缀与裸斜杠都不算命令");
Check(
    "command-parse-rejects-overlong-name",
    !ChatTextRules.TryParseCommand(
        "/" + new string('a', ChatTextRules.MaximumCommandNameLength + 1),
        out _,
        out _),
    $"上限 {ChatTextRules.MaximumCommandNameLength} 字符");

// --- 2. 文本模块帧 ---
byte[] frame = ChatNetTextFrame.EncodeServerMessage(
    ChatNetTextFrame.ServerAuthorId,
    "hi",
    ChatColor.ServerMessage);
byte[] expected =
[
  (byte)ChatNetTextFrame.TextModuleId, 0,
  ChatNetTextFrame.ServerAuthorId,
  0,
  2,
  (byte)'h', (byte)'i',
  ChatColor.ServerMessage.R, ChatColor.ServerMessage.G, ChatColor.ServerMessage.B
];
Check(
    "frame-encode-matches-reference-layout",
    BytesEqual(frame, expected),
    $"bytes={Convert.ToHexString(frame)}");

using MemoryStream clientFrame = new();
using (BinaryWriter writer = new(clientFrame, System.Text.Encoding.UTF8, leaveOpen: true))
{
  writer.Write(ChatNetTextFrame.TextModuleId);
  writer.Write("Say");
  writer.Write("hello world");
}

Check(
    "frame-decode-client-command-and-text",
    ChatNetTextFrame.TryDecodeClientMessage(
        clientFrame.ToArray(),
        out string decodedCommand,
        out string decoded,
        out ChatFrameRejection decodeRejection) &&
        decodeRejection == ChatFrameRejection.None &&
        decodedCommand == "Say" && decoded == "hello world",
    $"command={Describe(decodedCommand)} text={Describe(decoded)} rejection={decodeRejection}");
Check(
    "frame-decode-accepts-empty-text-command",
    ChatNetTextFrame.TryDecodeClientMessage(
        EncodeClientChatFrame("Help", string.Empty),
        out string emptyTextCommand,
        out string emptyText,
        out ChatFrameRejection emptyTextRejection) &&
        emptyTextRejection == ChatFrameRejection.None &&
        emptyTextCommand == "Help" && emptyText.Length == 0,
    $"command={emptyTextCommand} textLength={emptyText.Length}");
Check(
    "client-command-rules-map-reference-command-names",
    ChatClientCommandRules.TryResolve("Say", out ChatClientCommand sayCommand) &&
        sayCommand == ChatClientCommand.Say &&
        ChatClientCommandRules.TryResolve("party", out ChatClientCommand partyCommand) &&
        partyCommand == ChatClientCommand.Party &&
        ChatClientCommandRules.TryResolve("Help", out ChatClientCommand helpCommand) &&
        helpCommand == ChatClientCommand.Help &&
        ChatClientCommandRules.TryResolve("Playing", out ChatClientCommand playingCommand) &&
        playingCommand == ChatClientCommand.Playing &&
        ChatClientCommandRules.TryResolve("Roll", out ChatClientCommand rollCommand) &&
        rollCommand == ChatClientCommand.Roll,
    "Say/Party/Help/Playing/Roll 可解析");
Check(
    "client-command-rules-compose-server-lines",
    ChatClientCommandRules.ComposeLine(ChatClientCommand.Say, "hi there") == "hi there" &&
        ChatClientCommandRules.ComposeLine(ChatClientCommand.Help, string.Empty) == "/help" &&
        ChatClientCommandRules.ComposeLine(ChatClientCommand.Roll, string.Empty) == "/roll",
    "Say 原样；Help/Roll 重建为 /name");
Check(
    "frame-decode-rejects-foreign-module",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [2, 0, 1, (byte)'x'], out _, out _, out ChatFrameRejection moduleRejection) &&
        moduleRejection == ChatFrameRejection.UnsupportedModule,
    $"rejection={moduleRejection}");
Check(
    "frame-decode-rejects-truncated",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [1, 0, 10, (byte)'a'], out _, out _, out ChatFrameRejection truncatedRejection) &&
        truncatedRejection == ChatFrameRejection.Truncated,
    $"rejection={truncatedRejection}");
Check(
    "frame-decode-rejects-trailing-bytes",
    !ChatNetTextFrame.TryDecodeClientMessage(
        [.. EncodeClientChatFrame("Say", "hi"), 0x00],
        out _,
        out _,
        out ChatFrameRejection trailingRejection) &&
        trailingRejection == ChatFrameRejection.TrailingBytes,
    $"rejection={trailingRejection}");

// --- 3./4. 系统行为 ---
using ArchWorld world = ArchWorld.Create();
_ = world.Create(new ChatMessageRequestQueueComponent());
_ = world.Create(new ChatBroadcastQueueComponent());
EntityRuntimeRegistry registry = new(worldScope: 1);

ArchEntity speaker = CreateSpeaker(world, registry, ChatSenderComponent.Player("Alice"), out EntityRuntimeHandle speakerHandle);
ArchEntity operatorSpeaker = CreateSpeaker(world, registry, ChatSenderComponent.Server("Admin"), out EntityRuntimeHandle operatorHandle);
ArchEntity silent = world.Create();
world.Add(silent, new EntityIdentityComponent(EntityUuid.Create()));
EntityRuntimeHandle silentHandle = registry.Allocate(EntityUuid.Create());
registry.Register(silentHandle, silent);

ChatCommandCatalog commands = new();
commands.Register(new ChatCommand(ChatCommandRules.DefaultCommandName, "say", false));
commands.Register(new ChatCommand("help", "help", false));
commands.Register(new ChatCommand("playing", "players", false));
commands.Register(new ChatCommand("roll", "roll", false));
commands.Register(new ChatCommand("admin", "operator only", true));
commands.Seal();

ChatStore store = new();
ChatSystem system = new(world, registry, new EmptySessionPlayers(), commands, store);
ChatMessageRequestQueueComponent requests = ChatMessageRequestQueue.Require(world);
ChatBroadcastQueueComponent broadcasts = ChatBroadcastQueue.Require(world);

// 每条规则检查独占一个限流窗口：本文件验证的是文本/命令规则，限流本身由专门用例覆盖。
long tickCursor = 10;
long lastTick = 0;
IReadOnlyList<ChatBroadcast> Run(EntityRuntimeHandle sender, string text)
{
  long tick = tickCursor;
  tickCursor += ChatRateLimiter.WindowTicks;
  lastTick = tick;
  requests.Enqueue(new ChatMessageRequest(sender, ChatClientCommand.Say, text));
  system.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  return broadcasts.Drain();
}

IReadOnlyList<ChatBroadcast> RunCommand(EntityRuntimeHandle sender, ChatClientCommand command, string text)
{
  long tick = tickCursor;
  tickCursor += ChatRateLimiter.WindowTicks;
  lastTick = tick;
  requests.Enqueue(new ChatMessageRequest(sender, command, text));
  system.Update(new EcsServerTickContext(world, tick, 1f / 60f));
  return broadcasts.Drain();
}


IReadOnlyList<ChatBroadcast> say = Run(speakerHandle, "hello there");
Check(
    "say-broadcasts-public-line",
    say.Count == 1 && say[0].Message.Channel == ChatChannel.Say && say[0].OnlyFor is null &&
        say[0].Message.AuthorName == "Alice" && say[0].Message.Text == "hello there" &&
        say[0].Message.DisplayText == "Alice: hello there",
    $"count={say.Count} text={Describe(say.Count > 0 ? say[0].Message.DisplayText : "-")}");
Check(
    "say-records-history",
    store.Count == 1 && store.Snapshot()[0].Text == "hello there",
    $"count={store.Count}");
// 历史与广播携带同一条消息值：作者、正文、作者字节和 tick 不再各存一份。
Check(
    "a-public-line-records-the-same-message-value-it-broadcasts",
    store.Count == 1 && say.Count == 1 &&
        store.Snapshot()[0] == say[0].Message &&
        say[0].Message.AuthorId == ChatNetTextFrame.ServerAuthorId &&
        say[0].Message.AuthorName == "Alice",
    $"equal={(store.Count == 1 && say.Count == 1 && store.Snapshot()[0] == say[0].Message)}");
// 显示格式只有一份：作者名只出现一次，不会叠成"Alice: Alice: ..."。
Check(
    "the-display-text-mentions-the-author-exactly-once",
    say.Count == 1 &&
        say[0].Message.DisplayText == "Alice: hello there" &&
        say[0].Message.DisplayText.Split("Alice").Length - 1 == 1,
    $"text={Describe(say.Count > 0 ? say[0].Message.DisplayText : "-")}");

IReadOnlyList<ChatBroadcast> withoutCapability = Run(silentHandle, "am I allowed");
Check(
    "capability-component-gates-speech",
    withoutCapability.Count == 0 && store.Count == 1,
    $"count={withoutCapability.Count}");

IReadOnlyList<ChatBroadcast> help = Run(speakerHandle, "/help");
Check(
    "help-replies-privately",
    help.Count == 1 && help[0].Message.Channel == ChatChannel.Private &&
        help[0].OnlyFor == speakerHandle &&
        help[0].Message.Text.StartsWith("Commands: ", StringComparison.Ordinal),
    $"text={Describe(help.Count > 0 ? help[0].Message.Text : "-")}");
Check(
    "private-reply-not-recorded",
    store.Count == 1,
    $"count={store.Count}");

IReadOnlyList<ChatBroadcast> unknown = Run(speakerHandle, "/nope");
Check(
    "unknown-command-replies-privately",
    unknown.Count == 1 && unknown[0].OnlyFor == speakerHandle &&
        unknown[0].Message.Text == "Unknown command: /nope",
    $"text={Describe(unknown.Count > 0 ? unknown[0].Message.Text : "-")}");

IReadOnlyList<ChatBroadcast> denied = Run(speakerHandle, "/admin");
Check(
    "operator-command-rejects-non-operator",
    denied.Count == 1 && denied[0].OnlyFor == speakerHandle &&
        denied[0].Message.Text == "/admin requires an operator",
    $"text={Describe(denied.Count > 0 ? denied[0].Message.Text : "-")}");

IReadOnlyList<ChatBroadcast> allowed = Run(operatorHandle, "/admin");
Check(
    "operator-command-accepted-for-operator",
    allowed.Count == 1 && allowed[0].OnlyFor == operatorHandle &&
        allowed[0].Message.Text.Contains("no server handler", StringComparison.Ordinal),
    $"text={Describe(allowed.Count > 0 ? allowed[0].Message.Text : "-")}");

IReadOnlyList<ChatBroadcast> roll = Run(speakerHandle, "/roll");
Check(
    "roll-announces-deterministic-number",
    roll.Count == 1 && roll[0].Message.Channel == ChatChannel.Announce &&
        roll[0].Message.Text == $"rolled a {ChatCommandRules.Roll(lastTick, speaker.Id)}",
    $"text={Describe(roll.Count > 0 ? roll[0].Message.Text : "-")}");

IReadOnlyList<ChatBroadcast> playing = Run(speakerHandle, "/playing");
Check(
    "playing-counts-bound-sessions",
    playing.Count == 1 && playing[0].Message.Text == "Players online: 0",
    $"text={Describe(playing.Count > 0 ? playing[0].Message.Text : "-")}");

IReadOnlyList<ChatBroadcast> emptySay = Run(speakerHandle, "/say");
Check(
    "say-without-arguments-replies-usage",
    emptySay.Count == 1 && emptySay[0].OnlyFor == speakerHandle &&
        emptySay[0].Message.Text == "Usage: /say <message>",
    $"text={Describe(emptySay.Count > 0 ? emptySay[0].Message.Text : "-")}");

// 队伍频道未建模：请求必须被私有回绝，不能悄悄广播成公开行。
IReadOnlyList<ChatBroadcast> party = RunCommand(
    speakerHandle, ChatClientCommand.Party, "team up");
Check(
    "party-channel-refused-privately",
    party.Count == 1 && party[0].Message.Channel == ChatChannel.Private &&
        party[0].OnlyFor == speakerHandle &&
        party[0].Message.Text == "Party chat is not available on this server.",
    $"count={party.Count} text={Describe(party.Count > 0 ? party[0].Message.Text : "-")}");

// 客户端 /playing 与 /roll 以命令名到达，文本为空；服务端必须重建命令行后执行。
IReadOnlyList<ChatBroadcast> clientPlaying = RunCommand(
    speakerHandle, ChatClientCommand.Playing, string.Empty);
Check(
    "client-playing-command-reaches-command-table",
    clientPlaying.Count == 1 && clientPlaying[0].Message.Channel == ChatChannel.Private &&
        clientPlaying[0].Message.Text == "Players online: 0",
    $"text={Describe(clientPlaying.Count > 0 ? clientPlaying[0].Message.Text : "-")}");

IReadOnlyList<ChatBroadcast> clientRoll = RunCommand(
    speakerHandle, ChatClientCommand.Roll, string.Empty);
Check(
    "client-roll-command-announces",
    clientRoll.Count == 1 && clientRoll[0].Message.Channel == ChatChannel.Announce,
    $"channel={(clientRoll.Count > 0 ? clientRoll[0].Message.Channel.ToString() : "-")}");

// 超长文本：私有回绝，不进历史。
IReadOnlyList<ChatBroadcast> tooLong = RunCommand(
    speakerHandle, ChatClientCommand.Say, new string('x', ChatTextRules.MaximumLength + 1));
Check(
    "overlong-text-is-refused-privately",
    tooLong.Count == 1 && tooLong[0].Message.Channel == ChatChannel.Private &&
        tooLong[0].Message.Text == ChatTextRules.FormatTooLong(),
    $"text={Describe(tooLong.Count > 0 ? tooLong[0].Message.Text : "-")}");

// 速率限制：窗口内第 MaximumLinesPerWindow+1 条起被回绝。
ChatRateLimiter limiterProbe = new();
int limiterAdmitted = 0;
for (int index = 0; index < ChatRateLimiter.MaximumLinesPerWindow; index++)
{
  if (limiterProbe.TryAdmit(speakerHandle, 100))
  {
    limiterAdmitted++;
  }
}

bool limiterRefusesNext = !limiterProbe.TryAdmit(speakerHandle, 100);
bool limiterAdmitsAfterWindow =
    limiterProbe.TryAdmit(speakerHandle, 100 + ChatRateLimiter.WindowTicks);
Check(
    "rate-limiter-window-is-bounded-and-expires",
    limiterAdmitted == ChatRateLimiter.MaximumLinesPerWindow &&
        limiterRefusesNext && limiterAdmitsAfterWindow,
    $"admitted={limiterAdmitted} refusedNext={limiterRefusesNext} " +
        $"admitsAfterWindow={limiterAdmitsAfterWindow}");

// 槽位复用隔离：同一玩家 slot 的新 generation 拥有独立窗口。
ChatRateLimiter reuseProbe = new();
EntityRuntimeHandle reusedSlot =
    new(speakerHandle.Id, speakerHandle.WorldScope, speakerHandle.Generation + 1);
for (int index = 0; index < ChatRateLimiter.MaximumLinesPerWindow; index++)
{
  _ = reuseProbe.TryAdmit(speakerHandle, 200);
}

Check(
    "rate-limiter-isolates-a-reused-slot",
    !reuseProbe.TryAdmit(speakerHandle, 200) && reuseProbe.TryAdmit(reusedSlot, 200),
    $"tracked={reuseProbe.TrackedSenders}");

// 历史窗口：写入超过容量后只保留最新的 Capacity 条。
ChatStore windowed = new();
for (int index = 0; index < ChatStore.Capacity + 50; index++)
{
  windowed.Record(new ChatMessage(ChatChannel.Say, "Alice", $"line-{index}", 255, index));
}

ChatMessage[] snapshot = windowed.Snapshot();
Check(
    "history-window-is-bounded",
    snapshot.Length == ChatStore.Capacity && snapshot[^1].Text == $"line-{ChatStore.Capacity + 49}",
    $"count={snapshot.Length} last={Describe(snapshot[^1].Text)}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine("PASS: chat text rules, text module framing and capability-gated delivery hold.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

static ArchEntity CreateSpeaker(
    ArchWorld world,
    EntityRuntimeRegistry registry,
    ChatSenderComponent chat,
    out EntityRuntimeHandle handle)
{
  EntityUuid id = EntityUuid.Create();
  ArchEntity entity = world.Create();
  world.Add(entity, new EntityIdentityComponent(id));
  world.Add(entity, chat);
  handle = registry.Allocate(id);
  registry.Register(handle, entity);
  return entity;
}

static byte[] EncodeClientChatFrame(string commandName, string text)
{
  using MemoryStream stream = new();
  using (BinaryWriter writer = new(stream, System.Text.Encoding.UTF8, leaveOpen: true))
  {
    writer.Write(ChatNetTextFrame.TextModuleId);
    writer.Write(commandName);
    writer.Write(text);
  }

  return stream.ToArray();
}

static string Describe(string value) => value.Replace("\n", "\\n", StringComparison.Ordinal);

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

/// <summary>聊天验证只测命令与广播，在线人数固定为空名录。</summary>
internal sealed class EmptySessionPlayers : ISessionPlayerSource
{
  public void Collect(List<SessionPlayer> destination)
  {
    destination.Clear();
  }

  public SessionPlayer[] Snapshot()
  {
    return [];
  }
}