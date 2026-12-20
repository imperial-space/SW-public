using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Компонент предмета-спавнера фазового босса. При срабатывании запускает указанный энкаунтер.
/// </summary>
[RegisterComponent, Access(typeof(BossPhaseEncounterSystem))]
public sealed partial class BossPhaseEncounterTriggerComponent : Component
{
    [DataField(required: true)]
    public ProtoId<BossPhaseEncounterPrototype> EncounterPrototype = default!;

    /// <summary>
    /// If set, only a user with a matching ReligionMember component can activate this trigger.
    /// </summary>
    [DataField]
    public string? RequiredReligion;

    [ViewVariables]
    public bool Triggered;
}
