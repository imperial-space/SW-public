using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Exposes Core's sequence options on the example actions in debug_skills.yml.</summary>
// Параметры серии для примеров действий в debug_skills.yml.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DebugCombatSkillComponent : Component
{
    // Count the first activation toward the limit.
    // Максимальное число активаций в серии, включая первую.
    [DataField, AutoNetworkedField] public int MaxActivations = CombatSkillSequenceOptions.Default.MaxActivations;

    // Interrupt on poise break and prevent activation while penalties last.
    // При сломе стойки прервать серию и запретить новую, пока действуют штрафы.
    [DataField, AutoNetworkedField] public bool CancelOnPoiseBreak = CombatSkillSequenceOptions.Default.CancelOnPoiseBreak;

    // Require combat mode and end the sequence when leaving it.
    // Требовать боевой режим. При выходе из него серия прерывается.
    [DataField, AutoNetworkedField] public bool RequireCombatMode = CombatSkillSequenceOptions.Default.RequireCombatMode;

    // Require noncritical stamina even when the skill is free.
    // Требовать запас выносливости выше критического уровня даже для бесплатного навыка.
    [DataField, AutoNetworkedField] public bool RequireNonCriticalStamina = CombatSkillSequenceOptions.Default.RequireNonCriticalStamina;

    // Allow activation during attack recovery.
    // Разрешить активацию, пока оружие восстанавливается после атаки.
    [DataField, AutoNetworkedField] public bool AllowDuringRecovery = CombatSkillSequenceOptions.Default.AllowDuringRecovery;

    // Allow activation while blocking.
    // Разрешить активацию во время блока.
    [DataField, AutoNetworkedField] public bool AllowDuringBlocking = CombatSkillSequenceOptions.Default.AllowDuringBlocking;

    // Allow shield stance independently of blocking.
    // Разрешить активацию в защитной стойке со щитом. Проверяется отдельно от блока.
    [DataField, AutoNetworkedField] public bool AllowDuringShieldStance = CombatSkillSequenceOptions.Default.AllowDuringShieldStance;

    // Allow activation during windup. Feints have a separate setting.
    // Разрешить активацию во время замаха. Для паузы финта есть отдельная настройка.
    [DataField, AutoNetworkedField] public bool AllowDuringWindup = CombatSkillSequenceOptions.Default.AllowDuringWindup;

    // Allow activation during the same weapon’s feint pause.
    // Разрешить активацию во время паузы финта с тем же оружием.
    [DataField, AutoNetworkedField] public bool AllowDuringFeint = CombatSkillSequenceOptions.Default.AllowDuringFeint;

    // Bind the sequence to one strike so later inputs modify it.
    // Привязать серию к одному удару. Повторные активации изменяют уже начатую атаку.
    [DataField, AutoNetworkedField] public bool UseAttackBoundSequence = CombatSkillSequenceOptions.Default.UseAttackBoundSequence;

    // Stop accepting changes this many seconds before impact.
    // За сколько секунд до удара прекратить приём изменений атаки.
    [DataField, AutoNetworkedField] public float MinimumRemainingWindup = CombatSkillSequenceOptions.Default.MinimumRemainingWindup;

    // Wait for automatic follow-up strikes before ending the sequence.
    // Дождаться завершения автоматических ударов, прежде чем завершить серию.
    [DataField, AutoNetworkedField] public bool WaitForStrikes = CombatSkillSequenceOptions.Default.WaitForStrikes;

    // Omitted fields use CombatSkillSequenceOptions.Default. The sequence snapshots these values at startup.
    // Если поле пропущено в YAML, используется значение из CombatSkillSequenceOptions.Default.
    // В начале серии система сохраняет эти настройки до её завершения.
    public CombatSkillSequenceOptions GetSequenceOptions() => new(
        MaxActivations: MaxActivations,
        CancelOnPoiseBreak: CancelOnPoiseBreak,
        RequireCombatMode: RequireCombatMode,
        RequireNonCriticalStamina: RequireNonCriticalStamina,
        AllowDuringRecovery: AllowDuringRecovery,
        AllowDuringBlocking: AllowDuringBlocking,
        AllowDuringShieldStance: AllowDuringShieldStance,
        AllowDuringWindup: AllowDuringWindup,
        AllowDuringFeint: AllowDuringFeint,
        UseAttackBoundSequence: UseAttackBoundSequence,
        MinimumRemainingWindup: MinimumRemainingWindup,
        WaitForStrikes: WaitForStrikes);
}
