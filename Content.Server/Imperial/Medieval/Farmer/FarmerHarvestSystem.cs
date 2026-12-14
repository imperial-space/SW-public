using Content.Shared.Imperial.Medieval.Farmer;

namespace Content.Server.Imperial.Medieval.Farmer;

public sealed class FarmerHarvestSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FarmerComponent, MedievalHarvestYieldEvent>(OnHarvestYield);
    }

    private void OnHarvestYield(Entity<FarmerComponent> ent, ref MedievalHarvestYieldEvent args)
    {
        args.Extra += ent.Comp.ExtraYield;
    }
}
