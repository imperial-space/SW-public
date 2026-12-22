namespace Content.Shared.Imperial.Medieval.Magic.Mana;

/// <summary>Shared mana balance calculations, independent of ECS and prediction.</summary>
public static class ManaMath
{
    public const float MinimumRegen = 0.01f;
    public const float MinimumCapacity = 10f;
    public const float CriticalRecoveryFraction = 0.2f;

    public static bool IsNonNegative(float value) => float.IsFinite(value) && value >= 0f;

    public static float Stack(float accumulated, float contribution)
        => accumulated + (contribution - 1f);

    public static float Natural(float baseValue, float modifier)
        => Math.Max(0f, baseValue) * Math.Max(0f, modifier);

    public static float EquipmentContribution(float natural, float deviation, float modifier)
        => natural * deviation * Math.Max(0f, modifier);

    public static float Regen(float natural, float equipment, float overall)
        => Math.Max(MinimumRegen, (natural + equipment) * Math.Max(0f, overall));

    public static float Capacity(float natural, float equipment)
        => Math.Max(MinimumCapacity, natural + equipment);

    public static float Available(float mana, float reserved)
        => Math.Max(0f, mana - reserved);

    public static float ClampTransaction(float mana, float maximum, float reserved, float change)
        => Math.Clamp(mana + change, Math.Clamp(reserved, 0f, maximum), maximum);

    public static bool IsCritical(bool wasCritical, float mana, float maximum)
    {
        if (!(maximum > 0f))
            return false;

        if (mana <= 0f)
            return true;

        return wasCritical && mana < maximum * CriticalRecoveryFraction;
    }

    public static PassiveResult Passive(float mana, float maximum, float reserved, float regen,
        float selfConsumption, float externalConsumption, bool critical)
    {
        var net = regen - externalConsumption - (critical ? 0f : selfConsumption);
        var cancel = selfConsumption > 0f && (critical || -net > Available(mana, reserved));
        if (cancel)
            net = regen - externalConsumption;

        var result = ClampTransaction(mana, maximum, reserved, net);
        var nextCritical = IsCritical(critical, result, maximum);
        var stopUpkeep = cancel || (nextCritical && selfConsumption > 0f);
        return new PassiveResult(result, stopUpkeep, nextCritical) { CancelBeforePayment = cancel };
    }

    public readonly record struct PassiveResult(float Mana, bool CancelMaintained, bool Critical)
    {
        public bool CancelBeforePayment { get; init; }
    }
}
