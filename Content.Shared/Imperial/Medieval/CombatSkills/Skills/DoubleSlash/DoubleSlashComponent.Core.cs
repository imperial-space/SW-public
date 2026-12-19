using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DoubleSlashComponent : Component
{
    [DataField, AutoNetworkedField] public bool CancelOnPoiseBreak = true;
    [DataField, AutoNetworkedField] public bool RequireNonCriticalStamina = true;

    public CombatSkillSequenceOptions GetSequenceOptions() => new(
        MaxActivations: 1,
        CancelOnPoiseBreak: CancelOnPoiseBreak,
        RequireCombatMode: true,
        RequireNonCriticalStamina: RequireNonCriticalStamina,
        AllowDuringRecovery: false,
        AllowDuringBlocking: false,
        AllowDuringShieldStance: false,
        AllowDuringWindup: false,
        AllowDuringFeint: false,
        WaitForStrikes: true);
}
