using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Plague;

public sealed partial class ProgressPlague : EntityEffect
{
    [DataField(required: true)]
    public float ProgressAmount;

    [DataField(required: true)]
    public int CurePower = 1;

    public override void Effect(EntityEffectBaseArgs args)
    {
        // upstream need to fix
        var plague = args.EntityManager.System<SharedMedievalPlagueSystem>();

        if (args is EntityEffectReagentArgs reagentArgs)
        {
            if (reagentArgs.Reagent != null)
            {
                var quantity = reagentArgs.Quantity.Float();
                plague.TryProgressInfection(args.TargetEntity, ProgressAmount * quantity, reagentArgs.Reagent.ID, CurePower, quantity);
            }
        }
    }

    protected override string? ReagentEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => ProgressAmount < 0
            ? Loc.GetString("reagent-effect-guidebook-treat-plague")
            : Loc.GetString("reagent-effect-guidebook-progress-plague", ("chance", Probability), ("progress", ProgressAmount));
}
