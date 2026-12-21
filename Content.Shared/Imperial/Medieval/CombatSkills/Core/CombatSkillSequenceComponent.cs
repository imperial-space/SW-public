using System.Linq;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Per-skill sequence timing and resource configuration.</summary>
// Временные параметры и затраты ресурсов для серии активаций навыка.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CombatSkillSequenceComponent : Component
{
    /// <summary>Stamina spent per activation. Leave empty for no cost or supply one value to repeat it.</summary>
    // Расход выносливости за активацию. Пустой массив означает отсутствие затрат, одно значение применяется ко
    // всем активациям.
    [DataField, AutoNetworkedField] public float[] StaminaCosts = [];
    /// <summary>Poise spent per activation, in activation order.</summary>
    // Расход стойки для каждой активации в порядке их выполнения.
    [DataField, AutoNetworkedField] public int[] PoiseCosts = [];
    /// <summary>Mana spent per activation, in activation order.</summary>
    // Расход маны для каждой активации в порядке их выполнения.
    [DataField, AutoNetworkedField] public float[] ManaCosts = [];
    /// <summary>Minimum seconds between ordinary activations in the same sequence.</summary>
    // Минимальный интервал в секундах между обычными активациями одной серии.
    [DataField, AutoNetworkedField] public float ActivationInterval;
    /// <summary>Seconds after an activation during which the sequence can continue.</summary>
    // Время в секундах после активации, в течение которого можно продолжить серию.
    [DataField, AutoNetworkedField] public float ActivationWindow = 1f;
    /// <summary>Seconds before a new sequence can start after cooldown begins.</summary>
    // Перезарядка между сериями в секундах.
    [DataField, AutoNetworkedField] public float Cooldown = 1f;

    public CombatSkillSequenceSettings GetSettings() => new()
    {
        StaminaCosts = (float[])StaminaCosts.Clone(),
        PoiseCosts = (int[])PoiseCosts.Clone(),
        ManaCosts = (float[])ManaCosts.Clone(),
        ActivationInterval = ActivationInterval,
        ActivationWindow = ActivationWindow,
        Cooldown = Cooldown,
    };
}

/// <summary>Runtime snapshot of a skill's sequence timing and resource costs.</summary>
// Сохранённые для текущей серии интервалы времени и затраты ресурсов.
[DataDefinition, Serializable, NetSerializable]
public sealed partial class CombatSkillSequenceSettings
{
    /// <summary>Stamina spent per activation. Leave empty for no cost or supply one value to repeat it.</summary>
    // Расход выносливости за активацию. Пустой массив означает отсутствие затрат, одно значение применяется ко
    // всем активациям.
    [DataField] public float[] StaminaCosts = [];
    /// <summary>Poise spent per activation, in activation order.</summary>
    // Расход стойки для каждой активации в порядке их выполнения.
    [DataField] public int[] PoiseCosts = [];
    /// <summary>Mana spent per activation, in activation order.</summary>
    // Расход маны для каждой активации в порядке их выполнения.
    [DataField] public float[] ManaCosts = [];
    /// <summary>Minimum seconds between ordinary activations in the same sequence.</summary>
    // Минимальный интервал в секундах между обычными активациями одной серии.
    [DataField] public float ActivationInterval;
    /// <summary>Seconds after an activation during which the sequence can continue.</summary>
    // Время в секундах после активации, в течение которого можно продолжить серию.
    [DataField] public float ActivationWindow = 1f;
    /// <summary>Seconds before a new sequence can start after cooldown begins.</summary>
    // Перезарядка между сериями в секундах.
    [DataField] public float Cooldown = 1f;

    // Compatibility helper for tests and diagnostics that infer a count from per-use arrays.
    // В тестах число активаций можно определить по самому длинному массиву затрат.
    public int ActivationCount => Math.Max(
        1,
        Math.Max(StaminaCosts.Length, Math.Max(PoiseCosts.Length, ManaCosts.Length)));

    public bool IsValid() => IsValid(ActivationCount, allowRepeatedCost: false);

    /// <summary>Validates costs against the skill-owned activation count. A single cost may repeat for every use.</summary>
    // Проверяет затраты для заданного навыком числа активаций. Одно значение может применяться ко всем активациям.
    public bool IsValid(int maxActivations) => IsValid(maxActivations, allowRepeatedCost: true);

    private bool IsValid(int maxActivations, bool allowRepeatedCost)
    {
        if (maxActivations < 1 || !ValidSeconds(ActivationInterval) ||
            !ValidSeconds(ActivationWindow) || ActivationWindow <= 0f || !ValidSeconds(Cooldown))
            return false;

        if (!ValidLength(StaminaCosts.Length, maxActivations, allowRepeatedCost) ||
            !ValidLength(PoiseCosts.Length, maxActivations, allowRepeatedCost) ||
            !ValidLength(ManaCosts.Length, maxActivations, allowRepeatedCost))
            return false;

        return StaminaCosts.All(NonNegative) && PoiseCosts.All(cost => cost >= 0) && ManaCosts.All(NonNegative);
    }

    public CombatSkillResourceCost GetCost(int index) => new(
        GetCost(StaminaCosts, index),
        GetCost(PoiseCosts, index),
        GetCost(ManaCosts, index));

    private static float GetCost(float[] costs, int index) =>
        costs.Length == 0 ? 0f : costs[costs.Length == 1 ? 0 : index];

    private static int GetCost(int[] costs, int index) =>
        costs.Length == 0 ? 0 : costs[costs.Length == 1 ? 0 : index];

    // The template is not mutated by simulation. Clone arrays so live prototype changes
    // cannot modify the price of a sequence already in progress.
    // Симуляция не меняет шаблон. Копируем массивы, чтобы изменения прототипа во время игры не влияли на стоимость
    // уже начатой серии.
    public CombatSkillSequenceSettings Snapshot()
    {
        var copy = (CombatSkillSequenceSettings)MemberwiseClone();
        copy.StaminaCosts = (float[])StaminaCosts.Clone();
        copy.PoiseCosts = (int[])PoiseCosts.Clone();
        copy.ManaCosts = (float[])ManaCosts.Clone();
        return copy;
    }

    public bool HasSameValues(CombatSkillSequenceSettings other) =>
        ActivationInterval == other.ActivationInterval &&
        ActivationWindow == other.ActivationWindow &&
        Cooldown == other.Cooldown &&
        StaminaCosts.SequenceEqual(other.StaminaCosts) &&
        PoiseCosts.SequenceEqual(other.PoiseCosts) &&
        ManaCosts.SequenceEqual(other.ManaCosts);

    private static bool ValidLength(int length, int count, bool allowRepeatedCost) =>
        length == 0 || length == count || (allowRepeatedCost && length == 1);
    private static bool NonNegative(float value) => float.IsFinite(value) && value >= 0f;
    internal static bool ValidSeconds(float value) => NonNegative(value) && value <= int.MaxValue;
}

/// <summary>Skill-owned restrictions snapshotted by Core when a sequence begins.</summary>
// Ограничения навыка, которые модуль Core сохраняет в начале серии.
[Serializable, NetSerializable]
public readonly record struct CombatSkillSequenceOptions(
    int MaxActivations,
    bool CancelOnPoiseBreak,
    bool RequireCombatMode,
    bool RequireNonCriticalStamina,
    bool AllowDuringRecovery,
    bool AllowDuringBlocking,
    bool AllowDuringShieldStance,
    bool AllowDuringWindup,
    bool AllowDuringFeint,
    bool UseAttackBoundSequence = false,
    float MinimumRemainingWindup = 0.25f,
    bool WaitForStrikes = false)
{
    public static CombatSkillSequenceOptions Default => new(
        MaxActivations: 1,
        CancelOnPoiseBreak: false,
        RequireCombatMode: true,
        RequireNonCriticalStamina: false,
        AllowDuringRecovery: true,
        AllowDuringBlocking: true,
        AllowDuringShieldStance: true,
        AllowDuringWindup: true,
        AllowDuringFeint: true);
}

public readonly record struct CombatSkillResourceCost(float Stamina, int Poise, float Mana);
