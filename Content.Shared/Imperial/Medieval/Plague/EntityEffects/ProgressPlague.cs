using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Plague;

public sealed partial class ProgressPlague : EntityEffectBase<ProgressPlague>
{
    [DataField(required: true)]
    public float ProgressAmount;

    [DataField(required: true)]
    public int CurePower = 1;

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("reagent-effect-guidebook-progress-plague", ("chance", Probability), ("progress", ProgressAmount));
}

public sealed partial class ProgressPlagueSystem : EntityEffectSystem<MetaDataComponent, ProgressPlague>
{
    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<ProgressPlague> args)
    {
        if (args.ReagentId is { } reagent)
            EntityManager.System<SharedMedievalPlagueSystem>().TryProgressInfection(
                entity, args.Effect.ProgressAmount * args.Scale, reagent, args.Effect.CurePower);
    }
}
