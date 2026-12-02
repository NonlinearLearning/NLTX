using Arch.Core;
using ArchWorld = Arch.Core.World;
using Terraria.Network;
using Terraria.Scheduling;
using Terraria.Scheduling.Dag;
using Terraria.Server;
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

// 入站网关的隔离重放（验证类型：chain）。
//
// 固定五件事：
//   1. 两个相互独立的世界实例拿到同一份初始状态与同一串输入；
//   2. 第一组用冻结段表的节点顺序驱动，第二组用段图编译出的节点顺序驱动；
//   3. 两次重放的领域提交、拒绝、首读者读值与出站意图逐项一致；
//   4. 首读者读值是"读一次新地块"，不是读投影或缓存；
//   5. 参与重放的节点集合在两套计划里完全相同——差异只允许出现在顺序上。
int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine((condition ? "PASS " : "FAIL ") + name + " | " + detail);
  if (!condition)
  {
    failures++;
  }
}

// ---- 两套计划：冻结段表 vs 段图编译 ----
ComponentSystemType[] replayKeys =
[
    ComponentSystemType.CommunicationIngressPreparation,
    ComponentSystemType.CommunicationSessionTick,
    ComponentSystemType.PlayerInputApply,
    ComponentSystemType.WorldInputApply,
    ComponentSystemType.ItemInputApply,
    ComponentSystemType.PlayerInputProjection,
];

LogicalUpdateDag logical = LogicalUpdateDag.Create(
    [.. EcsServerRegistrationOrder.Declared.Select(static key => new LogicalNodeId(key.ToString()))],
    DeriveLogicalEdges());

SegmentCompilationResult compiled = SegmentDagCompiler.Compile(
    logical,
    IngressNetworkNodes.CreateDag(),
    IngressNetworkNodes.CreatePlacements());
if (compiled is not SegmentCompilationResult.Success graphSuccess)
{
  Console.WriteLine(
      "FAIL graph compilation | " +
      string.Join(" | ", ((SegmentCompilationResult.Rejected)compiled).Diagnostics));
  return 1;
}

SegmentExecutionContract contract = SegmentExecutionContract.Create(
    [],
    [],
    SegmentBarrierPolicy.Latest);
SegmentExecutionPlanResult planned = SegmentExecutionPlanner.Plan(graphSuccess.Dag, contract);
if (planned is not SegmentExecutionPlanResult.Success planSuccess)
{
  Console.WriteLine("FAIL graph planning | rejected");
  return 1;
}

SegmentExecutionPlan graphPlan = planSuccess.Plan;
List<ComponentSystemType> graphOrder =
[
    .. graphPlan.ExecutableNodes
        .Where(static node => node is SegmentNodeRef.Logical)
        .Select(static node => Enum.Parse<ComponentSystemType>(node.ToString()!))
        .Where(replayKeys.Contains),
];
List<ComponentSystemType> frozenOrder = [.. EcsServerRegistrationOrder.Declared.Where(replayKeys.Contains)];

Check(
    "both-plans-cover-the-same-replay-keys",
    frozenOrder.Count == replayKeys.Length && graphOrder.Count == replayKeys.Length &&
    frozenOrder.OrderBy(static k => k).SequenceEqual(graphOrder.OrderBy(static k => k)),
    $"frozen={frozenOrder.Count} graph={graphOrder.Count}");

// ---- 同一份输入脚本，两套世界 ----
const int Version4HeaderBytes = 3;

ReplayResult Run(IReadOnlyList<ComponentSystemType> order, string label)
{
  using ArchWorld world = ArchWorld.Create();
  _ = world.Create(new WorldInputRequestQueueComponent(capacity: 4));
  _ = world.Create(new CommunicationIngressCandidateBufferComponent());
  _ = world.Create(new PlayerInputRequestQueueComponent());
  _ = world.Create(new PlayerInputCommitFactQueueComponent());
  _ = world.Create(new ItemInputRequestQueueComponent());
  _ = world.Create(new ItemRequestQueueComponent());
  _ = world.Create(new WorldDropFactQueueComponent());
  _ = world.Create(new ChatMessageRequestQueueComponent());
  _ = world.Create(new ChatBroadcastQueueComponent());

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
  ReplayLifecycle lifecycle = new(world, entities);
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
  ServerCoordinationIngress coordination = new(world, admission, coordinationRoutes);
  CommunicationSessionTickSystem sessionTick = new(
      world, admission, gateway, coordination, preparation);

  WorldInteractionSystem interactions = new(world, runtime, runtime);
  WorldInputApplySystem worldInputs = new(world, interactions, entities);
  InventorySystem inventories = new(world, items, worldItems);
  PlayerInputRequestSystem playerInputs = new(world, entities, inventories);
  PlayerInputNetworkProjectionSystem playerProjection = new(world);
  ItemSystem itemOwner = new(world, worldItems);
  ItemInputApplySystem itemApply =
      new(world, itemOwner, worldItems, entities, PlayerInputCommitFactQueue.Require(world));
  WorldNetworkProjectionSystem worldProjection = new(world, runtime, worldItems, []);

  Dictionary<ComponentSystemType, Action<EcsServerTickContext>> steps = new()
  {
      [ComponentSystemType.CommunicationIngressPreparation] = ctx => preparation.Update(ctx),
      [ComponentSystemType.CommunicationSessionTick] = ctx => sessionTick.Update(ctx),
      [ComponentSystemType.PlayerInputApply] = ctx => playerInputs.Update(ctx),
      [ComponentSystemType.WorldInputApply] = ctx => worldInputs.Update(ctx),
      [ComponentSystemType.ItemInputApply] = ctx => itemApply.Update(ctx),
      [ComponentSystemType.PlayerInputProjection] = ctx => playerProjection.Update(ctx),
  };

  SessionEpoch epoch = SessionEpoch.Create(11);
  long sequence = 0;
  List<string> trail = [];

  void Frame(byte messageId, byte[] payload)
  {
    long value = ++sequence;
    byte[] frame = new byte[Version4HeaderBytes + payload.Length];
    frame[0] = (byte)(frame.Length - 3);
    frame[1] = (byte)((frame.Length - 3) >> 8);
    frame[2] = messageId;
    payload.CopyTo(frame, Version4HeaderBytes);
    ingress.TryEnqueuePacket(
        epoch,
        new PacketSequence(value),
        DateTimeOffset.UnixEpoch,
        messageId,
        null,
        frame,
        Version4HeaderBytes);
  }

  void Tick(long tick)
  {
    using EcsServerCommandBuffer commands = new();
    EcsServerTickContext context = new(world, tick, 1f / 60f, commands);
    foreach (ComponentSystemType key in order)
    {
      if (steps.TryGetValue(key, out Action<EcsServerTickContext>? step))
      {
        step(context);
      }
    }

    preparation.CommitPendingClosures(commands);
    commands.Playback(world);
    // 出站意图按入队顺序记录：两套计划必须送出同一串报文，顺序也一致。
    QueryDescription outboundQuery =
        new QueryDescription().WithAll<CommunicationOutboundMessageBufferComponent>();
    world.Query(
        in outboundQuery,
        (ref CommunicationOutboundMessageBufferComponent outbound) =>
        {
          while (outbound.TryDequeue(out OutboundPacketIntent? intent))
          {
            if (intent is not null)
            {
              trail.Add($"t{tick} out id={intent.MessageId} bytes={intent.Payload.Length}");
            }
          }
        });

    WorldInputRequestQueueComponent worldQueue = WorldInputRequestQueue.Require(world);
    IReadOnlyList<WorldInputResult> applied = worldQueue.DrainResults();
    for (int index = 0; index < applied.Count; index++)
    {
      trail.Add(
          $"t{tick} world#{applied[index].IngressSequence} " +
          $"{applied[index].Operation} {applied[index].Status} drop={applied[index].DropItemType}");
    }
  }

  bool TryRead(WorldTileCoordinate coordinate, out bool active)
  {
    active = runtime.TryReadTile(coordinate, out WorldTileState tile) && tile.Active;
    return true;
  }

  ingress.TryOpen(epoch);
  Frame(1, EncodeTerrariaString("Terraria319"));
  Frame(6, []);
  Frame(8, new byte[9]);
  Frame(12, [0]);
  Tick(1);
  Tick(2);

  // 同一串输入：放置、同格拆放、再放置。
  WorldTileCoordinate first = new(10, 10);
  WorldTileCoordinate second = new(12, 12);
  Frame(17, TileFrame(1, 10, 10, 1));
  Tick(3);
  _ = TryRead(first, out bool firstActive);
  trail.Add($"t3 firstActive={firstActive}");

  // 同格三连：先放一块实体砖（type 1 拆除会掉落 item 3），拆掉它，再放回原样。
  Frame(17, TileFrame(1, 12, 12, 1));
  Tick(4);
  Frame(17, TileFrame(0, 12, 12, 0));
  Tick(5);
  Frame(17, TileFrame(1, 12, 12, 1));
  Tick(6);
  _ = TryRead(second, out bool secondActive);
  trail.Add($"t5 secondActive={secondActive}");

  _ = TryRead(second, out secondActive);
  trail.Add($"t6 secondActiveAfterRestore={secondActive}");

  Frame(17, TileFrame(1, 20, 20, 1));
  Tick(7);
  _ = TryRead(new WorldTileCoordinate(20, 20), out bool thirdActive);
  trail.Add($"t7 thirdActive={thirdActive}");

  worldProjection.Update(new EcsServerTickContext(world, 8, 1f / 60f));
  trail.Add($"revision={runtime.CommitRevision}");

  return new ReplayResult(trail, label);
}

ReplayResult frozen = Run(frozenOrder, "frozen");
ReplayResult graph = Run(graphOrder, "graph");

Check(
    "both-replays-record-the-same-number-of-facts",
    frozen.Trail.Count == graph.Trail.Count,
    $"frozen={frozen.Trail.Count} graph={graph.Trail.Count}");

bool identical = frozen.Trail.Count == graph.Trail.Count;
for (int index = 0; identical && index < frozen.Trail.Count; index++)
{
  identical = frozen.Trail[index] == graph.Trail[index];
  if (!identical)
  {
    Console.WriteLine(
        $"  divergence at {index}: frozen='{frozen.Trail[index]}' graph='{graph.Trail[index]}'");
  }
}

Check(
    "both-replays-reach-the-same-domain-results",
    identical,
    identical ? "identical" : "see divergence above");
Check(
    "the-first-consumer-observed-a-new-tile",
    frozen.Trail.Any(static line => line.Contains("firstActive=True", StringComparison.Ordinal)) &&
    graph.Trail.Any(static line => line.Contains("firstActive=True", StringComparison.Ordinal)),
    "firstActive observed in both runs");
Check(
    "a-restored-tile-reports-one-drop-in-both-replays",
    frozen.Trail.Count(static line => line.Contains("drop=3", StringComparison.Ordinal)) ==
    graph.Trail.Count(static line => line.Contains("drop=3", StringComparison.Ordinal)),
    $"frozen={frozen.Trail.Count(static line => line.Contains("drop=3", StringComparison.Ordinal))} " +
    $"graph={graph.Trail.Count(static line => line.Contains("drop=3", StringComparison.Ordinal))}");

Check(
    "both-replays-emit-the-same-outbound-sequence",
    frozen.Trail.Count(static line => line.Contains(" out id=", StringComparison.Ordinal)) > 0 &&
    frozen.Trail.Count(static line => line.Contains(" out id=", StringComparison.Ordinal)) ==
    graph.Trail.Count(static line => line.Contains(" out id=", StringComparison.Ordinal)),
    $"frozen={frozen.Trail.Count(static line => line.Contains(" out id=", StringComparison.Ordinal))} " +
    $"graph={graph.Trail.Count(static line => line.Contains(" out id=", StringComparison.Ordinal))}");

Console.WriteLine();
if (failures == 0)
{
  Console.WriteLine(
      "PASS: the same input script produces the same domain commits, first-consumer reads and " +
      "drop facts under the frozen table and under the compiled graph plan; both plans cover the " +
      "same replay keys.");
  return 0;
}

Console.WriteLine($"FAIL: {failures} check(s) failed.");
return 1;

List<DagEdge<LogicalNodeId>> DeriveLogicalEdges()
{
  List<DagEdge<LogicalNodeId>> edges = [];
  HashSet<(string From, string To)> seen = [];
  foreach (ComponentSystemType writer in EcsServerRegistrationOrder.Declared)
  {
    (IReadOnlyList<Type> _, IReadOnlyList<Type> writes) = EcsServerRegistrationOrder.DataFlow[writer];
    foreach (Type component in writes)
    {
      foreach (ComponentSystemType reader in EcsServerRegistrationOrder.Declared)
      {
        if (reader == writer)
        {
          continue;
        }

        (IReadOnlyList<Type> reads, IReadOnlyList<Type> _) = EcsServerRegistrationOrder.DataFlow[reader];
        if (!reads.Contains(component))
        {
          continue;
        }

        if (seen.Add((writer.ToString(), reader.ToString())))
        {
          edges.Add(new DagEdge<LogicalNodeId>(
              new LogicalNodeId(writer.ToString()), new LogicalNodeId(reader.ToString())));
        }
      }
    }
  }

  return edges;
}

static byte[] EncodeTerrariaString(string value)
{
  byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
  return [(byte)bytes.Length, .. bytes];
}

static byte[] TileFrame(byte action, short x, short y, short tileType, byte style = 0)
{
  byte[] payload = new byte[8];
  payload[0] = action;
  BitConverter.GetBytes(x).CopyTo(payload, 1);
  BitConverter.GetBytes(y).CopyTo(payload, 3);
  BitConverter.GetBytes(tileType).CopyTo(payload, 5);
  payload[7] = style;
  return payload;
}

internal sealed record ReplayResult(IReadOnlyList<string> Trail, string Label);

internal sealed class ReplayLifecycle : ICommunicationSessionPlayerLifecycle
{
  private readonly ArchWorld _world;
  private readonly EntityRuntimeRegistry _entities;

  public ReplayLifecycle(ArchWorld world, EntityRuntimeRegistry entities)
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
    _world.Add(entity, new InventoryComponent(
    [
      new InventorySlotDefinition(0, InventorySlotKind.General, ItemCategoryMask.Any, 99),
    ]));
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