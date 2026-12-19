using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class EvasiveStepComponent : Component
{
    [DataField, AutoNetworkedField] public int MaxActivations = 2;
    [DataField, AutoNetworkedField] public bool CancelOnPoiseBreak;
    [DataField, AutoNetworkedField] public bool RequireCombatMode = true;
    [DataField, AutoNetworkedField] public bool RequireNonCriticalStamina = true;
    [DataField, AutoNetworkedField] public bool AllowDuringRecovery;
    [DataField, AutoNetworkedField] public bool AllowDuringBlocking;
    [DataField, AutoNetworkedField] public bool AllowDuringShieldStance;
    [DataField, AutoNetworkedField] public bool AllowDuringWindup;
    [DataField, AutoNetworkedField] public bool AllowDuringFeint = true;

    [DataField, AutoNetworkedField] public bool BypassWeaponReadiness;

    /// <summary>While the dedicated attack is pending, use its modification deadline instead of the ordinary interval and window.</summary>
    [DataField, AutoNetworkedField] public bool UseAttackBoundSequence = true;

    /// <summary>
    /// Minimum remaining windup needed to accept another dash. Increase this to give observers
    /// more time to receive the final schedule; decreasing it may delay remote swing prediction.
    /// Keep the initial windup and each extension long enough for movement to finish before this cutoff.
    /// </summary>
    [DataField, AutoNetworkedField] public float MinimumRemainingWindup = 0.25f;

    public CombatSkillSequenceOptions GetSequenceOptions() => new(
        MaxActivations,
        CancelOnPoiseBreak,
        RequireCombatMode,
        RequireNonCriticalStamina,
        AllowDuringRecovery,
        AllowDuringBlocking,
        AllowDuringShieldStance,
        AllowDuringWindup,
        AllowDuringFeint,
        UseAttackBoundSequence,
        MinimumRemainingWindup);
}
