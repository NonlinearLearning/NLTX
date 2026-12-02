using Arch.Core;
using ArchWorld = Arch.Core.World;
using Terraria.Network;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Inventory;
using Terraria.Share.Items;
using Terraria.Share.Movement;
using Terraria.Share.Physics;
using Terraria.Share.Relationships;
using Terraria.Unshared.Chat;
using Terraria.Unshared.Player;
using Terraria.Unshared.Session;
using Terraria.Unshared.World;

// 入站网关与领域输入提交的跨系统验证入口（验证类型：chain）。
//
// 固定十二件事：
//   1. 已登记路由的包 17 经真实入站队列 → 准备节点 → 会话节点 → 网关 → 协作层，
//      写进 World 外部输入队列；
//   2. 未登记路由的包在网关处丢弃：零交接、零域请求、零出站意图；
//   3. 阶段不符的包被丢弃：同一个包在 Active 之外不产生任何请求；
//   4. WorldInputApply 在同一 tick 提交，碰撞侧读到的地块已是新值；
//   5. 同格"拆后再放"两条命令各自得到结果，第二条以第一条成功后的地块为输入；
//   6. 队列满时整批延期，消息留在候选序里的原位置，恢复后只入队一次；
//   7. 请求的目标 tick 必须等于执行 tick，否则拒绝；
//   8. 包 13 在 PlayerInputApply 处提交位置，消费者在同一 tick 读到；
//   9. 可接受的包 5 产生一次来自权威槽值的回显；
//  10. 会被库存规则拒绝的包 5 零回显；
//  11. 回显修订取来源入站序号，而不是固定 Initial；
//  12. 拒绝的提交事实带内部原因，成功的事实带提交后的槽值。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

// ---- 固定装置：一个真实世界、一个会话、一个已激活玩家 ----
using ArchWorld world = ArchWorld.Create();
_ = world.Create(new WorldInputRequestQueueComponent(capacity: 4));
_ = world.Create(new CommunicationIngressCandidateBufferComponent());
_ = world.Create(new PlayerInputRequestQueueComponent());
_ = world.Create(new PlayerInputCommitFactQueueComponent());
_ = world.Create(new ChatMessageRequestQueueComponent());
_ = world.Create(new ChatBroadcastQueueComponent());
_ = world.Create(new ItemRequestQueueComponent());
_ = world.Create(new ItemInputRequestQueueComponent());

WorldRuntime runtime = new(
    new WorldRuntimeStateComponent(64, 64, initialDayTime: false),
    new WorldTileStorageComponent(64, 64));
EntityRuntimeRegistry entities = new(worldScope: 1);
CombatAttackCatalog attacks = new();
attacks.Seal();
ItemStore worldItems = new();
ItemRegistry items = new();
items.Register(new Item(ItemId.Torch, 99, ItemCategoryMask.Any));
GameCommunicationAdapter adapter = new(world, entities, attacks, worldItems);
TerrariaProtocolAdmissionHandler admission = new(adapter);
CommunicationSessionIngress ingress = new();
TestSessionLifecycle lifecycle = new(world, entities);
CommunicationIngressPreparationSystem preparation = new(world, ingress, lifecycle);

CommunicationIngressRouteCatalog routes = new();
foreach (GatewayRoute route in TerrariaProtocolAdmissionHandler.DescribeEnabledInboundRoutes())
{
  routes.Register(route);
}

routes.Seal();
CommunicationIngressGateway gateway = new(routes);

ServerCoordinationRouteCatalog coordinationRoutes = new();
coordinationRoutes.Register(GameCommunicationAdapter.TileManipulationMessageId);
coordinationRoutes.Register(GameCommunicationAdapter.PlayerControlsMessageId);
coordinationRoutes.Register(GameCommunicationAdapter.SyncEquipmentMessageId);
coordinationRoutes.Register(GameCommunicationAdapter.SyncItemMessageId);
coordinationRoutes.Register(GameCommunicationAdapter.ReleaseItemOwnershipMessageId);
coordinationRoutes.Register(GameCommunicationAdapter.SyncItemDespawnMessageId);
ServerCoordinationIngress coordination = new(world, admission, coordinationRoutes);
CommunicationSessionTickSystem sessionTick = new(
    world, admission, gateway, coordination, preparation);

WorldInteractionSystem interactions = new(world, runtime, runtime);
WorldInputApplySystem worldInputs = new(world, interactions, entities);
InventorySystem inventories = new(world, items, worldItems);
PlayerInputRequestSystem playerInputs = new(world, entities, inventories);
PlayerInputNetworkProjectionSystem playerProjection = new(world);
PlayerInputCommitFactQueueComponent playerFacts = PlayerInputCommitFactQueue.Require(world);
ItemInputRequestQueueComponent itemInputs = ItemInputRequestQueue.Require(world);
ItemSystem itemOwner = new(world, worldItems);
ItemInputApplySystem itemApply = new(world, itemOwner, worldItems, entities, playerFacts);
WorldNetworkProjectionSystem worldProjection = new(
    world,
    runtime,
    worldItems,
    System.Array.Empty<bool>());

SessionEpoch epoch = SessionEpoch.Create(11);
long sequence = 0;
const int Version4HeaderBytes = 3;
const byte ItemOwnerMessageId = 22;

void FrameOn(SessionEpoch source, byte messageId, byte[] payload)
{
  long value = ++sequence;
  byte[] frame = new byte[Version4HeaderBytes + payload.Length];
  frame[0] = (byte)(frame.Length - 3);
  frame[1] = (byte)((frame.Length - 3) >> 8);
  frame[2] = messageId;
  payload.CopyTo(frame, Version4HeaderBytes);
  CommunicationIngressEnqueueResult result = ingress.TryEnqueuePacket(
      source,
      new PacketSequence(value),
      DateTimeOffset.UnixEpoch,
      messageId,
      null,
      frame,
      Version4HeaderBytes);
  if (result != CommunicationIngressEnqueueResult.Accepted)
  {
    throw new InvalidOperationException($"The ingress refused a test frame: {result}.");
  }
}

void Frame(byte messageId, byte[] payload) => FrameOn(epoch, messageId, payload);

byte[] TileFrame(byte action, short x, short y, short tileType, byte style = 0)
{
  byte[] payload = new byte[8];
  payload[0] = action;
  BitConverter.GetBytes(x).CopyTo(payload, 1);
  BitConverter.GetBytes(y).CopyTo(payload, 3);
  BitConverter.GetBytes(tileType).CopyTo(payload, 5);
  payload[7] = style;
  return payload;
}

// 一个 tick 按生产的段顺序驱动：准备 → 会话（Evaluate→Accept）→ 播放 → 模拟段 → 投影段。
// 提交事实在投影之前被"偷看"并留存一份：投影会把它排空，但断言要看的是提交点的事实。
List<PlayerInputCommitFact> committedFacts = [];
void Tick(long tickValue, Action? afterApply = null, bool withWorldProjection = false)
{
  using EcsServerCommandBuffer commands = new();
  EcsServerTickContext context = new(world, tickValue, 1f / 60f, commands);
  preparation.Update(context);
  sessionTick.Update(context);
  preparation.CommitPendingClosures(commands);
  commands.Playback(world);
  playerInputs.Update(context);
  committedFacts.AddRange(playerFacts.Snapshot());
  worldInputs.Update(context);
  itemApply.Update(context);
  playerProjection.Update(context);
  if (withWorldProjection)
  {
    // 第 1 组：同一 tick 里跑完两个投影，世界投影自己取走本批变更。
    worldProjection.Update(context);
  }

  afterApply?.Invoke();
}

// 握手：让会话进入 Active，并把玩家绑定到会话上。开通事件必须先于任何包入队，
// 否则来源还没有会话，包会被网关判成"查无此来源"。
ingress.TryOpen(epoch);
Frame(1, EncodeTerrariaString("Terraria319"));
Frame(6, []);
Frame(8, new byte[9]);
Frame(12, [0]);
Tick(1);
Tick(2);

bool active = TryStage(world, epoch, out CommunicationSessionStage stage);
Check(
    "handshake-reaches-active",
    active && stage == CommunicationSessionStage.Active,
    $"stage={stage}");

WorldInputRequestQueueComponent queue = WorldInputRequestQueue.Require(world);

// ---- 1. 已登记路由：包 17 经网关放行并写进 World 外部队列 ----
WorldTileCoordinate target = new(10, 10);
runtime.TryPlaceTile(target, 1, 0);
Frame(17, TileFrame(0, 10, 10, 0));
long routedBefore = coordination.RoutedCount;
Tick(3);
Check(
    "allowed-tile-packet-becomes-a-world-request",
    coordination.RoutedCount == routedBefore + 1 && gateway.AllowedCount >= 1,
    $"routed={coordination.RoutedCount} allowed={gateway.AllowedCount} " +
    $"results={queue.ResultCount}");

// ---- 2. 未登记路由：网关丢弃，零交接 ----
long allowedBefore = gateway.AllowedCount;
long routedBeforeUnknown = coordination.RoutedCount;
Frame(200, [1, 2, 3]);
Tick(4);
Check(
    "unknown-route-is-dropped-before-handover",
    gateway.DroppedCount >= 1 &&
    gateway.AllowedCount == allowedBefore &&
    coordination.RoutedCount == routedBeforeUnknown,
    $"dropped={gateway.DroppedCount} allowed={gateway.AllowedCount} " +
    $"routed={coordination.RoutedCount}");

// ---- 3. 阶段不符：新会话在 Connected 阶段发包，不产生请求 ----
SessionEpoch freshEpoch = SessionEpoch.Create(12);
ingress.TryOpen(freshEpoch);
long routedBeforeStage = coordination.RoutedCount;
long allowedBeforeStage = gateway.AllowedCount;
long droppedBeforeStage = gateway.DroppedCount;
FrameOn(freshEpoch, 17, TileFrame(0, 11, 11, 0));
Tick(5);
Check(
    "stage-mismatch-is-dropped-before-handover",
    coordination.RoutedCount == routedBeforeStage &&
    gateway.AllowedCount == allowedBeforeStage &&
    gateway.DroppedCount > droppedBeforeStage,
    $"routed={coordination.RoutedCount} allowed={gateway.AllowedCount} " +
    $"dropped={gateway.DroppedCount}");

// ---- 4. 同 tick 提交：碰撞侧读到的地块已是新值 ----
WorldTileCoordinate placeAt = new(12, 12);
Frame(17, TileFrame(1, 12, 12, 1));
bool readNewTileInSameTick = false;
Tick(6, () =>
{
  readNewTileInSameTick = runtime.TryReadTile(placeAt, out WorldTileState tile) && tile.Active;
});
Check(
    "the-first-consumer-reads-the-committed-tile-in-the-same-tick",
    readNewTileInSameTick,
    $"tileAt={placeAt.X},{placeAt.Y} active={readNewTileInSameTick}");

// ---- 5. 同格拆后再放：两条独立结果，第二条以第一条成功后的地块为输入 ----
WorldTileCoordinate sameCell = new(14, 14);
runtime.TryPlaceTile(sameCell, 1, 0);
_ = queue.DrainResults();
Frame(17, TileFrame(0, 14, 14, 0));
Frame(17, TileFrame(1, 14, 14, 1));
Tick(7);
IReadOnlyList<WorldInputResult> pair = queue.DrainResults();
Check(
    "two-operations-on-one-cell-each-get-a-result",
    pair.Count == 2 &&
    pair[0].IsApplied &&
    pair[1].IsApplied &&
    pair[0].IngressSequence < pair[1].IngressSequence,
    $"count={pair.Count} " +
    $"status=[{string.Join(",", pair.Select(static r => r.Status))}] " +
    $"seq=[{string.Join(",", pair.Select(static r => r.IngressSequence))}]");
Check(
    "the-cell-ends-in-the-state-the-second-command-asked-for",
    runtime.TryReadTile(sameCell, out WorldTileState settled) && settled.Active,
    $"active={settled.Active}");

// ---- 6. 队列满：整批延期，恢复后只入队一次 ----
WorldInputRequestQueueComponent small = WorldInputRequestQueue.Require(world);
while (small.Drain().Count > 0)
{
}

// 目标格先放一块地砖：拆空格的请求本身就该被世界拒绝，那会掩盖"延期是否只交一次"。
runtime.TryPlaceTile(new WorldTileCoordinate(20, 20), 1, 0);
Frame(17, TileFrame(0, 20, 20, 0));
// 先塞满容量，让下一条包无处可去。
for (int index = 0; index < small.Capacity; index++)
{
  small.TryEnqueue(new WorldInputRequest(
      default,
      WorldInteractionOperation.ReadTile,
      new WorldTileCoordinate(index, 0),
      0,
      0,
      Tick: 0,
      IngressSequence: index + 1,
      Epoch: epoch));
}

long deferredBefore = coordination.DeferredCount;
_ = queue.DrainResults();
Tick(8);
bool deferred = coordination.DeferredCount > deferredBefore;
int retained = preparation.Candidates.RetainedCount;
int queuedWhileFull = queue.Count;
Check(
    "a-full-queue-defers-the-message-instead-of-half-queuing-it",
    deferred && retained >= 1 && queuedWhileFull == 0,
    $"deferred={coordination.DeferredCount} retained={retained} queued={queuedWhileFull}");
small.Clear();
Tick(9);
Tick(10);
IReadOnlyList<WorldInputResult> recovered = queue.DrainResults();
Check(
    "the-deferred-message-is-handed-over-exactly-once-after-recovery",
    recovered.Count == 1 && recovered[0].IsApplied,
    $"count={recovered.Count} status={(recovered.Count > 0 ? recovered[0].Status.ToString() : "-")}");

// ---- 7. 目标 tick 不符：拒绝而不是跨 tick 生效 ----
WorldTileCoordinate staleCell = new(30, 30);
Frame(17, TileFrame(1, 30, 30, 1));
Tick(12);
_ = queue.DrainResults();
queue.TryEnqueue(new WorldInputRequest(
    default,
    WorldInteractionOperation.PlaceTile,
    staleCell,
    1,
    0,
    Tick: 9,
    IngressSequence: 999,
    Epoch: epoch));
using EcsServerCommandBuffer staleCommands = new();
worldInputs.Update(new EcsServerTickContext(world, 13, 1f / 60f, staleCommands));
IReadOnlyList<WorldInputResult> stale = queue.DrainResults();
Check(
    "a-request-from-another-tick-is-rejected",
    stale.Count == 1 &&
    !stale[0].IsApplied &&
    stale[0].RequestedTick == 9 &&
    stale[0].AppliedTick == 13,
    $"count={stale.Count} applied={stale.Count > 0 && stale[0].IsApplied} " +
    $"requested={stale.FirstOrDefault().RequestedTick} appliedTick={stale.FirstOrDefault().AppliedTick}");

// ---- 8. 包 13：位置在 PlayerInputApply 处提交，同一 tick 的消费者读到 ----
System.Numerics.Vector2 movedTo = new(320f, 320f);
_ = DrainOutbound(world);
committedFacts.Clear();
Frame(13, EncodePlayerControls(selectedSlot: 3, movedTo));
Tick(20);
bool positionCommitted =
    TryReadPlayerPosition(world, entities, epoch, out System.Numerics.Vector2 committed) &&
    committed == movedTo;
IReadOnlyList<PlayerInputCommitFact> positionFacts = [.. committedFacts];
Check(
    "packet-13-commits-the-player-position-before-consumers-read-it",
    positionCommitted &&
    positionFacts.Any(static f => f.Kind == PlayerInputRequestKind.SetPosition && f.Succeeded),
    $"committed={committed.X},{committed.Y} expected={movedTo.X},{movedTo.Y} " +
    $"facts={positionFacts.Count}");

// ---- 9. 可接受的包 5：回显来自提交后的权威槽值 ----
// 同一 tick 也推进世界投影。包 5 只改背包：InventorySystem 写进的是容器槽，
// 世界物品广播不得因此多出一条槽号 -1 的包 21。
_ = DrainOutbound(world);
committedFacts.Clear();
Frame(5, EncodeInventorySlot(slot: 2, stack: 7, prefix: 0, itemType: 8));
Tick(21, null, withWorldProjection: true);
IReadOnlyList<OutboundPacketIntent> tickPackets = DrainOutbound(world);
IReadOnlyList<OutboundPacketIntent> acceptedEcho =
    [.. tickPackets.Where(static packet =>
        packet.MessageId == GameCommunicationAdapter.SyncEquipmentMessageId)];
IReadOnlyList<OutboundPacketIntent> slotWorldPackets =
    [.. tickPackets.Where(static packet =>
        packet.MessageId is GameCommunicationAdapter.SyncItemMessageId
            or ItemOwnerMessageId
            or GameCommunicationAdapter.SyncItemDespawnMessageId)];
IReadOnlyList<PlayerInputCommitFact> slotFacts = [.. committedFacts];
Check(
    "a-committed-slot-produces-an-authoritative-echo",
    acceptedEcho.Count == 1 &&
    acceptedEcho[0].MessageId == GameCommunicationAdapter.SyncEquipmentMessageId &&
    ReadInt16(acceptedEcho[0].Payload.Span, 3) == 7 &&
    ReadInt16(acceptedEcho[0].Payload.Span, 1) == 2 &&
    slotFacts.Any(static f => f.Kind == PlayerInputRequestKind.SetInventorySlot && f.Succeeded),
    $"echoes={acceptedEcho.Count} " +
    $"stack={(acceptedEcho.Count > 0 ? ReadInt16(acceptedEcho[0].Payload.Span, 3) : -1)} " +
    $"facts={slotFacts.Count}");

Check(
    "a-backpack-write-emits-no-world-item-broadcast",
    slotWorldPackets.Count == 0 && worldItems.WorldCount == 0,
    $"worldPackets=[{string.Join(",", slotWorldPackets.Select(static p => p.MessageId))}] " +
    $"worldItems={worldItems.WorldCount}");

// ---- 10. 会被库存规则拒绝的包 5：零回显 ----
_ = DrainOutbound(world);
committedFacts.Clear();
Frame(5, EncodeInventorySlot(slot: 900, stack: 7, prefix: 0, itemType: 8));
Tick(22);
IReadOnlyList<OutboundPacketIntent> rejectedEcho = DrainOutbound(world);
IReadOnlyList<PlayerInputCommitFact> rejectedFacts = [.. committedFacts];
Check(
    "a-rejected-slot-produces-no-echo-and-records-an-internal-reason",
    rejectedEcho.Count == 0 &&
    rejectedFacts.Count == 1 &&
    !rejectedFacts[0].Succeeded &&
    rejectedFacts[0].Failure == InventoryTransferFailure.InvalidSlot,
    $"echoes={rejectedEcho.Count} facts={rejectedFacts.Count} " +
    $"failure={(rejectedFacts.Count > 0 ? rejectedFacts[0].Failure.ToString() : "-")}");

// ---- 11. 回显修订取来源入站序号，不是固定 Initial ----
// 入站序号由队列自己分配（含 Open/Close 事件），因此这里比对的是提交事实记下的那一个，
// 而不是测试本地发送计数：能对上事实，就说明回执可以追溯回具体那条消息。
long sourceIngressSequence = slotFacts.Count > 0 ? slotFacts[0].IngressSequence : -1;
Check(
    "the-echo-revision-follows-the-source-ingress-sequence",
    acceptedEcho.Count == 1 &&
    sourceIngressSequence > CommitVersion.Initial.Value &&
    acceptedEcho[0].CommitVersion.Value == sourceIngressSequence,
    $"revision={(acceptedEcho.Count > 0 ? acceptedEcho[0].CommitVersion.Value : -1)} " +
    $"factSequence={sourceIngressSequence}");

// ---- 12. 成功事实带提交后的槽值，拒绝事实带内部原因 ----
Check(
    "commit-facts-carry-the-committed-slot-value",
    slotFacts.Count == 1 &&
    slotFacts[0].Succeeded &&
    slotFacts[0].Slot == 2 &&
    slotFacts[0].Stack == 7 &&
    slotFacts[0].ItemType == 8,
    $"slot={(slotFacts.Count > 0 ? slotFacts[0].Slot : -1)} " +
    $"stack={(slotFacts.Count > 0 ? slotFacts[0].Stack : -1)} " +
    $"type={(slotFacts.Count > 0 ? slotFacts[0].ItemType : -1)}");


// ---- 13. B4：包 21 的创建在 ItemTick 取快照之前提交 ----
// 世界槽 400 表示"新建"：真正分配的槽号由 ItemStore 决定，因此断言从快照里找回那条记录。
System.Numerics.Vector2 nearItem = new(200f, 200f);
Frame(13, EncodePlayerControls(selectedSlot: 3, nearItem));
Tick(30);
_ = itemInputs.DrainResults();
worldItems.DrainMutations();
Frame(21, EncodeWorldItem(slot: 400, nearItem, stack: 3, itemType: 8));
Tick(31);
IReadOnlyList<ItemInputResult> created = itemInputs.DrainResults();
ItemState[] snapshot = worldItems.SnapshotItems();
short createdSlot = -1;
for (int index = 0; index < snapshot.Length; index++)
{
  if (snapshot[index].Item.Quantity == 3 && snapshot[index].Position == nearItem)
  {
    createdSlot = snapshot[index].Slot;
  }
}

Check(
    "packet-21-commits-the-world-item-before-the-item-tick-snapshot",
    created.Count == 1 && created.Count > 0 && created[0].Applied && createdSlot >= 0,
    $"applied={created.Count > 0 && created[0].Applied} slot={createdSlot} " +
    $"rejection={(created.Count > 0 ? created[0].Rejection ?? "-" : "-")}");

// ---- 14. B4：包 39 释放与包 151 移除同样先于 ItemTick ----
Frame(39, EncodeWorldItemRelease(slot: createdSlot));
Tick(32);
IReadOnlyList<ItemInputResult> released = itemInputs.DrainResults();
bool reservationCleared =
    worldItems.TryGet(createdSlot, out ItemState? releasedItem) && releasedItem is not null &&
    releasedItem.ReservedFor is null;
Check(
    "packet-39-clears-the-reservation-before-the-item-tick",
    released.Count == 1 && released.Count > 0 && released[0].Applied && reservationCleared,
    $"applied={released.Count > 0 && released[0].Applied} cleared={reservationCleared} " +
    $"rejection={(released.Count > 0 ? released[0].Rejection ?? "-" : "-")}");

Frame(151, EncodeWorldItemRetirement(slot: createdSlot));
Tick(33);
IReadOnlyList<ItemInputResult> retired = itemInputs.DrainResults();
bool retiredGone = !worldItems.TryGet(createdSlot, out _);
Check(
    "packet-151-removes-the-item-before-the-item-tick",
    retired.Count == 1 && retired.Count > 0 && retired[0].Applied && retiredGone,
    $"applied={retired.Count > 0 && retired[0].Applied} gone={retiredGone} " +
    $"rejection={(retired.Count > 0 ? retired[0].Rejection ?? "-" : "-")}");

// ---- 15. B4：包序决定距离判定 ----
// 同一批里"物品请求在前、移动在后"应被拒（按本批开始位置判距离），
// 反向顺序应通过（移动先提交，物品请求读到新位置）。
System.Numerics.Vector2 farAway = new(4000f, 4000f);
System.Numerics.Vector2 itemPosition = new(600f, 600f);
Frame(13, EncodePlayerControls(selectedSlot: 3, farAway));
Tick(34);
worldItems.TryCreate(8, 2, 0, itemPosition, System.Numerics.Vector2.Zero, null, out ItemState distanceItem);
worldItems.DrainMutations();
_ = itemInputs.DrainResults();

// 先操作、后移动：物品请求的序号早于本批那次位置提交，距离按本批开始（远处）判定。
Frame(21, EncodeWorldItem(slot: 400, itemPosition, stack: 2, itemType: 8));
Frame(13, EncodePlayerControls(selectedSlot: 3, itemPosition));
Tick(35);
IReadOnlyList<ItemInputResult> itemFirst = itemInputs.DrainResults();
Check(
    "an-item-request-that-arrives-before-the-move-is-judged-at-the-batch-start-position",
    itemFirst.Count == 1 && itemFirst.Count > 0 && !itemFirst[0].Applied,
    $"applied={itemFirst.Count > 0 && itemFirst[0].Applied} " +
    $"rejection={(itemFirst.Count > 0 ? itemFirst[0].Rejection ?? "-" : "-")}");

// 先移动、后操作：移动已提交，物品请求读到新位置，应通过。
_ = itemInputs.DrainResults();
Frame(13, EncodePlayerControls(selectedSlot: 3, farAway));
Frame(13, EncodePlayerControls(selectedSlot: 3, itemPosition));
Tick(36);
Frame(21, EncodeWorldItem(slot: 400, itemPosition, stack: 2, itemType: 8));
Tick(37);
IReadOnlyList<ItemInputResult> moveFirst = itemInputs.DrainResults();
Check(
    "the-same-pair-in-the-other-order-is-accepted",
    moveFirst.Count == 1 && moveFirst.Count > 0 && moveFirst[0].Applied,
    $"applied={moveFirst.Count > 0 && moveFirst[0].Applied} " +
    $"rejection={(moveFirst.Count > 0 ? moveFirst[0].Rejection ?? "-" : "-")}");



// ---- 16. B3：同格"拆后放"恢复原值时，掉落仍按操作事实逐条派发 ----
// 关键点不是最终地块值，而是那次拆除产生的掉落不能被坐标合并吞掉；
// 反过来，地块变更本身不再携带掉落，净变更为零时连包 20 都不发。
WorldTileCoordinate dropCell = new(16, 16);
runtime.TryPlaceTile(dropCell, 1, 0);
worldItems.DrainMutations();
_ = itemInputs.DrainResults();
_ = worldItems.DrainMutations();
// 先把初始化用的地块变更投影并排空，本段只看"拆后放"这一对操作。
worldProjection.Update(new EcsServerTickContext(world, 39, 1f / 60f));
_ = DrainOutbound(world);

_ = queue.DrainResults();
_ = WorldDropFactQueue.Require(world).Drain();
Frame(17, TileFrame(0, 16, 16, 0));
Frame(17, TileFrame(1, 16, 16, 1));
Tick(40);
IReadOnlyList<WorldInputResult> dropOps = queue.DrainResults();
ItemRequestQueueComponent itemQueue = ItemRequestQueue.Require(world);
_ = itemQueue.Drain();
_ = DrainOutbound(world);
worldProjection.Update(new EcsServerTickContext(world, 41, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> restoredPackets = DrainOutbound(world);
IReadOnlyList<ItemRequest> pendingDrops = itemQueue.Drain();
int dropRequests = 0;
for (int index = 0; index < pendingDrops.Count; index++)
{
  if (pendingDrops[index].Kind == ItemRequestKind.Create && pendingDrops[index].Slot == -1)
  {
    dropRequests++;
  }
}

WorldInputResult breakReceipt = dropOps.Count == 2 ? dropOps[0] : default;
WorldInputResult placeReceipt = dropOps.Count == 2 ? dropOps[1] : default;
Check(
    "a-restored-tile-reports-exactly-one-drop",
    runtime.TryReadTile(dropCell, out WorldTileState restored) && restored.Active &&
    dropOps.Count == 2 &&
    breakReceipt.IsApplied && placeReceipt.IsApplied &&
    breakReceipt.DropItemType == 3 && breakReceipt.DropStack == 1 &&
    placeReceipt.DropItemType == 0 && placeReceipt.DropStack == 0 &&
    dropRequests == 1,
    $"active={restored.Active} ops={dropOps.Count} dropRequests={dropRequests} " +
    $"opDrops=[{string.Join(",", dropOps.Select(static r => $"{r.DropItemType}x{r.DropStack}"))}]");

Check(
    "a-net-zero-tile-change-keeps-the-area-packet-at-zero",
    restoredPackets.Count == 0,
    $"packets=[{string.Join(",", restoredPackets.Select(static p => p.MessageId))}]");

// 内部创建请求到下一次 ItemRequestCommit 才落地，而且只落一次。
int dropsBeforeCommit = 0;
foreach (ItemState item in worldItems.SnapshotItems())
{
  if ((int)item.Item.ItemId == 3 && item.Item.Quantity == 1)
  {
    dropsBeforeCommit++;
  }
}

// 把刚才取出来点数的创建请求放回队列：它们本来就还在等下一次后置提交。
for (int index = 0; index < pendingDrops.Count; index++)
{
  itemQueue.Enqueue(pendingDrops[index]);
}

// 投影在下一 tick 再跑一次，不能因此多出一条创建请求。
worldProjection.Update(new EcsServerTickContext(world, 42, 1f / 60f));
int duplicateRequests = itemQueue.Count - pendingDrops.Count;
itemOwner.Update(new EcsServerTickContext(world, 43, 1f / 60f));
int droppedStacks = 0;
ItemState[] afterDropCommit = worldItems.SnapshotItems();
for (int index = 0; index < afterDropCommit.Length; index++)
{
  if ((int)afterDropCommit[index].Item.ItemId == 3 &&
      afterDropCommit[index].Item.Quantity == 1)
  {
    droppedStacks++;
  }
}

itemOwner.Update(new EcsServerTickContext(world, 44, 1f / 60f));
int droppedStacksAgain = 0;
foreach (ItemState item in worldItems.SnapshotItems())
{
  if ((int)item.Item.ItemId == 3 && item.Item.Quantity == 1)
  {
    droppedStacksAgain++;
  }
}

Check(
    "the-drop-lands-once-on-the-next-item-commit-and-never-again",
    dropsBeforeCommit == 0 &&
    duplicateRequests == 0 &&
    droppedStacks == 1 &&
    droppedStacksAgain == 1,
    $"before={dropsBeforeCommit} extraRequests={duplicateRequests} " +
    $"committed={droppedStacks} again={droppedStacksAgain}");

// 拒绝拆除：零掉落、零回执增量。
_ = queue.DrainResults();
_ = WorldDropFactQueue.Require(world).Drain();
WorldTileCoordinate emptyCell = new(40, 40);
runtime.TryBreakTile(emptyCell);
Frame(17, TileFrame(0, 40, 40, 0));
Tick(45);
IReadOnlyList<WorldInputResult> rejectedBreak = queue.DrainResults();
IReadOnlyList<WorldDropFact> rejectedDrops = WorldDropFactQueue.Require(world).Drain();
Check(
    "a-rejected-break-produces-no-drop",
    rejectedBreak.Count == 1 &&
    !rejectedBreak[0].IsApplied &&
    rejectedBreak[0].DropItemType == 0 &&
    rejectedDrops.Count == 0,
    $"count={rejectedBreak.Count} applied={rejectedBreak.Count > 0 && rejectedBreak[0].IsApplied} " +
    $"drops={rejectedDrops.Count}");

// ---- 16b. 第 1 组：世界槽变更按种类逐条出门，容器改址不出门 ----
// 先把之前几个 tick 遗留的地块变更排空，让本段只看物品包。
worldProjection.Update(new EcsServerTickContext(world, 58, 1f / 60f));
_ = DrainOutbound(world);
_ = worldItems.DrainMutations();

System.Numerics.Vector2 pickupPosition = new(500f, 500f);
bool pickupSpawned = worldItems.TryCreate(
    8,
    5,
    0,
    pickupPosition,
    System.Numerics.Vector2.Zero,
    null,
    out ItemState pickupItem);
worldProjection.Update(new EcsServerTickContext(world, 59, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> spawnPackets = DrainOutbound(world);
Check(
    "a-created-world-item-broadcasts-packet-21-on-its-real-slot",
    pickupSpawned &&
    spawnPackets.Count == 1 &&
    spawnPackets[0].MessageId == GameCommunicationAdapter.SyncItemMessageId &&
    ReadInt16(spawnPackets[0].Payload.Span, 0) == pickupItem.Slot &&
    ReadInt16(spawnPackets[0].Payload.Span, 18) == 5,
    $"packets=[{string.Join(",", spawnPackets.Select(static p => p.MessageId))}] " +
    $"slot={(spawnPackets.Count > 0 ? ReadInt16(spawnPackets[0].Payload.Span, 0) : -1)} " +
    $"stack={(spawnPackets.Count > 0 ? ReadInt16(spawnPackets[0].Payload.Span, 18) : -1)}");

// 双态转移前后的总量必须相等：下面几次改址只在世界槽与容器槽之间搬，不新增、不销毁。
int quantityBefore = worldItems.TotalWorldQuantity() + worldItems.TotalContainerQuantity();
ItemContainerAddress bagAddress = new(Container: 1, Slot: 0);
bool pickedPartially = worldItems.TryTransferToContainer(
    pickupItem.Slot,
    epoch,
    bagAddress,
    quantity: 2,
    out ItemState? remainingInSlot,
    out ItemState? storedInBag);
worldProjection.Update(new EcsServerTickContext(world, 60, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> partialPackets = DrainOutbound(world);
bool containerQueryable =
    worldItems.TryGetContained(bagAddress, out ItemState? contained) &&
    contained is not null &&
    contained.Item.Quantity == 2;
Check(
    "a-partial-pickup-broadcasts-the-remaining-quantity-on-the-original-slot",
    pickedPartially &&
    partialPackets.Count == 1 &&
    partialPackets[0].MessageId == GameCommunicationAdapter.SyncItemMessageId &&
    ReadInt16(partialPackets[0].Payload.Span, 0) == pickupItem.Slot &&
    ReadInt16(partialPackets[0].Payload.Span, 18) == 3 &&
    remainingInSlot is not null &&
    remainingInSlot.Item.Quantity == 3 &&
    containerQueryable,
    $"packets=[{string.Join(",", partialPackets.Select(static p => p.MessageId))}] " +
    $"stack={(partialPackets.Count > 0 ? ReadInt16(partialPackets[0].Payload.Span, 18) : -1)} " +
    $"remaining={remainingInSlot?.Item.Quantity ?? -1} contained={containerQueryable}");

bool pickedFully = worldItems.TryTransferToContainer(
    pickupItem.Slot,
    epoch,
    new ItemContainerAddress(Container: 1, Slot: 1),
    quantity: 3,
    out ItemState? retiredSlot,
    out ItemState? storedElsewhere);
worldProjection.Update(new EcsServerTickContext(world, 61, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> retirePackets = DrainOutbound(world);
Check(
    "a-full-pickup-broadcasts-packet-151-on-the-original-slot",
    pickedFully &&
    retirePackets.Count == 1 &&
    retirePackets[0].MessageId == GameCommunicationAdapter.SyncItemDespawnMessageId &&
    ReadInt16(retirePackets[0].Payload.Span, 0) == pickupItem.Slot &&
    retiredSlot is not null &&
    storedElsewhere is not null,
    $"packets=[{string.Join(",", retirePackets.Select(static p => p.MessageId))}] " +
    $"slot={(retirePackets.Count > 0 ? ReadInt16(retirePackets[0].Payload.Span, 0) : -1)}");

bool releasedToWorld = worldItems.TryTransferToWorld(
    bagAddress,
    new System.Numerics.Vector2(600f, 600f),
    System.Numerics.Vector2.Zero,
    noGrabDelay: 0,
    out ItemState? releasedContainer,
    out ItemState? spawnedBack);
worldProjection.Update(new EcsServerTickContext(world, 62, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> backPackets = DrainOutbound(world);
Check(
    "a-container-to-world-transfer-broadcasts-packet-21-on-the-new-slot",
    releasedToWorld &&
    backPackets.Count == 1 &&
    backPackets[0].MessageId == GameCommunicationAdapter.SyncItemMessageId &&
    spawnedBack is not null &&
    spawnedBack.IsEmbodied &&
    ReadInt16(backPackets[0].Payload.Span, 0) == spawnedBack.Slot,
    $"packets=[{string.Join(",", backPackets.Select(static p => p.MessageId))}] " +
    $"slot={(backPackets.Count > 0 ? ReadInt16(backPackets[0].Payload.Span, 0) : -1)}");

bool reservedAgain = spawnedBack is not null && worldItems.TryReserve(spawnedBack.Slot, epoch);
worldProjection.Update(new EcsServerTickContext(world, 63, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> ownerPackets = DrainOutbound(world);
Check(
    "a-reservation-change-broadcasts-packet-22-on-the-real-slot",
    reservedAgain &&
    ownerPackets.Count == 1 &&
    ownerPackets[0].MessageId == ItemOwnerMessageId &&
    spawnedBack is not null &&
    ReadInt16(ownerPackets[0].Payload.Span, 0) == spawnedBack.Slot,
    $"packets=[{string.Join(",", ownerPackets.Select(static p => p.MessageId))}] " +
    $"slot={(ownerPackets.Count > 0 ? ReadInt16(ownerPackets[0].Payload.Span, 0) : -1)}");

worldProjection.Update(new EcsServerTickContext(world, 64, 1f / 60f));
IReadOnlyList<OutboundPacketIntent> repeated = DrainOutbound(world);
short[] broadcastSlots =
[
    .. spawnPackets.Select(static p => ReadInt16(p.Payload.Span, 0)),
    .. partialPackets.Select(static p => ReadInt16(p.Payload.Span, 0)),
    .. retirePackets.Select(static p => ReadInt16(p.Payload.Span, 0)),
    .. backPackets.Select(static p => ReadInt16(p.Payload.Span, 0)),
    .. ownerPackets.Select(static p => ReadInt16(p.Payload.Span, 0)),
];
bool slotsInRange = broadcastSlots.All(
    static slot => slot >= 0 && slot < ItemStore.SlotCount);
int quantityAfter = worldItems.TotalWorldQuantity() + worldItems.TotalContainerQuantity();
Check(
    "a-second-projection-repeats-nothing-and-slots-stay-inside-the-world-slot-range",
    repeated.Count == 0 && slotsInRange && quantityAfter == quantityBefore,
    $"repeated={repeated.Count} slots=[{string.Join(",", broadcastSlots)}] " +
    $"before={quantityBefore} after={quantityAfter}");


// ---- 17. B3：两个会话争用同一格，结果按 IngressSequence 裁决 ----
// 第二个会话先握手进 Active，然后两个会话对同一格各发一条相反的请求。
// 先到的那条先提交，后到的那条看到的是前者成功后的地块——因此"谁先到"会改变成败。
SessionEpoch rivalEpoch = SessionEpoch.Create(21);
ingress.TryOpen(rivalEpoch);
FrameOn(rivalEpoch, 1, EncodeTerrariaString("Terraria319"));
FrameOn(rivalEpoch, 6, []);
FrameOn(rivalEpoch, 8, new byte[9]);
FrameOn(rivalEpoch, 12, [0]);
Tick(50);
Tick(51);
Check(
    "the-second-session-reaches-active",
    TryStage(world, rivalEpoch, out CommunicationSessionStage rivalStage) &&
    rivalStage == CommunicationSessionStage.Active,
    $"stage={rivalStage}");

WorldTileCoordinate contested = new(24, 24);
_ = queue.DrainResults();

// 顺序一：第一个会话放，第二个会话也放。第二条应被拒绝（格子已占用）。
runtime.TryBreakTile(contested);
FrameOn(epoch, 17, TileFrame(1, 24, 24, 1));
FrameOn(rivalEpoch, 17, TileFrame(1, 24, 24, 1));
Tick(52);
IReadOnlyList<WorldInputResult> placeFirst = queue.DrainResults();
Check(
    "the-earlier-arrival-wins-the-contested-cell",
    placeFirst.Count == 2 &&
    placeFirst[0].IsApplied && !placeFirst[1].IsApplied &&
    placeFirst[0].Epoch == epoch && placeFirst[1].Epoch == rivalEpoch &&
    placeFirst[0].IngressSequence < placeFirst[1].IngressSequence,
    $"count={placeFirst.Count} " +
    $"status=[{string.Join(",", placeFirst.Select(static r => r.Status))}] " +
    $"epochs=[{string.Join(",", placeFirst.Select(static r => r.Epoch.Value))}]");

// 顺序二：反转到达顺序，赢家随之改变——证明裁决用的是全局入站序号而不是会话查询顺序。
WorldTileCoordinate contestedReversed = new(26, 26);
runtime.TryBreakTile(contestedReversed);
FrameOn(rivalEpoch, 17, TileFrame(1, 26, 26, 1));
FrameOn(epoch, 17, TileFrame(1, 26, 26, 1));
Tick(53);
IReadOnlyList<WorldInputResult> placeReversed = queue.DrainResults();
Check(
    "reversing-the-arrival-order-changes-the-winner",
    placeReversed.Count == 2 &&
    placeReversed[0].IsApplied && !placeReversed[1].IsApplied &&
    placeReversed[0].Epoch == rivalEpoch && placeReversed[1].Epoch == epoch &&
    placeReversed[0].IngressSequence < placeReversed[1].IngressSequence,
    $"count={placeReversed.Count} " +
    $"status=[{string.Join(",", placeReversed.Select(static r => r.Status))}] " +
    $"epochs=[{string.Join(",", placeReversed.Select(static r => r.Epoch.Value))}]");

// ---- 19. 第 3 组：外部路径不构造实体请求/结果，内部路径用局部结果派发掉落 ----
// (a) 合法实体读格：返回实际地块、请求 ID 和 tick，并消费一次请求。
WorldTileCoordinate readCell = new(50, 50);
runtime.TryPlaceTile(readCell, 1, 0);
worldProjection.Update(new EcsServerTickContext(world, 80, 1f / 60f));
_ = DrainOutbound(world);
Arch.Core.Entity readerEntity = CreateWorldActor(
    world, entities, WorldInteractionPermission.ReadTile, out _);
world.Add(readerEntity, WorldInteractionRequestComponent.ReadTile(7, 81, readCell));
world.Add(readerEntity, new WorldInteractionResultComponent());
_ = WorldDropFactQueue.Require(world).Drain();
interactions.Update(new EcsServerTickContext(world, 81, 1f / 60f));
WorldInteractionResultComponent readResult = world.Get<WorldInteractionResultComponent>(readerEntity);
WorldInteractionRequestComponent readRequest = world.Get<WorldInteractionRequestComponent>(readerEntity);
Check(
    "a-legal-entity-tile-read-returns-the-tile-request-id-and-tick",
    readResult.Status == WorldInteractionResultStatus.Succeeded &&
    readResult.Tile.Active &&
    readResult.Tile.Type == 1 &&
    readResult.RequestId == 7 &&
    readResult.Tick == 81 &&
    !readRequest.IsPending &&
    WorldDropFactQueue.Require(world).Drain().Count == 0,
    $"status={readResult.Status} tile={readResult.Tile.Type} id={readResult.RequestId} " +
    $"tick={readResult.Tick} pending={readRequest.IsPending}");

// (b) 连续处理：拆除 -> 读格 -> 拒绝。后一次绝不继承前一次的掉落。
WorldTileCoordinate chained = new(52, 52);
runtime.TryPlaceTile(chained, 1, 0);
worldProjection.Update(new EcsServerTickContext(world, 82, 1f / 60f));
_ = DrainOutbound(world);
_ = WorldDropFactQueue.Require(world).Drain();
Arch.Core.Entity chopper = CreateWorldActor(
    world, entities,
    WorldInteractionPermission.ReadTile | WorldInteractionPermission.BreakTile,
    out _);
world.Add(chopper, WorldInteractionRequestComponent.BreakTile(8, 83, chained));
world.Add(chopper, new WorldInteractionResultComponent());
interactions.Update(new EcsServerTickContext(world, 83, 1f / 60f));
IReadOnlyList<WorldDropFact> breakDrops = WorldDropFactQueue.Require(world).Drain();
WorldInteractionResultComponent breakResult = world.Get<WorldInteractionResultComponent>(chopper);
world.Get<WorldInteractionRequestComponent>(chopper).MarkConsumed();
world.Set(chopper, WorldInteractionRequestComponent.ReadTile(9, 84, chained));
interactions.Update(new EcsServerTickContext(world, 84, 1f / 60f));
WorldInteractionResultComponent readAfterBreak =
    world.Get<WorldInteractionResultComponent>(chopper);
IReadOnlyList<WorldDropFact> readDrops = WorldDropFactQueue.Require(world).Drain();
world.Set(chopper, WorldInteractionRequestComponent.PlaceTile(10, 85, chained, 1, 0));
interactions.Update(new EcsServerTickContext(world, 85, 1f / 60f));
WorldInteractionResultComponent rejectedAfterRead =
    world.Get<WorldInteractionResultComponent>(chopper);
IReadOnlyList<WorldDropFact> chainedRejectedDrops = WorldDropFactQueue.Require(world).Drain();
Check(
    "a-later-request-never-inherits-the-earlier-request-s-drop",
    breakResult.Status == WorldInteractionResultStatus.Succeeded &&
    breakDrops.Count == 1 &&
    breakDrops[0].ItemType == 3 &&
    breakDrops[0].Stack == 1 &&
    readAfterBreak.Status == WorldInteractionResultStatus.Succeeded &&
    readDrops.Count == 0 &&
    rejectedAfterRead.Status == WorldInteractionResultStatus.Rejected &&
    chainedRejectedDrops.Count == 0,
    $"breakDrops={breakDrops.Count} readDrops={readDrops.Count} " +
    $"rejectedDrops={chainedRejectedDrops.Count} readStatus={readAfterBreak.Status} " +
    $"placeStatus={rejectedAfterRead.Status}");

// (c) 外部路径的四种拒绝：非本 tick、失效玩家、权限不足、不支持的外部操作。
_ = queue.DrainResults();
_ = WorldDropFactQueue.Require(world).Drain();
WorldTileCoordinate guarded = new(54, 54);
runtime.TryPlaceTile(guarded, 1, 0);
worldProjection.Update(new EcsServerTickContext(world, 86, 1f / 60f));
_ = DrainOutbound(world);
_ = WorldDropFactQueue.Require(world).Drain();
Arch.Core.Entity permissionless = CreateWorldActor(
    world, entities, WorldInteractionPermission.ReadTile, out EntityRuntimeHandle permissionlessHandle);
_ = permissionless;
_ = TryReadSessionPlayer(world, epoch, out EntityRuntimeHandle playerHandle);
WorldInputRequestQueueComponent inputQueue = WorldInputRequestQueue.Require(world);
inputQueue.TryEnqueue(new WorldInputRequest(
    playerHandle, WorldInteractionOperation.BreakTile, guarded, 0, 0,
    Tick: 79, IngressSequence: 900, Epoch: epoch));
inputQueue.TryEnqueue(new WorldInputRequest(
    default, WorldInteractionOperation.BreakTile, guarded, 0, 0,
    Tick: 87, IngressSequence: 901, Epoch: epoch));
inputQueue.TryEnqueue(new WorldInputRequest(
    permissionlessHandle, WorldInteractionOperation.BreakTile, guarded, 0, 0,
    Tick: 87, IngressSequence: 902, Epoch: epoch));
inputQueue.TryEnqueue(new WorldInputRequest(
    playerHandle, WorldInteractionOperation.ReadTile, guarded, 0, 0,
    Tick: 87, IngressSequence: 903, Epoch: epoch));
worldInputs.Update(new EcsServerTickContext(world, 87, 1f / 60f));
IReadOnlyList<WorldInputResult> refusals = queue.DrainResults();
IReadOnlyList<WorldDropFact> refusedDrops = WorldDropFactQueue.Require(world).Drain();
bool guardedStillPlaced =
    runtime.TryReadTile(guarded, out WorldTileState guardedTile) && guardedTile.Active;
Check(
    "each-external-refusal-keeps-its-own-reason-and-changes-nothing",
    refusals.Count == 4 &&
    !refusals[0].IsApplied && refusals[0].Failure ==
        "The world input does not belong to the current server tick." &&
    !refusals[1].IsApplied && refusals[1].Failure ==
        "The requesting player is no longer alive in this world." &&
    !refusals[2].IsApplied && refusals[2].Failure ==
        "The entity does not have permission for the requested world operation." &&
    !refusals[3].IsApplied && refusals[3].Failure ==
        "The requested world operation is not supported." &&
    refusedDrops.Count == 0 &&
    guardedStillPlaced,
    $"count={refusals.Count} reasons=[{string.Join(" | ", refusals.Select(static r => r.Failure ?? "-"))}] " +
    $"drops={refusedDrops.Count} placed={guardedStillPlaced}");

// (d) 畸形请求：负序号、负 tick 在写入地块之前就抛。
bool negativeRejected = false;
bool negativeTickRejected = false;
WorldTileCoordinate malformed = new(56, 56);
runtime.TryPlaceTile(malformed, 1, 0);
worldProjection.Update(new EcsServerTickContext(world, 88, 1f / 60f));
_ = DrainOutbound(world);
_ = WorldDropFactQueue.Require(world).Drain();
_ = queue.DrainResults();
inputQueue.TryEnqueue(new WorldInputRequest(
    playerHandle, WorldInteractionOperation.BreakTile, malformed, 0, 0,
    Tick: 89, IngressSequence: -1, Epoch: epoch));
try
{
  worldInputs.Update(new EcsServerTickContext(world, 89, 1f / 60f));
}
catch (ArgumentOutOfRangeException)
{
  negativeRejected = true;
}

inputQueue.TryEnqueue(new WorldInputRequest(
    playerHandle, WorldInteractionOperation.BreakTile, malformed, 0, 0,
    Tick: -1, IngressSequence: 904, Epoch: epoch));
try
{
  worldInputs.Update(new EcsServerTickContext(world, 90, 1f / 60f));
}
catch (ArgumentOutOfRangeException)
{
  negativeTickRejected = true;
}

bool malformedUntouched =
    runtime.TryReadTile(malformed, out WorldTileState malformedTile) && malformedTile.Active;
Check(
    "a-negative-sequence-or-tick-throws-before-any-tile-write",
    negativeRejected && negativeTickRejected && malformedUntouched &&
    WorldDropFactQueue.Require(world).Drain().Count == 0,
    $"sequence={negativeRejected} tick={negativeTickRejected} untouched={malformedUntouched}");


// ---- 20. 第 4 组：前置与后置入口共用同一份五种操作分派 ----
// A. 后置入口（ItemRequestCommit）打到一套独立存储上：五种操作各一次。
ItemStore backStore = new();
ItemSystem backOwner = new(world, backStore);
ItemRequestQueueComponent internalRequests = ItemRequestQueue.Require(world);
System.Numerics.Vector2 backOrigin = new(100f, 100f);
backStore.TryCreate(8, 5, 0, backOrigin, System.Numerics.Vector2.Zero, null, out ItemState backUpdate);
backStore.TryCreate(8, 5, 0, backOrigin, System.Numerics.Vector2.Zero, epoch, out ItemState backRelease);
backStore.TryCreate(8, 4, 0, backOrigin, System.Numerics.Vector2.Zero, null, out ItemState backRetire);
backStore.TryCreate(8, 9, 0, backOrigin, System.Numerics.Vector2.Zero, epoch, out ItemState backConsume);
backStore.DrainMutations();
int receiptsBeforeInternal = itemInputs.ResultCount;
internalRequests.Enqueue(new ItemRequest(
    ItemRequestKind.Update, backUpdate.Slot, epoch,
    ItemType: 8, Stack: 3, Prefix: 0,
    Position: new System.Numerics.Vector2(110f, 110f)));
internalRequests.Enqueue(new ItemRequest(ItemRequestKind.Release, backRelease.Slot, epoch));
internalRequests.Enqueue(new ItemRequest(ItemRequestKind.Retire, backRetire.Slot, epoch));
internalRequests.Enqueue(new ItemRequest(
    ItemRequestKind.Consume, backConsume.Slot, epoch, Stack: 2));
internalRequests.Enqueue(new ItemRequest(
    ItemRequestKind.Create, -1, epoch,
    ItemType: 8, Stack: 7, Prefix: 0,
    Position: new System.Numerics.Vector2(120f, 120f),
    ReservedFor: epoch));
backOwner.Update(new EcsServerTickContext(world, 91, 1f / 60f));
bool backUpdateApplied =
    backStore.TryGet(backUpdate.Slot, out ItemState? backUpdatedItem) &&
    backUpdatedItem is not null &&
    backUpdatedItem.Item.Quantity == 3 &&
    backUpdatedItem.Position == new System.Numerics.Vector2(110f, 110f);
bool backReleaseApplied =
    backStore.TryGet(backRelease.Slot, out ItemState? backReleasedItem) &&
    backReleasedItem is not null &&
    backReleasedItem.ReservedFor is null;
// 退役后同一槽号可能被本次的 Create 重新占用，所以比对记录身份而不是"槽号查不到"。
bool backRetireApplied =
    !backStore.TryGet(backRetire.Slot, out ItemState? afterBackRetire) ||
    afterBackRetire is null ||
    afterBackRetire.Revision != backRetire.Revision;
bool backConsumeApplied =
    backStore.TryGet(backConsume.Slot, out ItemState? backConsumedItem) &&
    backConsumedItem is not null &&
    backConsumedItem.Item.Quantity == 7;
ItemState? backCreated = null;
foreach (ItemState item in backStore.SnapshotItems())
{
  if (item.Position == new System.Numerics.Vector2(120f, 120f))
  {
    backCreated = item;
  }
}

Check(
    "the-commit-entry-applies-all-five-item-operations",
    backUpdateApplied && backReleaseApplied && backRetireApplied && backConsumeApplied &&
    backCreated is not null &&
    backCreated.Item.Quantity == 7 &&
    backCreated.ReservedFor == epoch &&
    itemInputs.ResultCount == receiptsBeforeInternal,
    $"update={backUpdateApplied} release={backReleaseApplied} retire={backRetireApplied} " +
    $"consume={backConsumeApplied} created={backCreated?.Item.Quantity ?? -1} " +
    $"externalReceipts={itemInputs.ResultCount - receiptsBeforeInternal}");

// 拒绝后的存储状态：更新通不过时槽值不动。
short rejectedBackSlot = backUpdate.Slot;
internalRequests.Enqueue(new ItemRequest(
    ItemRequestKind.Update, rejectedBackSlot, epoch,
    ItemType: 8, Stack: 99, Prefix: 0, Position: backOrigin));
backOwner.Update(new EcsServerTickContext(world, 92, 1f / 60f));
int rejectedBackStack = BackItemQuantity(backStore, rejectedBackSlot);
Check(
    "a-rejected-commit-request-leaves-the-store-untouched",
    rejectedBackStack == 3,
    $"stack={rejectedBackStack}");

// B. 前置入口（ItemInputApply）打到主存储上：同样五种操作，各自一条完整回执。
_ = itemInputs.DrainResults();
worldItems.DrainMutations();
System.Numerics.Vector2 frontOrigin = new(600f, 600f);
worldItems.TryCreate(8, 5, 0, frontOrigin, System.Numerics.Vector2.Zero, null, out ItemState frontUpdate);
worldItems.TryCreate(8, 4, 0, frontOrigin, System.Numerics.Vector2.Zero, epoch, out ItemState frontRelease);
worldItems.TryCreate(8, 4, 0, frontOrigin, System.Numerics.Vector2.Zero, null, out ItemState frontRetire);
worldItems.TryCreate(8, 9, 0, frontOrigin, System.Numerics.Vector2.Zero, epoch, out ItemState frontConsume);
worldItems.DrainMutations();
long frontSequence = 5000;
void EnqueueFrontItem(ItemRequest request)
{
  itemInputs.TryEnqueueAll(
      [new ItemInputRequest(request, playerHandle, ++frontSequence, TargetTick: 93)]);
}

EnqueueFrontItem(new ItemRequest(
    ItemRequestKind.Create, -1, epoch, ItemType: 8, Stack: 4,
    Position: frontOrigin, ReservedFor: epoch));
EnqueueFrontItem(new ItemRequest(
    ItemRequestKind.Update, frontUpdate.Slot, epoch, ItemType: 8, Stack: 2,
    Position: frontOrigin));
EnqueueFrontItem(new ItemRequest(ItemRequestKind.Release, frontRelease.Slot, epoch));
EnqueueFrontItem(new ItemRequest(ItemRequestKind.Retire, frontRetire.Slot, epoch));
EnqueueFrontItem(new ItemRequest(ItemRequestKind.Consume, frontConsume.Slot, epoch, Stack: 2));
EnqueueFrontItem(new ItemRequest((ItemRequestKind)250, frontUpdate.Slot, epoch));
EnqueueFrontItem(new ItemRequest(
    ItemRequestKind.Update, frontUpdate.Slot, epoch, ItemType: 8, Stack: 99,
    Position: frontOrigin));
itemApply.Update(new EcsServerTickContext(world, 93, 1f / 60f));
IReadOnlyList<ItemInputResult> frontResults = itemInputs.DrainResults();
bool frontUpdateApplied =
    worldItems.TryGet(frontUpdate.Slot, out ItemState? frontUpdatedItem) &&
    frontUpdatedItem is not null &&
    frontUpdatedItem.Item.Quantity == 2;
bool frontReleaseApplied =
    worldItems.TryGet(frontRelease.Slot, out ItemState? frontReleasedItem) &&
    frontReleasedItem is not null &&
    frontReleasedItem.ReservedFor is null;
bool frontRetireApplied =
    !worldItems.TryGet(frontRetire.Slot, out ItemState? afterFrontRetire) ||
    afterFrontRetire is null ||
    afterFrontRetire.Revision != frontRetire.Revision;
bool frontConsumeApplied =
    worldItems.TryGet(frontConsume.Slot, out ItemState? frontConsumedItem) &&
    frontConsumedItem is not null &&
    frontConsumedItem.Item.Quantity == 7;
ItemState? frontCreated = null;
foreach (ItemState item in worldItems.SnapshotItems())
{
  if ((int)item.Item.ItemId == 8 && item.Item.Quantity == 4 && item.ReservedFor == epoch)
  {
    frontCreated = item;
  }
}

bool everyReceiptComplete =
    frontResults.Count == 7 &&
    frontResults[0].IngressSequence == 5001 &&
    frontResults[1].IngressSequence == 5002 &&
    frontResults[0].Kind == ItemRequestKind.Create &&
    frontResults[0].Applied && frontResults[0].Rejection is null &&
    frontResults[0].Epoch == epoch &&
    frontResults[0].Slot == -1 &&
    frontResults[0].TargetTick == 93 &&
    frontResults[0].AppliedTick == 93 &&
    frontResults[1].Applied &&
    frontResults[2].Applied &&
    frontResults[3].Applied &&
    frontResults[4].Applied &&
    !frontResults[5].Applied &&
    frontResults[5].Rejection == "The item request kind is not supported." &&
    !frontResults[6].Applied &&
    frontResults[6].Rejection == "The world rejected the item update.";
Check(
    "the-input-entry-applies-all-five-item-operations-with-one-complete-receipt-each",
    frontUpdateApplied && frontReleaseApplied && frontRetireApplied && frontConsumeApplied &&
    frontCreated is not null &&
    everyReceiptComplete,
    $"update={frontUpdateApplied} release={frontReleaseApplied} retire={frontRetireApplied} " +
    $"consume={frontConsumeApplied} created={frontCreated is not null} " +
    $"receipts={frontResults.Count} " +
    $"rejections=[{string.Join(" | ", frontResults.Select(static r => r.Rejection ?? "-"))}]");


// ---- 21. 第 6 组：包 28 走既有玩法适配器，攻击意图与伤害请求各一条 ----
// 显式提供两个解析器、已登记的攻击定义和有效的活目标；默认选项下同一队列零增量。
_ = world.Create(new CombatAttackIntentQueueComponent());
_ = world.Create(new CombatDamageRequestQueueComponent());
CombatAttackCatalog packetAttacks = new();
CombatAttackId packetAttackId = new("nsslc.player.swing");
packetAttacks.Register(new CombatAttack(
    packetAttackId,
    new DamagePayload(baseDamage: 12, type: DamageType.Melee)));
packetAttacks.Seal();
EntityUuid targetId = EntityUuid.Create();
EntityRuntimeHandle targetHandle = entities.Allocate(targetId);
Arch.Core.Entity targetEntity = world.Create();
world.Add(targetEntity, new EntityIdentityComponent(targetId));
world.Add(targetEntity, new LocationComponent(new System.Numerics.Vector2(640f, 640f)));
world.Add(targetEntity, new ColliderComponent(new System.Numerics.Vector2(16f, 32f)));
world.Add(targetEntity, new LifeComponent(100, 100));
entities.Register(targetHandle, targetEntity);
GameCommunicationAdapter attackingAdapter = new(
    world,
    entities,
    packetAttacks,
    worldItems,
    new GameCommunicationOptions
    {
      NpcResolver = slot => slot == 0 ? targetHandle : null,
      AttackDefinitionResolver = (slot, damage) =>
          slot == 0 && damage > 0 ? packetAttackId : null,
    });
GameCommunicationAdapter defaultAdapter = new(world, entities, packetAttacks, worldItems);
CommunicationSessionComponent attackingSession = new(epoch);
attackingSession.TryAdvance(CommunicationSessionStage.Active);
attackingSession.BindPlayer(playerHandle);
CombatAttackIntentQueueComponent attackIntents = CombatAttackIntentQueue.Require(world);
CombatDamageRequestQueueComponent damageRequests = CombatDamageRequestQueue.Require(world);
_ = attackIntents.Drain(94);
_ = damageRequests.DrainPending();

byte[] packet28 = new byte[10];
BitConverter.GetBytes((short)0).CopyTo(packet28, 0);
BitConverter.GetBytes((short)12).CopyTo(packet28, 2);
BitConverter.GetBytes(1f).CopyTo(packet28, 4);
_ = attackingAdapter.Handle(GameplayPacket(epoch, GameCommunicationAdapter.DamageNpcMessageId, packet28, 7001), attackingSession, 94);
// 先看意图：Drain 会取走这一 tick 的意图，所以要在判定前留存。
IReadOnlyList<CombatAttackIntent> producedIntents = attackIntents.Drain(94);
foreach (CombatAttackIntent intent in producedIntents)
{
  attackIntents.Enqueue(
      intent.Source, intent.Target, intent.DefinitionId, intent.Tick, intent.Cause, intent.Contact);
}

CombatAttackRequestSystem attackRequests = new(world, packetAttacks, entities);
attackRequests.Update(new EcsServerTickContext(world, 94, 1f / 60f));
IReadOnlyList<DamageRequest> producedRequests = damageRequests.DrainPending();
Check(
    "a-legal-packet-28-becomes-one-player-attack-intent-and-one-damage-request",
    producedIntents.Count == 1 &&
    producedIntents[0].Source == playerHandle &&
    producedIntents[0].Target == targetHandle &&
    producedIntents[0].Tick == 94 &&
    producedIntents[0].Cause == DamageCause.PlayerAttack &&
    producedRequests.Count == 1 &&
    producedRequests[0].Source == playerHandle &&
    producedRequests[0].Target == targetHandle &&
    producedRequests[0].Tick == 94 &&
    producedRequests[0].Cause == DamageCause.PlayerAttack,
    $"intents={producedIntents.Count} requests={producedRequests.Count} " +
    $"cause={(producedIntents.Count > 0 ? producedIntents[0].Cause.ToString() : "-")}");

// 默认选项（没有两个解析器）与未知目标：同一队列零增量。
_ = attackIntents.Drain(95);
_ = damageRequests.DrainPending();
_ = defaultAdapter.Handle(GameplayPacket(epoch, GameCommunicationAdapter.DamageNpcMessageId, packet28, 7002), attackingSession, 95);
int defaultIntents = attackIntents.Count;
GameCommunicationAdapter unknownTargetAdapter = new(
    world,
    entities,
    packetAttacks,
    worldItems,
    new GameCommunicationOptions
    {
      NpcResolver = _ => null,
      AttackDefinitionResolver = (_, _) => packetAttackId,
    });
_ = unknownTargetAdapter.Handle(
    GameplayPacket(epoch, GameCommunicationAdapter.DamageNpcMessageId, packet28, 7003),
    attackingSession,
    95);
int unknownIntents = attackIntents.Count;
attackRequests.Update(new EcsServerTickContext(world, 95, 1f / 60f));
IReadOnlyList<DamageRequest> refusedRequests = damageRequests.DrainPending();
Check(
    "default-options-and-an-unknown-target-add-nothing-to-the-queues",
    defaultIntents == 0 && unknownIntents == 0 && refusedRequests.Count == 0,
    $"default={defaultIntents} unknown={unknownIntents} requests={refusedRequests.Count}");


// ---- 22. 第 11 组：两个事实队列共用一次单例查找 ----
VerifySingletonLookup();

void VerifySingletonLookup()
{
  using ArchWorld probeWorld = ArchWorld.Create();

  // 缺失：Require 抛错，世界仍是空的（不留下宿主）。
  bool playerMissingThrows = false;
  try
  {
    _ = PlayerInputCommitFactQueue.Require(probeWorld);
  }
  catch (InvalidOperationException)
  {
    playerMissingThrows = true;
  }

  bool dropMissingThrows = false;
  try
  {
    _ = WorldDropFactQueue.Require(probeWorld);
  }
  catch (InvalidOperationException)
  {
    dropMissingThrows = true;
  }

  int entitiesAfterMissing = CountWorldEntities(probeWorld);
  Check(
      "a-missing-fact-queue-throws-and-leaves-the-world-empty",
      playerMissingThrows && dropMissingThrows && entitiesAfterMissing == 0,
      $"playerThrows={playerMissingThrows} dropThrows={dropMissingThrows} " +
      $"entities={entitiesAfterMissing}");

  // 组合期连续两次 Ensure 返回同一实例，并且只有一个宿主。
  PlayerInputCommitFactQueueComponent firstPlayer = PlayerInputCommitFactQueue.Ensure(probeWorld);
  PlayerInputCommitFactQueueComponent secondPlayer = PlayerInputCommitFactQueue.Ensure(probeWorld);
  WorldDropFactQueueComponent firstDrop = WorldDropFactQueue.Ensure(probeWorld);
  WorldDropFactQueueComponent secondDrop = WorldDropFactQueue.Ensure(probeWorld);
  int playerHosts = CountHosts(probeWorld, new QueryDescription().WithAll<PlayerInputCommitFactQueueComponent>());
  int dropHosts = CountHosts(probeWorld, new QueryDescription().WithAll<WorldDropFactQueueComponent>());
  Check(
      "two-ensures-return-the-same-instance-and-create-one-host",
      ReferenceEquals(firstPlayer, secondPlayer) &&
      ReferenceEquals(firstDrop, secondDrop) &&
      playerHosts == 1 &&
      dropHosts == 1 &&
      entitiesAfterMissing == 0,
      $"playerHosts={playerHosts} dropHosts={dropHosts}");

  // 重复宿主：两种入口都抛 InvalidOperationException，诊断含组件名与数量。
  _ = probeWorld.Create(new PlayerInputCommitFactQueueComponent());
  _ = probeWorld.Create(new WorldDropFactQueueComponent());
  string playerDuplicateMessage = CaptureMessage(
      () => PlayerInputCommitFactQueue.Require(probeWorld));
  string playerDuplicateEnsureMessage = CaptureMessage(
      () => PlayerInputCommitFactQueue.Ensure(probeWorld));
  string dropDuplicateMessage = CaptureMessage(
      () => WorldDropFactQueue.Require(probeWorld));
  string dropDuplicateEnsureMessage = CaptureMessage(
      () => WorldDropFactQueue.Ensure(probeWorld));
  Check(
      "a-duplicate-host-throws-from-both-entries-with-the-component-name-and-count",
      playerDuplicateMessage.Contains("PlayerInputCommitFactQueueComponent", StringComparison.Ordinal) &&
      playerDuplicateMessage.Contains("2", StringComparison.Ordinal) &&
      playerDuplicateEnsureMessage.Contains("PlayerInputCommitFactQueueComponent", StringComparison.Ordinal) &&
      dropDuplicateMessage.Contains("WorldDropFactQueueComponent", StringComparison.Ordinal) &&
      dropDuplicateMessage.Contains("2", StringComparison.Ordinal) &&
      dropDuplicateEnsureMessage.Contains("WorldDropFactQueueComponent", StringComparison.Ordinal),
      $"player=[{playerDuplicateMessage}] drop=[{dropDuplicateMessage}]");

  // 两个 World 各持自己的实例，排空 A 之后 B 的事实仍在。
  using ArchWorld worldA = ArchWorld.Create();
  using ArchWorld worldB = ArchWorld.Create();
  PlayerInputCommitFactQueueComponent factsA = PlayerInputCommitFactQueue.Ensure(worldA);
  PlayerInputCommitFactQueueComponent factsB = PlayerInputCommitFactQueue.Ensure(worldB);
  WorldDropFactQueueComponent dropsA = WorldDropFactQueue.Ensure(worldA);
  WorldDropFactQueueComponent dropsB = WorldDropFactQueue.Ensure(worldB);
  PlayerInputCommitFact playerFact = new(
      PlayerInputRequestKind.SetPosition,
      default,
      IngressSequence: 1,
      AppliedTick: 1,
      Succeeded: true,
      Terraria.Share.Inventory.InventoryTransferFailure.None,
      Slot: 0,
      ItemType: 0,
      Stack: 0,
      Prefix: 0,
      Position: System.Numerics.Vector2.Zero,
      PreviousPosition: System.Numerics.Vector2.Zero);
  factsA.Record(playerFact);
  factsB.Record(playerFact);
  dropsA.Record(new WorldDropFact(new WorldTileCoordinate(1, 1), 3, 1));
  dropsB.Record(new WorldDropFact(new WorldTileCoordinate(2, 2), 4, 2));
  IReadOnlyList<PlayerInputCommitFact> drainedA = factsA.Drain();
  IReadOnlyList<WorldDropFact> drainedDropsA = dropsA.Drain();
  Check(
      "each-world-keeps-its-own-facts-and-draining-one-leaves-the-other",
      !ReferenceEquals(factsA, factsB) &&
      !ReferenceEquals(dropsA, dropsB) &&
      drainedA.Count == 1 &&
      drainedDropsA.Count == 1 &&
      factsB.Count == 1 &&
      dropsB.Count == 1,
      $"a={drainedA.Count}/{drainedDropsA.Count} b={factsB.Count}/{dropsB.Count}");
}

static int CountWorldEntities(ArchWorld world)
{
  int count = 0;
  QueryDescription all = new QueryDescription();
  world.Query(in all, (Arch.Core.Entity _) => count++);
  return count;
}

static int CountHosts(ArchWorld world, in QueryDescription query)
{
  int count = 0;
  world.Query(in query, (Arch.Core.Entity _) => count++);
  return count;
}

static string CaptureMessage(Action action)
{
  try
  {
    action();
    return string.Empty;
  }
  catch (InvalidOperationException exception)
  {
    return exception.Message;
  }
}

// ---- 18. 第 1 组：两个活动会话、零世界物品，只由 A 发包 5 ----
// 先把残留的世界物品清空，让夹具回到"零世界物品"。容器里的记录不属于世界广播。
foreach (ItemState leftover in worldItems.SnapshotItems())
{
  worldItems.TryRemove(leftover.Slot, out _);
}

_ = worldItems.DrainMutations();
_ = DrainOutbound(world);
committedFacts.Clear();
bool zeroWorldItems = worldItems.WorldCount == 0;
FrameOn(epoch, 5, EncodeInventorySlot(slot: 1, stack: 1, prefix: 0, itemType: 8));
Tick(70, null, withWorldProjection: true);
IReadOnlyList<OutboundPacketIntent> firstSessionPackets = DrainSessionOutbound(world, epoch);
IReadOnlyList<OutboundPacketIntent> secondSessionPackets = DrainSessionOutbound(world, rivalEpoch);
IReadOnlyList<PlayerInputCommitFact> backpackFacts = [.. committedFacts];
IReadOnlyList<OutboundPacketIntent> firstEchoes =
    [.. firstSessionPackets.Where(static p => p.MessageId == GameCommunicationAdapter.SyncEquipmentMessageId)];
IReadOnlyList<OutboundPacketIntent> secondEchoes =
    [.. secondSessionPackets.Where(static p => p.MessageId == GameCommunicationAdapter.SyncEquipmentMessageId)];
IReadOnlyList<OutboundPacketIntent> firstWorldPackets =
    [.. firstSessionPackets.Where(static p =>
        p.MessageId is GameCommunicationAdapter.SyncItemMessageId
            or ItemOwnerMessageId
            or GameCommunicationAdapter.SyncItemDespawnMessageId)];
IReadOnlyList<OutboundPacketIntent> secondWorldPackets =
    [.. secondSessionPackets.Where(static p =>
        p.MessageId is GameCommunicationAdapter.SyncItemMessageId
            or ItemOwnerMessageId
            or GameCommunicationAdapter.SyncItemDespawnMessageId)];
long firstEchoRevision = firstEchoes.Count > 0 ? firstEchoes[0].CommitVersion.Value : -1;
long slotFactSequence = backpackFacts
    .Where(static f => f.Kind == PlayerInputRequestKind.SetInventorySlot && f.Succeeded)
    .Select(static f => f.IngressSequence)
    .FirstOrDefault();
Check(
    "only-the-committing-session-receives-the-packet-5-echo",
    zeroWorldItems &&
    firstEchoes.Count == 1 &&
    firstEchoes[0].MessageId == GameCommunicationAdapter.SyncEquipmentMessageId &&
    ReadInt16(firstEchoes[0].Payload.Span, 1) == 1 &&
    ReadInt16(firstEchoes[0].Payload.Span, 3) == 1 &&
    ReadInt16(firstEchoes[0].Payload.Span, 6) == 8 &&
    firstEchoRevision == slotFactSequence &&
    secondEchoes.Count == 0,
    $"worldItems={worldItems.WorldCount} first={firstEchoes.Count} second={secondEchoes.Count} " +
    $"revision={firstEchoRevision} fact={slotFactSequence}");

Check(
    "a-backpack-only-change-broadcasts-no-world-item-packet-to-either-session",
    firstWorldPackets.Count == 0 &&
    secondWorldPackets.Count == 0 &&
    worldItems.WorldCount == 0 &&
    worldItems.DrainMutations().Count == 0,
    $"first=[{string.Join(",", firstWorldPackets.Select(static p => p.MessageId))}] " +
    $"second=[{string.Join(",", secondWorldPackets.Select(static p => p.MessageId))}] " +
    $"worldItems={worldItems.WorldCount}");

// 非法改槽：两边都不得回显，也不得产生世界物品广播。
_ = DrainOutbound(world);
committedFacts.Clear();
FrameOn(epoch, 5, EncodeInventorySlot(slot: 900, stack: 1, prefix: 0, itemType: 8));
Tick(71, null, withWorldProjection: true);
IReadOnlyList<OutboundPacketIntent> firstIllegal = DrainSessionOutbound(world, epoch);
IReadOnlyList<OutboundPacketIntent> secondIllegal = DrainSessionOutbound(world, rivalEpoch);
bool illegalFactsRejected = committedFacts.All(static f => !f.Succeeded);
Check(
    "an-illegal-slot-change-echoes-to-nobody-and-broadcasts-no-world-item",
    firstIllegal.Count == 0 && secondIllegal.Count == 0 && illegalFactsRejected &&
    worldItems.WorldCount == 0,
    $"first={firstIllegal.Count} second={secondIllegal.Count} " +
    $"rejected={illegalFactsRejected} worldItems={worldItems.WorldCount}");


Console.WriteLine();
Console.WriteLine(
    failures == 0
        ? "PASS: an allowed tile packet travels the real ingress, the gateway decides once, the " +
          "coordination layer writes the World queue, and the same tick's consumer reads the new " +
          "tile; player position and inventory slots commit before consumers read them, echoes " +
          "come only from committed facts with the source revision, and drops, stage mismatches, " +
          "deferrals and stale ticks all end without a request."
        : $"FAIL: {failures} check(s) failed.");
return failures == 0 ? 0 : 1;

static byte[] EncodePlayerControls(byte selectedSlot, System.Numerics.Vector2 position)
{
  byte[] payload = new byte[14];
  payload[0] = 0;
  payload[1] = 1 << 4; // jump requested, keeping the flag paths exercised.
  payload[5] = selectedSlot;
  BitConverter.GetBytes(position.X).CopyTo(payload, 6);
  BitConverter.GetBytes(position.Y).CopyTo(payload, 10);
  return payload;
}

static byte[] EncodeWorldItem(
    short slot,
    System.Numerics.Vector2 position,
    short stack,
    short itemType)
{
  byte[] payload = new byte[24];
  BitConverter.GetBytes(slot).CopyTo(payload, 0);
  BitConverter.GetBytes(position.X).CopyTo(payload, 2);
  BitConverter.GetBytes(position.Y).CopyTo(payload, 6);
  BitConverter.GetBytes(0f).CopyTo(payload, 10);
  BitConverter.GetBytes(0f).CopyTo(payload, 14);
  BitConverter.GetBytes(stack).CopyTo(payload, 18);
  payload[20] = 0;
  payload[21] = 1; // ownership: reserved for the source session.
  BitConverter.GetBytes(itemType).CopyTo(payload, 22);
  return payload;
}

static byte[] EncodeWorldItemRelease(short slot)
{
  byte[] payload = new byte[3];
  BitConverter.GetBytes(slot).CopyTo(payload, 0);
  payload[2] = 0;
  return payload;
}

static byte[] EncodeWorldItemRetirement(short slot)
{
  byte[] payload = new byte[2];
  BitConverter.GetBytes(slot).CopyTo(payload, 0);
  return payload;
}

static byte[] EncodeInventorySlot(short slot, short stack, byte prefix, short itemType)
{
  byte[] payload = new byte[9];
  payload[0] = 0;
  BitConverter.GetBytes(slot).CopyTo(payload, 1);
  BitConverter.GetBytes(stack).CopyTo(payload, 3);
  payload[5] = prefix;
  BitConverter.GetBytes(itemType).CopyTo(payload, 6);
  payload[8] = 0;
  return payload;
}

static short ReadInt16(ReadOnlySpan<byte> payload, int offset)
{
  return BitConverter.ToInt16(payload.Slice(offset, 2));
}

static IReadOnlyList<OutboundPacketIntent> DrainOutbound(ArchWorld world)
{
  List<OutboundPacketIntent> intents = [];
  QueryDescription query = new QueryDescription().WithAll<CommunicationOutboundMessageBufferComponent>();
  world.Query(in query, (ref CommunicationOutboundMessageBufferComponent outbound) =>
  {
    while (outbound.TryDequeue(out OutboundPacketIntent? intent))
    {
      if (intent is not null)
      {
        intents.Add(intent);
      }
    }
  });
  return intents;
}

static IReadOnlyList<OutboundPacketIntent> DrainSessionOutbound(
    ArchWorld world,
    SessionEpoch epoch)
{
  List<OutboundPacketIntent> intents = [];
  QueryDescription query = new QueryDescription().WithAll<
      CommunicationSessionComponent,
      CommunicationOutboundMessageBufferComponent>();
  world.Query(query, (ref CommunicationSessionComponent session,
      ref CommunicationOutboundMessageBufferComponent outbound) =>
  {
    if (session.Epoch != epoch)
    {
      return;
    }

    while (outbound.TryDequeue(out OutboundPacketIntent? intent))
    {
      if (intent is not null)
      {
        intents.Add(intent);
      }
    }
  });
  return intents;
}

static int BackItemQuantity(ItemStore store, short slot)
{
  return store.TryGet(slot, out ItemState? item) && item is not null
      ? item.Item.Quantity
      : -1;
}

static InboundCommunicationPacket GameplayPacket(
    SessionEpoch epoch,
    byte messageId,
    byte[] payload,
    long sequence)
{
  byte[] frame = new byte[Version4HeaderBytes + payload.Length];
  frame[0] = (byte)(frame.Length - Version4HeaderBytes);
  frame[1] = (byte)((frame.Length - Version4HeaderBytes) >> 8);
  frame[2] = messageId;
  payload.CopyTo(frame, Version4HeaderBytes);
  InboundPacketEnvelope envelope = new(
      epoch,
      new PacketSequence(sequence),
      DateTimeOffset.UnixEpoch,
      messageId,
      null,
      frame,
      "Active",
      worldScope: 1,
      entityGeneration: null,
      expectedRevision: null);
  return new InboundCommunicationPacket(
      envelope,
      new InboundPacketFrame(messageId, null, frame, payload));
}

static Arch.Core.Entity CreateWorldActor(
    ArchWorld world,
    EntityRuntimeRegistry entities,
    WorldInteractionPermission permissions,
    out EntityRuntimeHandle handle)
{
  EntityUuid id = EntityUuid.Create();
  handle = entities.Allocate(id);
  Arch.Core.Entity entity = world.Create();
  world.Add(entity, new EntityIdentityComponent(id));
  world.Add(entity, new LocationComponent(System.Numerics.Vector2.Zero));
  world.Add(entity, new ColliderComponent(new System.Numerics.Vector2(16f, 32f)));
  world.Add(entity, new WorldInteractionCapabilityComponent(permissions));
  entities.Register(handle, entity);
  return entity;
}

static bool TryReadSessionPlayer(
    ArchWorld world,
    SessionEpoch epoch,
    out EntityRuntimeHandle player)
{
  EntityRuntimeHandle found = default;
  bool any = false;
  QueryDescription query = new QueryDescription().WithAll<CommunicationSessionComponent>();
  world.Query(query, (ref CommunicationSessionComponent session) =>
  {
    if (session.Epoch == epoch && session.Player is EntityRuntimeHandle handle)
    {
      found = handle;
      any = true;
    }
  });
  player = found;
  return any;
}

static bool TryReadPlayerPosition(
    ArchWorld world,
    EntityRuntimeRegistry entities,
    SessionEpoch epoch,
    out System.Numerics.Vector2 position)
{
  position = default;
  CommunicationSessionComponent? found = null;
  QueryDescription query = new QueryDescription().WithAll<CommunicationSessionComponent>();
  world.Query(in query, (ref CommunicationSessionComponent session) =>
  {
    if (session.Epoch == epoch)
    {
      found = session;
    }
  });
  if (found?.Player is not EntityRuntimeHandle handle ||
      !entities.TryResolve(handle, out Entity entity) ||
      !world.TryGet(entity, out LocationComponent location))
  {
    return false;
  }

  position = location.Coordinates;
  return true;
}

static byte[] EncodeTerrariaString(string value)
{
  byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
  return [(byte)bytes.Length, .. bytes];
}

static bool TryStage(ArchWorld world, SessionEpoch epoch, out CommunicationSessionStage stage)
{
  CommunicationSessionStage found = CommunicationSessionStage.Connected;
  bool any = false;
  QueryDescription query = new QueryDescription().WithAll<CommunicationSessionComponent>();
  world.Query(in query, (ref CommunicationSessionComponent session) =>
  {
    if (session.Epoch == epoch)
    {
      found = session.Stage;
      any = true;
    }
  });
  stage = found;
  return any;
}

internal sealed class TestSessionLifecycle : ICommunicationSessionPlayerLifecycle
{
  private readonly ArchWorld _world;
  private readonly EntityRuntimeRegistry _entities;

  public TestSessionLifecycle(ArchWorld world, EntityRuntimeRegistry entities)
  {
    _world = world;
    _entities = entities;
  }

  public EntityRuntimeHandle CreatePlayer(SessionEpoch epoch, EcsServerCommandBuffer commands)
  {
    _ = epoch;
    _ = commands;
    EntityUuid id = EntityUuid.Create();
    EntityRuntimeHandle handle = _entities.Allocate(id);
    Entity entity = _world.Create();
    _world.Add(entity, new EntityIdentityComponent(id));
    _world.Add(entity, new LocationComponent(System.Numerics.Vector2.Zero));
    _world.Add(entity, new ColliderComponent(new System.Numerics.Vector2(16f, 32f)));
    _world.Add(entity, new WorldInteractionCapabilityComponent(
        WorldInteractionPermission.ReadTile |
        WorldInteractionPermission.BreakTile |
        WorldInteractionPermission.PlaceTile));
    // 三格库存：第 2 格用于"可接受"，900 号槽用于"会被规则拒绝"。
    InventoryComponent inventory = new(
    [
      new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 99),
      new InventorySlotDefinition(1, InventorySlotKind.General, ItemCategoryMask.Any, 99),
      new InventorySlotDefinition(2, InventorySlotKind.General, ItemCategoryMask.Any, 99),
    ]);
    _world.Add(entity, inventory);
    _entities.Register(handle, entity);
    return handle;
  }

  public void DestroyPlayer(SessionEpoch epoch, EntityRuntimeHandle player, EcsServerCommandBuffer commands)
  {
    _ = epoch;
    _ = player;
    _ = commands;
  }
}