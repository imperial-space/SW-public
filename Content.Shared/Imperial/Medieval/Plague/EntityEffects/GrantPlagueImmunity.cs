using Content.Shared.EntityEffects;
using Content.Shared.Imperial.Medieval.Plague;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Plague;

public sealed partial class GrantPlagueImmunity : EntityEffectBase<GrantPlagueImmunity>
{

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("reagent-effect-guidebook-plague-immunity", ("chance", Probability));
}

public sealed partial class GrantPlagueImmunitySystem : EntityEffectSystem<MetaDataComponent, GrantPlagueImmunity>
{
    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<GrantPlagueImmunity> args)
    {
        if (args.ReagentId is { } reagent)
            EntityManager.System<SharedMedievalPlagueSystem>().GrantPlagueImmunity(entity, reagent);
    }
}
