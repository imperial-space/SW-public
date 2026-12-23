namespace Content.Shared.Imperial.Medieval.Plague;

public abstract partial class SharedMedievalPlagueSystem : EntitySystem
{
    public virtual void TryProgressInfection(EntityUid uid, float amount, string? reagent, int? curePower, float quantity = 1f)
    { }
}
