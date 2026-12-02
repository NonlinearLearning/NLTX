using System;
using System.Collections.Generic;
using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Relationships;

namespace Terraria.Share.Entities;

/// <summary>Commits every queued termination at the explicit lifecycle boundary.</summary>
/// <remarks>
/// 这是<b>唯一的实体销毁入口</b>：任何内容族想结束一个实体都只写
/// <see cref="EntityTerminationQueueComponent" />，由本系统去重、取原因优先级并交给
/// <see cref="EntityLifecycleOwner" /> 在 CommandBuffer 上提交。
/// <para>
/// 去重按句柄：同一 tick 的多条请求只终止一次。原因取
/// <see cref="EntityTerminationReasonPriority" /> 最靠前的那条，因此结果与入队顺序无关。
/// </para>
/// </remarks>
public sealed class EntityTerminationCommitSystem : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly EntityLifecycleOwner _owner;
  private readonly List<EntityTerminationResult> _results = [];

  public EntityTerminationCommitSystem(
      ArchWorld world,
      EntityLifecycleOwner owner)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _owner = owner ?? throw new ArgumentNullException(nameof(owner));
  }

  /// <summary>Results of the most recent commit, in submission order.</summary>
  public IReadOnlyList<EntityTerminationResult> Results => _results;

  public override void Update(in EcsServerTickContext context)
  {
    _results.Clear();
    IReadOnlyList<EntityTerminationRequest> pending =
        EntityTerminationQueue.Require(World).Drain(context.Tick);
    Dictionary<EntityRuntimeHandle, EntityTerminationRequest> unique = [];
    for (int index = 0; index < pending.Count; index++)
    {
      EntityTerminationRequest request = pending[index];
      if (!unique.TryGetValue(request.Handle, out EntityTerminationRequest current) ||
          EntityTerminationReasonPriority.Rank(request.Reason) <
              EntityTerminationReasonPriority.Rank(current.Reason))
      {
        unique[request.Handle] = request;
      }
    }

    List<EntityTerminationRequest> ordered = new(unique.Values);
    ordered.Sort(static (left, right) =>
    {
      int comparison = left.Handle.WorldScope.CompareTo(right.Handle.WorldScope);
      if (comparison != 0)
      {
        return comparison;
      }

      comparison = left.Handle.Id.Value.CompareTo(right.Handle.Id.Value);
      return comparison != 0
          ? comparison
          : left.Handle.Generation.CompareTo(right.Handle.Generation);
    });
    for (int index = 0; index < ordered.Count; index++)
    {
      EntityTerminationRequest request = ordered[index];
      _results.Add(_owner.CommitTermination(request.Handle, request.Reason, context.Commands));
    }
  }
}
