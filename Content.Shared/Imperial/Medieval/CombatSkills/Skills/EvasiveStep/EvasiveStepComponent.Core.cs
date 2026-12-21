using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class EvasiveStepComponent : Component
{
    /// <summary>Maximum dashes per sequence, including the first dash.</summary>
    // Максимальное число рывков в серии, включая первый.
    [DataField, AutoNetworkedField] public int MaxActivations = 2;

    /// <summary>Require combat mode to activate the skill.</summary>
    // Для активации навыка требуется боевой режим.
    [DataField, AutoNetworkedField] public bool RequireCombatMode = true;

    /// <summary>Prevent activation while stamina is critical.</summary>
    // Запретить активацию при критически низком уровне выносливости.
    [DataField, AutoNetworkedField] public bool RequireNonCriticalStamina = true;

    /// <summary>Allow a dash to extend a pending feint.</summary>
    // Разрешить рывком продлить текущий финт.
    [DataField, AutoNetworkedField] public bool AllowDuringFeint = true;

    /// <summary>Cancel the sequence if the user's poise breaks.</summary>
    // Прервать серию при сломе стойки персонажа.
    [DataField, AutoNetworkedField] public bool CancelOnPoiseBreak;

    /// <summary>Allow a dash during attack recovery.</summary>
    // Разрешить рывок во время восстановления после атаки.
    [DataField, AutoNetworkedField] public bool AllowDuringRecovery;

    /// <summary>Allow activation while blocking. CancelOnBlock separately controls ongoing movement.</summary>
    // Разрешить активацию во время блока. За прерывание начатого движения отдельно отвечает CancelOnBlock.
    [DataField, AutoNetworkedField] public bool AllowDuringBlocking;

    /// <summary>Allow activation while in shield stance.</summary>
    // Разрешить активацию в стойке со щитом.
    [DataField, AutoNetworkedField] public bool AllowDuringShieldStance;

    /// <summary>Allow activation during an attack windup.</summary>
    // Разрешить активацию во время замаха.
    [DataField, AutoNetworkedField] public bool AllowDuringWindup;


    /// <summary>Skip the weapon readiness check when activating the skill.</summary>
    // Пропустить проверку готовности оружия при активации навыка.
    [DataField, AutoNetworkedField] public bool BypassWeaponReadiness;

    /// <summary>While the dedicated attack is pending, use its modification deadline instead of the ordinary interval and window.</summary>
    // Пока удар навыка ещё не нанесён, использовать срок изменения атаки вместо обычного интервала и окна
    // активации.
    [DataField, AutoNetworkedField] public bool UseAttackBoundSequence = true;

    /// <summary>
    /// Minimum remaining windup needed to accept another dash. Increase this to give observers
    /// more time to receive the final schedule; decreasing it may delay remote swing prediction.
    /// Keep the initial windup and each extension long enough for movement to finish before this cutoff.
    /// </summary>
    // Минимальный остаток времени замаха для следующего рывка. Увеличение даёт наблюдателям больше времени на
    // получение итогового времени удара. Уменьшение может задержать предсказание удара на других клиентах.
    // Начальный замах и каждое продление должны позволять завершить движение до этого порога.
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
