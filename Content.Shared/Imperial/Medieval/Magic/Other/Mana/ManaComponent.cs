using Content.Shared.Alert;
using Robust.Shared.Analyzers;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause(Dirty = true)]
public sealed partial class ManaComponent : Component
{
    public const float DefaultRegenMultiplier = 1f;

    [DataField] public float RegenRaceModifier = 1f;
    [DataField] public float MaxManaRaceModifier = 1f;
    [DataField] public float EquipmentRegenRaceModifier = 1f;
    [DataField] public float EquipmentCapacityRaceModifier = 1f;
    [DataField] public float OverallRegenRaceModifier = 1f;

    [DataField, AutoNetworkedField] public float Mana;

    // Base prototype inputs only; effective state is ManaStatsComponent.
    [DataField] public float MaxMana = 100f;
    [DataField] public float Regen = 2.5f;
    [DataField] public float RegenMultiplier = 1f;
    [DataField] public ProtoId<AlertPrototype> ManaAlert = "Mana";

    [AutoNetworkedField, AutoPausedField] public TimeSpan EndTime;
    [AutoNetworkedField] public bool IsManaCritical;
    [AutoNetworkedField] public bool PredictedUpkeepStopped;
}
