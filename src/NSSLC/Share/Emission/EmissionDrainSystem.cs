using System;
using System.Collections.Generic;
using Arch.System;
using ArchWorld = Arch.Core.World;
using Terraria.Share.Entities;

namespace Terraria.Share.Emission;

/// <summary>
/// Drains shared emission intents and delegates each intent to a target-domain processor.
/// </summary>
/// <typeparam name="TResult">The result type returned by the target-domain processor.</typeparam>
/// <remarks>
/// This system is deliberately unaware of Projectile or any other content domain. It owns only
/// the common queue contract: consume the requests for the current tick in insertion order and
/// retain one processor result for each request. Target domains own parsing, validation and the
/// output effect through <see cref="IEmissionDrainProcessor{TResult}" />.
/// </remarks>
public sealed class EmissionDrainSystem<TResult> : BaseSystem<ArchWorld, EcsServerTickContext>
{
  private readonly IEmissionDrainProcessor<TResult> _processor;
  private readonly List<TResult> _results = [];

  public EmissionDrainSystem(
      ArchWorld world,
      IEmissionDrainProcessor<TResult> processor)
      : base(world ?? throw new ArgumentNullException(nameof(world)))
  {
    _processor = processor ?? throw new ArgumentNullException(nameof(processor));
  }

  /// <summary>The results produced for the most recent drain.</summary>
  public IReadOnlyList<TResult> Results => _results;

  public override void Update(in EcsServerTickContext context)
  {
    _results.Clear();
    long tick = context.Tick;
    IReadOnlyList<EmissionRequest> requests = EmissionQueue.Require(World).Drain(tick);
    for (int index = 0; index < requests.Count; index++)
    {
      _results.Add(_processor.Process(requests[index], tick));
    }
  }
}
