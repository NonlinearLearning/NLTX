using Arch.Core;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Scheduling;
using Terraria.Share.Entities;
using Terraria.Share.Movement;

int failures = 0;

void Check(string name, bool condition, string detail)
{
  Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {name} | {detail}");
  if (!condition)
  {
    failures++;
  }
}

ComponentCatalog catalog = new();
ComponentId movementId = new(0);
catalog.Register<MovementIntent>(
    movementId,
    nameof(MovementIntent),
    schemaVersion: 1,
    ComponentStorageKind.EntityValue,
    new ComponentOwner("movement"));
catalog.Register<LocationComponent>(
    new ComponentId(1),
    nameof(LocationComponent),
    schemaVersion: 1,
    ComponentStorageKind.EntityValue,
    new ComponentOwner("movement"));
catalog.Seal();

using ArchWorld world = ArchWorld.Create();
ArchEntity entity = world.Create(MovementIntent.Stop(0));
EcsRuntimeAccessFrame frame = new(
    world,
    catalog,
    tick: 0,
    new PlanVersion(1),
    new GraphHash("runtime-contract"),
    new NodeId("movement.producer"),
    new CollaborationGroupId("movement"),
    [movementId],
    [movementId]);

MovementAccess access = new(frame, movementId, stableNodeOrder: 10);
MovementIntent ai = new(new System.Numerics.Vector2(10f, 0f), 0, source: MovementIntentSource.Ai);
MovementIntent input = new(new System.Numerics.Vector2(20f, 0f), 0, source: MovementIntentSource.Input);
MovementWriteResult aiResult = access.Write(entity, in ai);
MovementWriteResult inputResult = access.Write(entity, in input);
Check("movement-write-applies", aiResult.Status == MovementWriteStatus.Applied, aiResult.Status.ToString());
Check("source-rank-arbitrates", inputResult.Status == MovementWriteStatus.RejectedByPriority,
    $"status={inputResult.Status} selected={world.Get<MovementIntent>(entity).Source}");

MovementIntent highPriorityInput = new(new System.Numerics.Vector2(20f, 0f), 0, priority: 1,
    source: MovementIntentSource.Input);
Check("priority-wins-over-source-rank", access.Write(entity, in highPriorityInput).Status == MovementWriteStatus.Applied,
    world.Get<MovementIntent>(entity).Priority.ToString());

MovementIntent stale = new(new System.Numerics.Vector2(1f, 0f), 1, source: MovementIntentSource.Teleport);
Check("stale-tick-is-typed-result", access.Write(entity, in stale).Status == MovementWriteStatus.StaleTick,
    access.Write(entity, in stale).Status.ToString());

bool undeclaredReadRejected = false;
try
{
  _ = frame.Read<LocationComponent>(entity);
}
catch (EcsRuntimeAccessException exception)
{
  undeclaredReadRejected = exception.NodeId.Value == "movement.producer" &&
      exception.ComponentId == new ComponentId(1) && exception.Tick == 0;
}
Check("undeclared-read-has-stable-diagnostic", undeclaredReadRejected, "node/component/tick captured");

frame.Invalidate();
bool expiredRejected = false;
try
{
  _ = frame.Read<MovementIntent>(entity);
}
catch (InvalidOperationException)
{
  expiredRejected = true;
}
Check("expired-frame-rejected", expiredRejected, "lease invalidated at boundary");

ComponentCatalog dynamicCatalog = new();
dynamicCatalog.Register<MovementIntent>(movementId, nameof(MovementIntent), 1,
    ComponentStorageKind.EntityValue, new ComponentOwner("movement"));
dynamicCatalog.Seal();
NodeId a = new("A");
NodeId b = new("B");
CollaborationGroupManifest dependency = new(
    new CollaborationGroupId("dependency"), 1, [movementId], [a], [], [],
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>(),
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>(),
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>(),
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>());
CollaborationGroupManifest root = new(
    new CollaborationGroupId("root"), 1, [movementId], [b], [new Terraria.Scheduling.Dag.DagEdge<NodeId>(a, b)],
    [new CollaborationGroupId("dependency")],
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>(),
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>(),
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>(),
    new Dictionary<NodeId, IReadOnlyList<ComponentId>>());
StaticDAG graph = StaticDAG.Compile(dynamicCatalog, [dependency, root]);
DynamicPlan plan = DynamicPlan.Select(graph, [new CollaborationGroupId("root")]);
Check("dynamic-plan-closes-dependencies", plan.DependencyClosure.Count == 2 && plan.ContainsNode(a),
    string.Join(',', plan.DependencyClosure));
DynamicPlanController controller = new(plan);
controller.BeginTick();
bool midTickRejected = false;
try
{
  controller.RequestPlan(plan);
}
catch (InvalidOperationException)
{
  midTickRejected = true;
}
Check("mid-tick-plan-switch-rejected", midTickRejected, "boundary-only switch");
controller.EndTick();

Console.WriteLine();
Console.WriteLine(failures == 0
    ? "PASS: component authorization, Movement arbitration, lease expiry and dynamic group closure verified."
    : $"FAIL: {failures} check(s) failed.");
return failures == 0 ? 0 : 1;

