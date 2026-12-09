using System.Linq;
using Content.Server.Damage.Components;
using Content.Server.Damage.Systems;
using Content.Server.Imperial.Medieval.Archery;
using Content.Server.MedievalPotionChecker.Components;
using Content.Server.Weapons.Melee;
using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Imperial.Medieval.Lances;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Item;
using Content.Shared.MedievalMeleeResource.Components;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.MeleeBetterExaminable
{
    public sealed partial class MeleeBetterExaminableSystem : EntitySystem
    {
        private static readonly ProtoId<AdvancedAttackPresetPrototype> SwordPreset = "Sword";

        [Dependency] private readonly AdvancedAttackSystem _advancedAttack = default!;
        [Dependency] private readonly DamageableSystem _damageable = default!;
        [Dependency] private readonly DamageExamineSystem _damageExamine = default!;
        [Dependency] private readonly IPrototypeManager _prototypes = default!;

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<MeleeWeaponComponent, ExaminedEvent>(OnExamine);
            SubscribeLocalEvent<ItemComponent, DamageExamineEvent>(OnAdditionalDamageExamine,
                after: [typeof(MeleeWeaponSystem), typeof(DamageOtherOnHitSystem), typeof(PoiseArcherySystem)]);
        }

        private void OnExamine(EntityUid uid, MeleeWeaponComponent component, ExaminedEvent args)
        {
            if (HasComp<ExaminerComponent>(uid) || HasComp<MedievalPotionCheckAbleComponent>(uid))
                return;

            if (!HasComp<ItemComponent>(uid))
            {
                OnNonItemExamine(uid, component, args);
                return;
            }

            if (component.Hidden || !component.Damage.DamageDict.Any(damage =>
                    damage.Key != "ParryAble" && damage.Value > FixedPoint2.Zero))
                return;

            TryComp<AdvancedLightAttackComponent>(uid, out var advanced);
            var requiresTwoHands = HasComp<MultiHandedItemComponent>(uid) ||
                                   HasComp<MeleeRequiresWieldComponent>(uid) && HasComp<WieldableComponent>(uid);

            using (args.PushGroup(nameof(MeleeBetterExaminableSystem)))
            {
                if (float.IsFinite(component.AttackRate) && component.AttackRate > 0f)
                    args.PushMarkup(Loc.GetString("medieval-melee-examine-speed", ("tier", Loc.GetString(GetAttackSpeedTier(component, advanced)))));

                var reachTier = component.Range switch
                {
                    < 1.10f => "medieval-melee-examine-range-very-short",
                    < 1.45f => "medieval-melee-examine-range-short",
                    < 1.60f => null,
                    < 2.15f => "medieval-melee-examine-range-long",
                    _ => "medieval-melee-examine-range-very-long",
                };
                if (float.IsFinite(component.Range) && reachTier != null)
                    args.PushMarkup(Loc.GetString("medieval-melee-examine-reach", ("tier", Loc.GetString(reachTier))));

                if (_advancedAttack.TryGetChargedAttack(uid, out var charge, advanced))
                {
                    var chargeTime = advanced == null ? charge.MaxAttackTime : _advancedAttack.GetChargeTimes(advanced, charge).Maximum;
                    var chargeTier = chargeTime switch
                    {
                        < 2.50f => "medieval-melee-examine-time-very-brief",
                        < 3.75f => "medieval-melee-examine-time-brief",
                        < 4.25f => null,
                        < 6.50f => "medieval-melee-examine-time-long",
                        _ => "medieval-melee-examine-time-very-long",
                    };
                    if (float.IsFinite(chargeTime) && chargeTier != null)
                        args.PushMarkup(Loc.GetString("medieval-melee-examine-charge-time", ("tier", Loc.GetString(chargeTier))));
                }

                if (advanced != null)
                    PushStaminaTier(args, "medieval-melee-examine-light-stamina", _advancedAttack.GetStaminaCost(uid, advanced, component));

                if (charge != null)
                {
                    var chargeCost = advanced == null
                        ? charge.StaminaDamage
                        : _advancedAttack.GetChargeStaminaCost(uid, advanced, component, charge);
                    PushStaminaTier(args, "medieval-melee-examine-charged-stamina", chargeCost);
                }

                PushCondition(uid, args);

                if (requiresTwoHands)
                    args.PushText(Loc.GetString("medieval-melee-examine-two-hands"));
                if (!HasComp<MeleeParryComponent>(uid))
                    args.PushText(Loc.GetString("medieval-melee-examine-no-parry"));
                if (!requiresTwoHands && !component.MustBeEquippedToUse && !component.ResetOnHandSelected)
                    args.PushText(Loc.GetString("medieval-melee-examine-dual-wield"));
            }
        }

        private string GetAttackSpeedTier(MeleeWeaponComponent weapon, AdvancedLightAttackComponent? advanced)
        {
            var startup = advanced == null ? 0f : AdvancedAttackSystem.InputDelay + _advancedAttack.GetWindup(advanced);
            var interval = 1.0 / weapon.AttackRate + startup;
            // Convert the original rate boundaries using the sword's preparation and wind-up.
            var swordWindup = _prototypes.Index(SwordPreset).Windup;
            var swordStartup = AdvancedAttackSystem.InputDelay + (float.IsFinite(swordWindup) ? MathF.Max(0f, swordWindup) : 0f);

            if (interval <= 1.0 / 1.30f + swordStartup)
                return "medieval-melee-examine-speed-very-fast";
            if (interval <= 1.0 / 1.10f + swordStartup)
                return "medieval-melee-examine-speed-fast";
            if (interval <= 1.0 / 0.90f + swordStartup)
                return "medieval-melee-examine-speed-normal";
            if (interval <= 1.0 / 0.65f + swordStartup)
                return "medieval-melee-examine-speed-slow";
            return "medieval-melee-examine-speed-very-slow";
        }

        private void PushStaminaTier(ExaminedEvent args, string label, float cost)
        {
            if (!float.IsFinite(cost))
                return;

            var (tier, color) = cost switch
            {
                < 3f => ("medieval-melee-examine-stamina-very-low", "#87CEFA"),
                < 5f => ("medieval-melee-examine-stamina-low", "green"),
                < 8f => ("medieval-melee-examine-stamina-moderate", "yellow"),
                < 14f => ("medieval-melee-examine-stamina-high", "orange"),
                _ => ("medieval-melee-examine-stamina-very-high", "red"),
            };
            args.PushMarkup(Loc.GetString(label, ("tier", Loc.GetString(tier)), ("color", color)));
        }

        private void PushCondition(EntityUid uid, ExaminedEvent args)
        {
            if (!TryComp<MedievalMeleeResourceComponent>(uid, out var resource))
                return;

            var line = resource.DamageState switch
            {
                "Up" => "medieval-melee-examine-legacy-sharpened",
                "Full" => "medieval-melee-examine-legacy-pristine",
                "AlmostFull" => "medieval-melee-examine-legacy-scratched",
                "Damaged" => "medieval-melee-examine-legacy-damaged",
                "BadlyDamaged" => "medieval-melee-examine-legacy-badly-damaged",
                "Broken" => "medieval-melee-examine-legacy-near-breaking",
                _ => null,
            };
            if (line != null)
                args.PushMarkup(Loc.GetString(line));
        }

        public bool TryAddMeleeDamageExamine(EntityUid uid, FormattedMessage message, DamageSpecifier baseDamage,
            FixedPoint2 lightDamageMultiplier)
        {
            if (!CanShowMeleeDamage(uid))
                return false;

            var poise = CompOrNull<PoiseDamageComponent>(uid);
            var lightPoise = poise?.PoiseDamage ?? 0;
            var twoHandedBonus = TryComp<LanceMeleeComponent>(uid, out var lance) && HasComp<WieldableComponent>(uid)
                ? lance.TwoHandedPoiseBonus : 0;
            var melee = Loc.GetString("damage-melee");
            if (!baseDamage.Empty || lightPoise > 0)
            {
                var lightDamage = baseDamage * lightDamageMultiplier;
                AddDamageSection(message, _damageable.ApplyUniversalAllModifiers(lightDamage), melee, lightPoise > 0);
                AddPoiseRows(message, lightPoise, twoHandedBonus, 1f, 1f);
            }

            var advanced = CompOrNull<AdvancedLightAttackComponent>(uid);
            if (!_advancedAttack.TryGetChargedAttack(uid, out var charge, advanced) || (baseDamage.Empty && lightPoise <= 0))
                return true;

            var fractions = GetMinimumChargeFractions(advanced, charge);
            var minimum = GetChargedDamage(baseDamage, _advancedAttack.GetChargeDamageMultiplier(advanced, charge, fractions.Damage));
            var maximum = GetChargedDamage(baseDamage, _advancedAttack.GetChargeDamageMultiplier(advanced, charge, 1f));
            var rows = new FormattedMessage();
            foreach (var type in minimum.DamageDict.Keys.Union(maximum.DamageDict.Keys))
            {
                if (type == "ParryAble")
                    continue;

                var minDamage = minimum.DamageDict.GetValueOrDefault(type);
                var maxDamage = maximum.DamageDict.GetValueOrDefault(type);
                if (minDamage != FixedPoint2.Zero || maxDamage != FixedPoint2.Zero)
                    AddDamageRow(rows, _prototypes.Index<DamageTypePrototype>(type).LocalizedName, minDamage, maxDamage);
            }
            AddPoiseRows(rows, lightPoise, twoHandedBonus, poise?.HeavyPoiseMultiplier ?? 1f, fractions.Poise);

            if (!rows.IsEmpty)
            {
                AddMarkupLine(message, Loc.GetString("medieval-melee-examine-charged-heading", ("melee", melee)));
                message.PushNewline();
                message.AddMessage(rows);
            }
            return true;
        }

        public bool TryAddThrownDamageExamine(EntityUid uid, FormattedMessage message, DamageSpecifier damage)
        {
            if (!CanShowMeleeDamage(uid))
                return false;

            var poise = GetThrownPoise(uid);
            if (poise <= 0)
                return false;

            AddDamageSection(message, damage, Loc.GetString("damage-throw"), hasPoise: true);
            AddPoiseRows(message, poise, 0, 1f, 1f);
            return true;
        }

        private void OnAdditionalDamageExamine(EntityUid uid, ItemComponent item, ref DamageExamineEvent args)
        {
            if (!CanShowMeleeDamage(uid))
                return;

            if (!HasComp<DamageOtherOnHitComponent>(uid))
                TryAddThrownDamageExamine(uid, args.Message, new DamageSpecifier());

            if (!TryComp<MeleeParryComponent>(uid, out var parry) || parry.ParriedPoiseDamage <= 0)
                return;

            AddMarkupLine(args.Message, Loc.GetString("medieval-melee-examine-parry-heading"));
            AddPoiseRows(args.Message, parry.ParriedPoiseDamage, 0, 1f, 1f);
        }

        private bool CanShowMeleeDamage(EntityUid uid)
            => HasComp<ItemComponent>(uid) && TryComp<MeleeWeaponComponent>(uid, out var weapon) && !weapon.Hidden &&
               !HasComp<ExaminerComponent>(uid) && !HasComp<MedievalPotionCheckAbleComponent>(uid);

        private int GetThrownPoise(EntityUid uid)
            => TryComp<PoiseImpactComponent>(uid, out var impact) && !impact.FromRangedWeapon &&
               !HasComp<ProjectileComponent>(uid) ? impact.PoiseDamage : 0;

        private (float Damage, float Poise) GetMinimumChargeFractions(AdvancedLightAttackComponent? advanced, ChargedAttackComponent charge)
        {
            if (advanced == null)
            {
                var ratio = charge.MaxAttackTime > 0f ? Math.Clamp(charge.MinAttackTime / charge.MaxAttackTime, 0f, 1f) : 1f;
                return (ratio, ratio);
            }

            var (minimum, maximum) = _advancedAttack.GetChargeTimes(advanced, charge);
            var min = TimeSpan.FromSeconds(minimum);
            return _advancedAttack.GetChargeFractions(advanced, min, min, TimeSpan.FromSeconds(maximum));
        }

        private DamageSpecifier GetChargedDamage(DamageSpecifier baseDamage, float multiplier)
        {
            var bonus = ChargedAttackSystem.GetChargeBonusDamage(baseDamage, multiplier);
            return _damageable.ApplyUniversalAllModifiers(baseDamage + bonus);
        }

        private void AddDamageSection(FormattedMessage message, DamageSpecifier damage, string mode, bool hasPoise)
        {
            if (hasPoise && damage.GetTotal() == FixedPoint2.Zero && !damage.AnyPositive())
                AddMarkupLine(message, Loc.GetString("damage-examine-type", ("type", mode)));
            else
                _damageExamine.AddDamageExamine(message, damage, mode);
        }

        private void AddPoiseRows(FormattedMessage message, int poise, int twoHandedBonus, float multiplier, float minimumFraction)
        {
            if (poise <= 0)
                return;

            var type = Loc.GetString("medieval-melee-examine-damage-poise");
            var minimum = PoiseSystem.ScaleMeleePoiseDamage(poise, multiplier, minimumFraction);
            var maximum = PoiseSystem.ScaleMeleePoiseDamage(poise, multiplier, 1f);
            if (twoHandedBonus == 0)
            {
                AddDamageRow(message, type, minimum, maximum);
                return;
            }

            AddDamageRow(message, type, minimum, maximum, Loc.GetString("medieval-melee-examine-grip-one"));
            var twoHanded = poise + twoHandedBonus;
            AddDamageRow(message, type,
                PoiseSystem.ScaleMeleePoiseDamage(twoHanded, multiplier, minimumFraction),
                PoiseSystem.ScaleMeleePoiseDamage(twoHanded, multiplier, 1f),
                Loc.GetString("medieval-melee-examine-grip-two"));
        }

        private void AddDamageRow(FormattedMessage message, string type, FixedPoint2 minimum, FixedPoint2 maximum, string? grip = null)
        {
            if (minimum == maximum)
            {
                AddMarkupLine(message, grip == null
                    ? Loc.GetString("damage-value", ("amount", minimum), ("type", type))
                    : Loc.GetString("medieval-melee-examine-damage-value-grip", ("amount", minimum), ("type", type), ("grip", grip)));
                return;
            }

            AddMarkupLine(message, grip == null
                ? Loc.GetString("medieval-melee-examine-damage-range", ("minimum", minimum), ("maximum", maximum), ("type", type))
                : Loc.GetString("medieval-melee-examine-damage-range-grip", ("minimum", minimum), ("maximum", maximum), ("type", type), ("grip", grip)));
        }

        private static void AddMarkupLine(FormattedMessage message, string markup)
        {
            if (!message.IsEmpty)
                message.PushNewline();
            message.AddMarkupOrThrow(markup);
        }

        private void OnNonItemExamine(EntityUid uid, MeleeWeaponComponent component, ExaminedEvent args)
        {
            var advanced = CompOrNull<AdvancedLightAttackComponent>(uid);
            if (_advancedAttack.TryGetChargedAttack(uid, out var charge, advanced))
            {
                var chargeTime = charge.MaxAttackTime;
                var chargeStaminaCost = charge.StaminaDamage;
                if (advanced != null)
                {
                    chargeTime = _advancedAttack.GetChargeTimes(advanced, charge).Maximum;
                    chargeStaminaCost = _advancedAttack.GetChargeStaminaCost(uid, advanced, component, charge);
                }

                args.PushMarkup(Loc.GetString("melee-examine-charge-time") + Math.Round(chargeTime, 2) + "[/color]");
                var chargeMultiplier = _advancedAttack.GetChargeDamageMultiplier(advanced, charge, 1f);
                args.PushMarkup(Loc.GetString("melee-examine-charge-damage") + Math.Round(chargeMultiplier, 2) + "[/color]");
                args.PushMarkup(Loc.GetString("melee-examine-charge-stamina") + Math.Round(chargeStaminaCost, 2) + "[/color]");
            }
            var totaldamage = 0;
            foreach (var damage in component.Damage.DamageDict)
            {
                totaldamage += damage.Value.Int();
            }
            if (totaldamage <= 0)
                return;
            args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-speed", ("amount", component.AttackRate)));
            args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-wide-damage", ("amount", 1)));
            args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-precise-damage", ("amount", component.ClickDamageModifier)));
            args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-reach", ("amount", component.Range)));
            if (component.ResetOnHandSelected)
                args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-no-dual-wield"));
            else
                args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-dual-wield"));

            if (!HasComp<MeleeParryComponent>(uid))
                args.PushMarkup(Loc.GetString("medieval-melee-examine-legacy-no-parry"));
            PushCondition(uid, args);
        }
    }
}
