using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>One weighted damage budget calculation for normal and heavy NPC attacks.</summary>
public static class NpcMeleeBudget
{
    public const double ShareTolerance = 0.000001;
    private const double MaximumBudget = int.MaxValue / 100d;

    public static float GetPlayerStaminaCost(IPrototypeManager prototypes, NpcMeleeAttackComponent attack, double budget)
    {
        if (attack.DamageBudgetOverride == null && attack.DamageBudget == null &&
            prototypes.Index(attack.DamageBudgetPreset).PlayerStaminaCost is >= 0f and <= float.MaxValue and var cost)
            return cost;

        // Dagger and standard player weapon costs anchor the low end of this curve.
        // The cap leaves room to pay a heavy attack with the default stamina threshold.
        return budget <= 0d ? 0f : Math.Clamp(MathF.Round(0.5f + 0.75f * MathF.Sqrt((float) budget),
            MidpointRounding.AwayFromZero), 1f, 20f);
    }

    public static bool TryResolve(IPrototypeManager prototypes, NpcMeleeAttackComponent attack, out double budget,
        NpcHeavyAttackComponent? heavyAttack = null)
    {
        budget = 0;
        var damageBudget = attack.DamageBudgetOverride ?? attack.DamageBudget ??
            prototypes.Index(attack.DamageBudgetPreset).DamageBudget;
        if (!double.IsFinite(damageBudget) || damageBudget < 0 || damageBudget > MaximumBudget)
            return false;

        var resolvedBudget = damageBudget;
        if (heavyAttack != null)
        {
            var multiplier = heavyAttack.HeavyDamageMultiplierOverride ??
                prototypes.Index(heavyAttack.HeavyDamageMultiplier).Multiplier;
            if (multiplier is not (>= 0f and <= float.MaxValue))
                return false;

            resolvedBudget *= multiplier;
            if (resolvedBudget > MaximumBudget)
                return false;
        }

        budget = resolvedBudget;
        return true;
    }

    public static bool TryCalculate(double budget, NpcDamageProfilePrototype profile, NpcMeleeAttackComponent attack,
        out (DamageSpecifier Damage, int PoiseDamage, DamageSpecifier? ArmorPiercingDamage) result,
        float? poiseDamageMultiplierOverride = null)
    {
        result = default;
        var specialShares = attack.SpecialDamageShares
            .Select(pair => new DamageShare(pair.Key.Id, pair.Value, false));
        if (!attack.SpecialDamageShares.ContainsKey("Radiation"))
        {
            if (!(attack.RadiationHealthShare is >= 0f and <= 1f))
                return false;

            if (attack.RadiationHealthShare > 0f)
                specialShares = specialShares.Append(new DamageShare("Radiation", attack.RadiationHealthShare, false));
        }

        var reservedShares = specialShares.OrderBy(share => new ProtoId<DamageTypePrototype>(share.Type)).ToList();
        reservedShares.AddRange(attack.ArmorPiercingDamageShares.OrderBy(pair => pair.Key)
            .Select(pair => new DamageShare(pair.Key.Id, pair.Value, true)));

        if (reservedShares.Any(share => share.Fraction is not (>= 0d and <= 1d)))
            return false;

        var reservedFraction = reservedShares.Sum(share => share.Fraction);
        if (reservedFraction > 1d + ShareTolerance)
            return false;

        // Heavy attacks pass their multiplied budget in, so each attack rounds its own budget once.
        var budgetHundredths = Math.Ceiling(budget * 100d);
        var poiseShare = (double) profile.PoiseShare;
        var poiseBudget = budgetHundredths * poiseShare / 100d;
        var poiseMultiplier = poiseDamageMultiplierOverride ?? attack.PoiseDamageMultiplier;
        if (poiseMultiplier is not (>= 0f and <= float.MaxValue))
            return false;

        var poise = RoundDamageAmount(poiseBudget * poiseMultiplier);
        if (poise > int.MaxValue)
            return false;

        var healthHundredths = budgetHundredths * (1d - poiseShare);

        var physicalShare = (double) profile.Blunt + profile.Slash + profile.Piercing;
        var physicalScale = Math.Max(1d - reservedFraction, 0d) / physicalShare;
        var shares = new List<DamageShare>(3 + reservedShares.Count)
        {
            new("Blunt", profile.Blunt * physicalScale, false),
            new("Slash", profile.Slash * physicalScale, false),
            new("Piercing", profile.Piercing * physicalScale, false),
        };
        shares.AddRange(reservedShares);

        var (damage, armorPiercingDamage) = AllocateHealthDamage(healthHundredths, shares, keepZeroShares: 3);
        result = (damage, (int) poise, armorPiercingDamage);
        return true;
    }

    public static (DamageSpecifier Damage, DamageSpecifier? ArmorPiercing) AllocateHealthDamage(
        double healthHundredths, IReadOnlyList<DamageShare> shares, int keepZeroShares = 0)
    {
        // Normalize the configured float shares before allocating integer hundredths.
        var totalShare = shares.Sum(share => share.Fraction);
        if (totalShare <= 0d)
            return (new DamageSpecifier(), null);

        var healthToDistribute = (int) RoundDamageAmount(healthHundredths);
        var damageByShare = new int[shares.Count];
        var remainders = new double[shares.Count];
        for (var i = 0; i < shares.Count; i++)
        {
            var exact = healthHundredths * (shares[i].Fraction / totalShare);
            var whole = (int) Math.Floor(exact);
            damageByShare[i] = whole;
            remainders[i] = exact - whole;
            healthToDistribute -= whole;
        }

        // Assign the remaining hundredths to the largest fractional shares.
        // Ties follow profile damage first, then special and armor-piercing damage in prototype ID order.
        while (healthToDistribute > 0)
        {
            var largest = 0;
            for (var i = 1; i < remainders.Length; i++)
            {
                if (remainders[i] > remainders[largest])
                    largest = i;
            }

            damageByShare[largest]++;
            remainders[largest] = -1d;
            healthToDistribute--;
        }

        var damage = new DamageSpecifier();
        DamageSpecifier? armorPiercingDamage = null;
        for (var i = 0; i < shares.Count; i++)
        {
            // Preserve the three physical keys even when they receive zero damage.
            if (i >= keepZeroShares && damageByShare[i] == 0)
                continue;

            var share = shares[i];
            var destination = share.ArmorPiercing ? armorPiercingDamage ??= new DamageSpecifier() : damage;
            destination.DamageDict[share.Type] = destination.DamageDict.GetValueOrDefault(share.Type)
                + FixedPoint2.FromHundredths(damageByShare[i]);
        }

        return (damage, armorPiercingDamage);
    }

    public static double RoundDamageAmount(double amount)
    {
        // Honor midpoints represented by a float share without rounding the whole distribution to float precision.
        var singlePrecision = (float) amount;
        return Math.Round(singlePrecision % 1f == 0.5f ? singlePrecision : amount, MidpointRounding.AwayFromZero);
    }

    public readonly record struct DamageShare(string Type, double Fraction, bool ArmorPiercing);
}
