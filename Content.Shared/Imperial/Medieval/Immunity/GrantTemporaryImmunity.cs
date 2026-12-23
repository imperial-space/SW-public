using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Immunity;

public sealed partial class GrantTemporaryImmunity : EventEntityEffect<GrantTemporaryImmunity>
{
    [DataField(required: true)]
    public float Bonus;

    [DataField(required: true)]
    public float DurationPerUnit;

    [DataField]
    public string Group = "HealthyFood";

    protected override string? ReagentEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => null;
}
