using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.ArmorPiercing;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Imperial.Medieval.SmithingSystem;
using Content.Shared.Imperial.Medieval.SmithingSystem.Behaviours;
using Content.Shared.Item;
using Content.Shared.MedievalMeleeResource.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Content.Shared.Wieldable.Components;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

public sealed partial class AdvancedAttackSystem
{
    private bool TryPayInitialStamina(EntityUid user, EntityUid weapon, AdvancedLightAttackComponent attack, MeleeWeaponComponent melee)
    {
        var cost = GetCommittedStaminaCost(user, weapon, attack, melee);
        if (!float.IsFinite(cost))
        {
            if (_net.IsServer)
                Log.Error($"Invalid advanced attack stamina cost for {ToPrettyString(weapon)}. Check its melee statistics, material tier, craftsmanship or manual cost.");
            return false;
        }

        // Exertion ignores armor and has no weapon origin, so hit defenses cannot intercept it.
        return cost <= 0f || _stamina.TryTakeStamina(user, cost, out attack.CommittedStamina, ignoreResist: true, log: false);
    }

    public float GetStaminaCost(EntityUid weapon, AdvancedLightAttackComponent attack, MeleeWeaponComponent melee)
    {
        if (attack.StaminaCost is { } cost)
            return ValidateStaminaOverride(cost);

        TryGetChargedAttack(weapon, out var charge, attack);
        return CalculateWeaponStaminaCost(weapon, attack, melee, charge, charged: false);
    }

    public float GetChargeStaminaCost(EntityUid weapon, AdvancedLightAttackComponent attack, MeleeWeaponComponent melee,
        ChargedAttackComponent charge)
    {
        if (attack.ChargeStaminaCost is { } cost)
            return ValidateStaminaOverride(cost);

        return CalculateWeaponStaminaCost(weapon, attack, melee, charge, charged: true);
    }

    private float CalculateWeaponStaminaCost(EntityUid weapon, AdvancedLightAttackComponent attack,
        MeleeWeaponComponent melee, ChargedAttackComponent? charge, bool charged)
    {
        if (!float.IsFinite(melee.AttackRate) || melee.AttackRate <= 0f)
            return float.NaN;

        var balance = _prototypes.Index(MeleeStaminaBalancePrototype.Default);
        var preset = _prototypes.Index(attack.Preset);
        var materialTier = attack.MaterialTier ?? balance.MinMaterialTier;
        var quality = CompOrNull<SmithQualityComponent>(weapon)?.Quality ?? ItemQuality.Good;
        var armorPiercing = TryComp<APDamageOnHitComponent>(weapon, out var piercing)
            ? GetHealthDamage(piercing.Damage, FixedPoint2.New(1))
            : 0f;
        var poise = CompOrNull<PoiseDamageComponent>(weapon);
        var poiseDamage = poise?.PoiseDamage ?? 0;
        var normalDamage = GetReferenceHealthDamage(weapon, attack, melee, preset);
        float? mobility = charge != null ? GetChargeMoveSpeedMultiplier(attack, charge) : null;

        // Both attacks are priced from their nominal cycle, independent of attack rate buffs and tick rounding.
        var attackCycle = 1f / melee.AttackRate + InputDelay + GetWindup(attack);
        if (charged && charge != null)
        {
            var damageMultiplier = GetChargeDamageMultiplier(attack, charge, 1f);
            var poiseMultiplier = poise?.HeavyPoiseMultiplier ?? 1f;
            if (!(damageMultiplier >= 0f) || !(poiseMultiplier >= 0f))
                return float.NaN;

            var (_, holdTime) = GetChargeTimes(attack, charge);
            attackCycle = GetChargedRecoverySeconds(attack, melee.AttackRate)
                + 2f * InputDelay + holdTime + GetChargeStrikeWindup(preset);
            normalDamage *= damageMultiplier;
            poiseDamage = PoiseSystem.ScaleMeleePoiseDamage(poiseDamage, poiseMultiplier, 1f);
        }

        var stats = new MeleeStaminaCostMath.AttackStats(
            normalDamage + armorPiercing, poiseDamage, attackCycle, melee.Range, armorPiercing, mobility);
        return MeleeStaminaCostMath.ResolveCost(balance, stats, materialTier, quality, charged);
    }

    private float GetReferenceHealthDamage(EntityUid weapon, AdvancedLightAttackComponent attack,
        MeleeWeaponComponent melee, AdvancedAttackPresetPrototype preset)
    {
        // Durability already stores the permanent damage before condition and craftsmanship scale the hit.
        var resource = CompOrNull<MedievalMeleeResourceComponent>(weapon);
        var baseDamage = resource?.BaseDamage ?? melee.Damage;
        var damage = GetHealthDamage(baseDamage, melee.ClickDamageModifier);
        var requiresGrip = attack.RequiresTwoHandedGrip ?? preset.RequiresTwoHandedGrip;
        if (!requiresGrip && !HasComp<MeleeRequiresWieldComponent>(weapon) && !HasComp<MultiHandedItemComponent>(weapon))
            return damage;

        var bonus = resource?.BaseWieldBonus ?? CompOrNull<IncreaseDamageOnWieldComponent>(weapon)?.BonusDamage;
        return bonus == null ? damage : damage + GetHealthDamage(bonus, melee.ClickDamageModifier);
    }

    private static float GetHealthDamage(DamageSpecifier damage, FixedPoint2 modifier)
    {
        var total = FixedPoint2.Zero;
        foreach (var (type, amount) in damage.DamageDict)
        {
            // Structural damage applies to objects such as walls and shields.
            if (type != "Structural")
                total += amount * modifier;
        }
        return total.Float();
    }

    private static float ValidateStaminaOverride(float cost)
        => float.IsFinite(cost) && cost >= 0f ? cost : float.NaN;
}
