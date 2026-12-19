namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>Deterministic Guard Power accounting in simulation time.</summary>
public static class GuardPowerMath
{
    public static float ValueAt(float value, float capacity, float rate, TimeSpan checkpoint, TimeSpan now)
    {
        if (capacity <= 0f)
            return 0f;

        var elapsed = Math.Max(0d, (now - checkpoint).TotalSeconds);
        return (float) Math.Clamp(value + elapsed * rate, 0d, capacity);
    }

    public static float WithCapacity(float value, float oldCapacity, float newCapacity)
    {
        if (newCapacity <= 0f)
            return 0f;

        // The first eligible preset starts full. Afterwards, changing equipment
        // preserves the remaining fraction, including a completely depleted guard.
        return oldCapacity <= 0f
            ? newCapacity
            : Math.Clamp(value / oldCapacity, 0f, 1f) * newCapacity;
    }

    public static float HitCost(MedievalBlock block, int poiseDamage)
    {
        var multiplier = block.Active ? 1f : 1.5f;
        if (block.Shield != null)
        {
            multiplier = block.Active
                ? block.Profile.GuardPowerActiveHitCostMultiplier
                : block.Profile.GuardPowerPassiveHitCostMultiplier;
        }

        return Math.Max(0, poiseDamage) * Math.Max(0f, multiplier);
    }

    public static float Rate(MedievalBlock? guard, float recovery, float weaponDrain, bool shieldStance)
    {
        if (guard is not { } block)
            return recovery;

        if (block.Active)
            return 0f;

        if (block.Shield == null)
            return -weaponDrain;

        return shieldStance ? 0f : -Math.Max(0f, block.Profile.GuardPowerPassiveDrain);
    }
}
