using Content.Shared.Medical;
using Content.Shared.EntityEffects;
using Content.Shared.Nocturn.Components;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

namespace Content.Shared.ChemistryRandomization
{
    [UsedImplicitly]
    public sealed partial class NocturnBloodAdd : EntityEffectBase<NocturnBloodAdd>
    {
        [DataField]
        public float BloodAmount = 1.5f;

        public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
            => Loc.GetString("imperial-medieval-chemistry-bloodadd", ("amount", BloodAmount.ToString()));
    }

    public sealed partial class NocturnBloodAddSystem : EntityEffectSystem<MetaDataComponent, NocturnBloodAdd>
    {
        protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<NocturnBloodAdd> args)
        {
            if (TryComp<NocturnComponent>(entity, out var blood))
                blood.BloodLevel += args.Effect.BloodAmount;
        }
    }
}
