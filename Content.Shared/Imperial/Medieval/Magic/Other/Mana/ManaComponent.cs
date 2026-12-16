using Content.Shared.Alert;
using Robust.Shared.Analyzers;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause(Dirty = true)]
public sealed partial class ManaComponent : Component
{
    public const float DefaultRegenMultiplier = 1f;
    public const float DefaultRaceCompensator = 1f;

    [DataField] public float RegenRaceModifier = 1f;
    [DataField] public float MaxManaRaceModifier = 1f;

    [DataField, AutoNetworkedField] public float Mana;

    // Legacy prototype input and server compatibility fields; effective state is ManaStatsComponent.
    [DataField] public float MaxMana = 100f;
    [DataField] public float Regen = 2.5f;
    [DataField] public float RegenMultiplier = 1f;
    [DataField] public float RaceTimeCompensator = 1f;
    [DataField("reloadTime")] public TimeSpan ReloadTime = TimeSpan.FromSeconds(1);
    [DataField] public ProtoId<AlertPrototype> ManaAlert = "Mana";

    [AutoNetworkedField, AutoPausedField] public TimeSpan EndTime;
    [AutoNetworkedField] public bool IsManaCritical;
    [AutoNetworkedField] public bool PredictedUpkeepStopped;
}
