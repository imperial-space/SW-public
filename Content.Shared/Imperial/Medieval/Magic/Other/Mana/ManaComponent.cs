using Content.Shared.Alert;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;


[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ManaComponent : Component
{
    public const float DefaultRegenMultiplier = 1f;

    [DataField]
    public float RegenRaceModifier = 1f;

    [DataField]
    public float MaxManaRaceModifier = 1f;

    [DataField, AutoNetworkedField]
    public float Mana = 0f;

    [DataField, AutoNetworkedField]
    public float MaxMana = 100f;

    [DataField, AutoNetworkedField]
    public float Regen = 1f;

    [DataField, AutoNetworkedField]
    public float RegenMultiplier = DefaultRegenMultiplier;


    [DataField]
    public ProtoId<AlertPrototype> ManaAlert = "Mana";


    [DataField("reloadTime")]
    public TimeSpan ReloadTime = TimeSpan.FromSeconds(1f);


    [ViewVariables]
    public Dictionary<EntityUid, float> CastedSpells = new();

    [ViewVariables]
    public TimeSpan EndTime = TimeSpan.FromSeconds(0f);

    [ViewVariables]
    public bool ModifiersApplied = false;
}
