using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DoubleSlashComponent : Component
{
    /// <summary>Cancel the sequence if the user's poise breaks.</summary>
    // Прервать серию при сломе стойки персонажа.
    [DataField, AutoNetworkedField] public bool CancelOnPoiseBreak = true;
    /// <summary>Prevent activation while stamina is critical.</summary>
    // Запретить активацию при критически низком уровне выносливости.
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
