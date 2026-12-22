using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Combat health and optional additional health in the critical state.</summary>
[RegisterComponent]
public sealed partial class NpcHealthComponent : Component
{
    [DataField]
    public ProtoId<NpcHealthPresetPrototype> HealthPreset = "NormalII";

    [DataField]
    public float? HealthOverride;

    [DataField]
    public float CriticalHealth;
}
