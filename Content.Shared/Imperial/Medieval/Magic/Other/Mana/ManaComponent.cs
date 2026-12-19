using Content.Shared.Alert;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Magic.Mana;


[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ManaComponent : Component
{
    public const float DefaultRegenMultiplier = 10f;

    [DataField]
    public float RegenRaceModifier = 1f;

    [DataField]
    public float MaxManaRaceModifier = 1f;

    [DataField, AutoNetworkedField]
    public float Mana = 0f;

    [DataField, AutoNetworkedField]
    public float MaxMana = 100f;

    [DataField, AutoNetworkedField]
    public float Regen = 0.25f;

    [DataField, AutoNetworkedField]
    public float RegenMultiplier = DefaultRegenMultiplier;


    [DataField]
    public ProtoId<AlertPrototype> ManaAlert = "Mana";


    [DataField("reloadTime")]
    public TimeSpan ReloadTime = TimeSpan.FromSeconds(10f);


    // Active channeled-spell reservations must be visible to the predicting client
    // so skill payments cannot spend mana already committed to a spell.
    [ViewVariables, AutoNetworkedField]
    public Dictionary<EntityUid, float> CastedSpells = new();

    // The next regeneration timestamp is simulation-time state and must reconcile
    // with the server, including entities that are paused.
    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan EndTime = TimeSpan.FromSeconds(0f);

    [ViewVariables]
    public bool ModifiersApplied = false;
}
