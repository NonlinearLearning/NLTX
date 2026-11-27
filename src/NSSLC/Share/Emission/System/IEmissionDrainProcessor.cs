namespace Terraria.Share.Emission;

/// <summary>
/// Resolves one shared emission intent into the effect owned by a target domain.
/// </summary>
/// <typeparam name="TResult">The target-domain result recorded for the intent.</typeparam>
/// <remarks>
/// The processor is the domain-specific seam. The shared drain system only owns tick-scoped
/// queue consumption and ordering; it does not know which content catalog, entity state, or
/// output queue a target domain uses.
/// </remarks>
public interface IEmissionDrainProcessor<TResult>
{
  TResult Process(in EmissionRequest request, long tick);
}
