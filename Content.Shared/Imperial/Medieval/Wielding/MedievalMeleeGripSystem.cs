using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Item;
using Content.Shared.MedievalMeleeResource.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Wielding;

public sealed class MedievalMeleeGripSystem : EntitySystem
{
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedWieldableSystem _wielding = default!;

    public override void Initialize()
    {
        base.Initialize();
        if (_net.IsServer)
            SubscribeLocalEvent<MeleeWeaponComponent, ComponentInit>(OnWeaponInit);
    }

    private void OnWeaponInit(EntityUid uid, MeleeWeaponComponent weapon, ComponentInit args)
    {
        if (!HasComp<ItemComponent>(uid) || HasComp<MultiHandedItemComponent>(uid))
            return;

        var grip = CompOrNull<MedievalMeleeGripComponent>(uid);
        var settings = GetGripSettings(CompOrNull<AdvancedLightAttackComponent>(uid), grip);
        if (!settings.Required && settings.DamagePercent == 0)
            return;

        EnsureComp<WieldableComponent>(uid);
        grip ??= EnsureComp<MedievalMeleeGripComponent>(uid);
        if (settings.Required)
            EnsureComp<MeleeRequiresWieldComponent>(uid);

        TryComp<IncreaseDamageOnWieldComponent>(uid, out var existingBonus);
        if (settings.DamagePercent == 0 || grip.DamageSplit || HasComp<MeleeRequiresWieldComponent>(uid) ||
            HasAuthoredBonus(existingBonus))
            return;

        var wieldBonus = GetPhysicalWieldShare(weapon.Damage, settings.DamagePercent);
        if (TryComp<MedievalMeleeResourceComponent>(uid, out var condition))
        {
            // Older maps can already have a durability baseline. Split that baseline before startup rebuilds the caches.
            var baseDamage = condition.BaseDamage ?? weapon.Damage;
            var baseBonus = ReferenceEquals(baseDamage, weapon.Damage)
                ? wieldBonus
                : GetPhysicalWieldShare(baseDamage, settings.DamagePercent);
            condition.BaseDamage = baseDamage - baseBonus;
            condition.BaseWieldBonus = baseBonus;
            Dirty(uid, condition);
        }

        weapon.Damage -= wieldBonus;
        DirtyField(uid, weapon, nameof(MeleeWeaponComponent.Damage));
        var bonus = existingBonus ?? AddComp<IncreaseDamageOnWieldComponent>(uid);
        _wielding.SetBonusDamage(uid, wieldBonus, bonus);
        grip.DamageSplit = true;
        Dirty(uid, grip);
    }

    public bool UsesWieldVerbOnly(EntityUid weapon)
        => TryComp<MedievalMeleeGripComponent>(weapon, out var grip) && grip.WieldVerbOnly;

    /// <summary>
    /// Restores the share moved out of base damage by the grip preset for effects that use the original base.
    /// </summary>
    public DamageSpecifier GetUnsplitBaseDamage(Entity<MeleeWeaponComponent> weapon)
    {
        var damage = weapon.Comp.Damage;
        if (TryComp<MedievalMeleeGripComponent>(weapon, out var grip) && grip.DamageSplit &&
            TryComp<IncreaseDamageOnWieldComponent>(weapon, out var wield))
            return damage + wield.BonusDamage;

        return damage;
    }

    public DamageSpecifier GetWieldBonusDamage(EntityUid weapon, DamageSpecifier bonus)
    {
        var multiplier = _damageable.UniversalMeleeDamageModifier;
        if (multiplier == 1f || !TryComp<MedievalMeleeGripComponent>(weapon, out var grip) || !grip.DamageSplit ||
            !TryComp<MeleeWeaponComponent>(weapon, out var melee))
            return bonus;

        return ScaleSplitWieldBonus(melee.Damage, bonus, multiplier);
    }

    public static DamageSpecifier ScaleSplitWieldBonus(DamageSpecifier baseDamage, DamageSpecifier bonus, float multiplier)
    {
        // Round the full damage once, then subtract what the one-handed hit already deals.
        var scaled = new DamageSpecifier();
        foreach (var (type, amount) in bonus.DamageDict)
        {
            var oneHanded = baseDamage.DamageDict.GetValueOrDefault(type);
            scaled.DamageDict[type] = (oneHanded + amount) * multiplier - oneHanded * multiplier;
        }

        return scaled;
    }

    private (bool Required, int DamagePercent) GetGripSettings(AdvancedLightAttackComponent? advanced,
        MedievalMeleeGripComponent? grip)
    {
        if ((advanced?.Preset ?? grip?.Preset) is not { } id)
            return default;

        var preset = _prototypes.Index(id);
        return (advanced?.RequiresTwoHandedGrip ?? preset.RequiresTwoHandedGrip,
            Math.Clamp(advanced?.TwoHandedDamagePercent ?? preset.TwoHandedDamagePercent, 0, 100));
    }

    private static bool HasAuthoredBonus(IncreaseDamageOnWieldComponent? bonus)
        => bonus?.BonusDamage is { } damage && damage.DamageDict.Values.Any(value => value != FixedPoint2.Zero);

    private static DamageSpecifier GetPhysicalWieldShare(DamageSpecifier damage, int percent)
    {
        var bonus = new DamageSpecifier();
        foreach (var (type, amount) in damage.DamageDict)
        {
            if (amount <= FixedPoint2.Zero || type is not ("Blunt" or "Slash" or "Piercing" or "Structural"))
                continue;

            var share = ((long) amount.Value * percent + 50) / 100;
            bonus.DamageDict[type] = FixedPoint2.FromHundredths((int) share);
        }

        return bonus;
    }
}
