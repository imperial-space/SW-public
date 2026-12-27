using Content.Shared.EntityEffects;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.EntityEffects;

public sealed partial class AddMagicEssence : EntityEffectBase<AddMagicEssence>
{
    [DataField]
    public Dictionary<EntProtoId, FixedPoint2> AddedEssences = [];

    [DataField]
    public float EssenceAddProbability;

    // Legacy spell prototypes still specify these. Passive essence comes from grimoire slots.
    [DataField]
    public Dictionary<EntProtoId, FixedPoint2> BonusEssences = [];

    [DataField]
    public float BonusAddProbability;

    public override string EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys) => "";
}
