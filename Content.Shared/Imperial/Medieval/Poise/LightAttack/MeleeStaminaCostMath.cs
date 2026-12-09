using Content.Shared.Imperial.Medieval.SmithingSystem.Behaviours;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public static class MeleeStaminaCostMath
{
    public readonly record struct AttackStats(
        float HealthDamage,
        int PoiseDamage,
        float AttackCycle,
        float Reach,
        float ArmorPiercing,
        float? ChargeMobility);

    public static float CalculatePrimaryScore(MeleeStaminaBalancePrototype balance, AttackStats stats)
    {
        return balance.HealthDamageWeight * (stats.HealthDamage / balance.ReferenceHealthDamage)
            + balance.PoiseDamageWeight * (stats.PoiseDamage / balance.ReferencePoiseDamage)
            + balance.AttackCycleWeight * (stats.AttackCycle / balance.ReferenceAttackCycle);
    }

    public static float CalculateWeaponScore(MeleeStaminaBalancePrototype balance, AttackStats stats, bool charged)
    {
        var reachAdjustment = balance.ReachWeight * (stats.Reach / balance.ReferenceReach - 1f);
        var armorPiercingAdjustment = stats.ArmorPiercing > 0f
            ? balance.ArmorPiercingWeight * (stats.ArmorPiercing / balance.ReferenceArmorPiercing - 1f)
            : 0f;
        var mobilityWeight = charged ? balance.ChargeMobilityWeight : balance.LightMobilityWeight;
        var mobilityAdjustment = stats.ChargeMobility is { } mobility
            ? mobilityWeight * (1f - mobility / balance.ReferenceChargeMobility)
            : 0f;
        var score = CalculatePrimaryScore(balance, stats)
            * (1f + reachAdjustment + armorPiercingAdjustment + mobilityAdjustment);
        return charged ? score * balance.ChargedScoreMultiplier : score;
    }

    public static int CalculateEffectiveTier(MeleeStaminaBalancePrototype balance, int materialTier, ItemQuality quality)
        => Math.Min(balance.MaxTier, materialTier + (int) quality - (int) ItemQuality.Good);

    public static float CalculateTierMultiplier(MeleeStaminaBalancePrototype balance, int effectiveTier)
    {
        var lowerTier = Math.Min(effectiveTier, balance.TierDiscountBreakpoint);
        var lowerMultiplier = MathF.Pow(1f - balance.TierDiscount, lowerTier - 1);
        var upperSteps = effectiveTier - lowerTier;
        return lowerMultiplier * MathF.Pow(1f - balance.UpperTierDiscount, upperSteps);
    }

    public static float CalculateStaminaCost(MeleeStaminaBalancePrototype balance, float score, int effectiveTier)
    {
        if (!float.IsFinite(score) || score <= 0f)
            return float.NaN;

        var exponent = score <= 1f ? balance.LowerExponent : balance.UpperExponent;
        var cost = balance.BaseCost * MathF.Pow(score, exponent) * CalculateTierMultiplier(balance, effectiveTier);
        var increment = balance.RoundingIncrement;
        var rounded = MathF.Round(cost / increment, MidpointRounding.AwayFromZero) * increment;
        return MathF.Max(increment, rounded);
    }

    public static float ResolveCost(
        MeleeStaminaBalancePrototype balance,
        AttackStats stats,
        int materialTier,
        ItemQuality quality,
        bool charged)
    {
        if (materialTier < balance.MinMaterialTier || materialTier > balance.MaxMaterialTier || !Enum.IsDefined(quality))
            return float.NaN;
        if (!IsNonNegative(stats.HealthDamage) || stats.PoiseDamage < 0 || !IsNonNegative(stats.ArmorPiercing))
            return float.NaN;
        if (!IsNonNegative(stats.Reach) || !float.IsFinite(stats.AttackCycle) || stats.AttackCycle <= 0f)
            return float.NaN;
        if (stats.ChargeMobility is { } mobility && !(mobility is >= 0f and <= 1f))
            return float.NaN;

        var score = CalculateWeaponScore(balance, stats, charged);
        return CalculateStaminaCost(balance, score, CalculateEffectiveTier(balance, materialTier, quality));
    }

    private static bool IsNonNegative(float value) => float.IsFinite(value) && value >= 0f;
}
