namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Метка моба, принадлежащего конкретному фазовому энкаунтеру.
/// </summary>
[RegisterComponent, Access(typeof(BossPhaseEncounterSystem))]
public sealed partial class BossPhaseMobComponent : Component
{
    [ViewVariables]
    public EntityUid Encounter;

    [ViewVariables]
    public int PhaseIndex;
}
