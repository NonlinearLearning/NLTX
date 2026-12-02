using System;
using Arch.Core;
using Arch.System;
using ArchEntity = Arch.Core.Entity;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Combat;
using Terraria.Share.Entities;
using Terraria.Share.Relationships;

namespace Terraria.Unshared.Npc;

/// <summary>Consumes every NPC-owned Combat result without a single-result entity slot.</summary>
public sealed class NpcCombatResultSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEntityRuntimeHandleResolver _handles;
  private readonly QueryDescription _query = new QueryDescription().WithAll<
      NpcBehaviorStateComponent>();

  public NpcCombatResultSystem(
      ArchWorld world,
      IEntityRuntimeHandleResolver handles)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _handles = handles ?? throw new ArgumentNullException(nameof(handles));
  }

  public override void Update(in EcsServerTickContext context)
  {
    CombatDamageResultQueueComponent resultQueue = CombatDamageResultQueue.Require(World);
    World.Query(
        in _query,
        (ArchEntity entity) =>
        {
          // 只排空本 NPC 作为来源的伤害结果，不写任何行为状态。
          // 旧实现把 Applied 结果翻译成 Attack 相位，但 Movement 在更早的段已经跑完，
          // Projection 不读 Phase，下一 tick 的 AI 又会全量覆盖，因此那个写没有观测者。
          _ = CombatResultDrain.Drain(resultQueue, _handles, entity);
        });
  }
}
