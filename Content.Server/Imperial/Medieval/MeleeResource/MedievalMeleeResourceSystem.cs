using Content.Server.Cult.Components;
using Content.Shared.Coordinates;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Imperial.DurabilityDisplay.Components;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Imperial.Medieval.MedievalItemRustComponent;
using Content.Shared.Imperial.Medieval.Wielding;
using Content.Shared.Interaction;
using Content.Shared.MedievalMeleeResource.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Server.Player;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.MedievalMeleeResource;

public sealed class MedievalMeleeResourceSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audioSystem = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly SharedWieldableSystem _wieldable = default!;
    [Dependency] private readonly AdvancedAttackSystem _advancedAttack = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalMeleeResourceComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<MedievalMeleeResourceComponent, ComponentStartup>(OnStart);
        SubscribeLocalEvent<MeleeWeaponComponent, ComponentStartup>(OnWeaponStart);
        SubscribeLocalEvent<MedievalMeleeRepairItemComponent, BeforeRangedInteractEvent>(OnUseInHand);
        SubscribeLocalEvent<MedievalMeleeRepairStructureComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<MedievalMeleeRepairStructureComponent, MeleeRepairDoAfterEvent>(OnIgnitionDoAfter);
    }

    private void OnInteractUsing(EntityUid uid, MedievalMeleeRepairStructureComponent comp, InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (!HasComp<MedievalMeleeResourceComponent>(args.Used))
            return;

        var doAfterArgs =
            new DoAfterArgs(EntityManager, args.User, 4f, new MeleeRepairDoAfterEvent(), uid, args.Used, uid)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true,
                BreakOnDropItem = true
            };

        _doAfterSystem.TryStartDoAfter(doAfterArgs);
        args.Handled = true;
    }

    private void OnIgnitionDoAfter(EntityUid uid,
        MedievalMeleeRepairStructureComponent comp,
        MeleeRepairDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        OnUse(args.Target, args.User, args.Used, comp.Resource);
        args.Handled = true;
    }

    public void OnUseInHand(EntityUid uid, MedievalMeleeRepairItemComponent comp, BeforeRangedInteractEvent args)
    {
        if (!args.CanReach)
            return;

        OnUse(args.Target, args.User, uid, comp.Resource);
    }

    public void OnUse(EntityUid? target, EntityUid user, EntityUid? used, float resources)
    {
        if (target is not { } targetEnt)
            return;
        if (!TryComp<MedievalMeleeResourceComponent>(targetEnt, out var resource))
            return;

        if (HasComp<MedievalMeleeRepairManComponent>(user))
            resource.Resource += resources * 2;
        else
        {
            resource.Resource += resources;
            resource.ResourceWaste = MathF.Min(resource.ResourceWaste * 1.05f, resource.MaxResource);
        }

        if (resource.Resource > resource.MaxResource)
            resource.Resource = resource.MaxResource;

        Dirty(targetEnt, resource);

        _audioSystem.PlayPvs(resource.EffectSoundOnRepair, targetEnt);

        CheckResource(targetEnt, resource);

        if (used is { } usedEnt && HasComp<MedievalMeleeRepairItemComponent>(usedEnt))
        {
            var deleteEnt = usedEnt;
            Timer.Spawn(0, () => QueueDel(deleteEnt));
        }
    }


    public void CheckResource(EntityUid uid, MedievalMeleeResourceComponent component)
    {
        if (TryComp<MedievalItemRustComponent>(uid, out var rustComponent))
        {
            rustComponent.RustPercentage = 1.0f - component.Resource / component.MaxResource;

            Dirty(uid, rustComponent);
        }

        var newDurability = DurabilityDisplayComponent.Durability.Broken;

        if (component.Resource > 100f)
        {
            SetConditionDamage(uid, component.UpDamage, component.UpWieldDamage);

            component.DamageState = "Up";
            newDurability = DurabilityDisplayComponent.Durability.Up;
        }
        else if (component.Resource > 80f)
        {
            SetConditionDamage(uid, component.FullDamage, component.FullWieldDamage);

            component.DamageState = "Full";
            newDurability = DurabilityDisplayComponent.Durability.Full;
        }
        else if (component.Resource > 60f)
        {
            SetConditionDamage(uid, component.AlmostFullDamage, component.AlmostFullWieldDamage);

            component.DamageState = "AlmostFull";
            newDurability = DurabilityDisplayComponent.Durability.AlmostFull;
        }
        else if (component.Resource > 40f)
        {
            SetConditionDamage(uid, component.DamagedDamage, component.DamagedWieldDamage);

            component.DamageState = "Damaged";
            newDurability = DurabilityDisplayComponent.Durability.Damaged;
        }
        else if (component.Resource > 20f)
        {
            SetConditionDamage(uid, component.BadlyDamagedDamage, component.BadlyDamagedWieldDamage);

            component.DamageState = "BadlyDamaged";
            newDurability = DurabilityDisplayComponent.Durability.BadlyDamaged;
        }
        else if (component.Resource > 0f)
        {
            SetConditionDamage(uid, component.BrokenDamage, component.BrokenWieldDamage);

            component.DamageState = "Broken";
            newDurability = DurabilityDisplayComponent.Durability.Broken;
        }

        if (component.Resource == 0)
        {
            _audioSystem.PlayStatic(
                component.EffectSoundOnBreak,
                Filter.Pvs(uid.ToCoordinates(), 1, EntityManager, _playerManager),
                uid.ToCoordinates(),
                true
            );

            QueueDel(uid);
        }

        if (TryComp<DurabilityDisplayComponent>(uid, out var dur))
        {
            dur.Dub = newDurability;
            Dirty(uid, dur);
        }
    }


    private void SetConditionDamage(EntityUid uid, DamageSpecifier damage, DamageSpecifier wieldBonus)
    {
        if (TryComp<MeleeWeaponComponent>(uid, out var weapon) && !weapon.Damage.Equals(damage))
        {
            weapon.Damage = damage;
            DirtyField(uid, weapon, nameof(MeleeWeaponComponent.Damage));
        }

        _wieldable.SetBonusDamage(uid, wieldBonus);
    }

    private void OnWeaponStart(EntityUid uid, MeleeWeaponComponent component, ComponentStartup args)
    {
        _advancedAttack.RefreshHeldMelee(uid, removing: false);

        if (HasComp<ExaminerComponent>(uid))
            return;

        EnsureComp<MedievalMeleeResourceComponent>(uid);
        EnsureComp<CultBloodMeleeComponent>(uid);
        EnsureComp<DurabilityDisplayComponent>(uid);
    }

    public void OnStart(EntityUid uid, MedievalMeleeResourceComponent component, ComponentStartup args)
    {
        if (TryComp<MeleeWeaponComponent>(uid, out var weapon))
        {
            if (component.BaseDamage is null)
                component.BaseDamage = weapon.Damage;

            RebuildDamageFromBase(uid, component, weapon);
        }

        if (TryComp<IncreaseDamageOnWieldComponent>(uid, out var wield))
        {
            if (component.BaseWieldBonus is null)
                component.BaseWieldBonus = wield.BonusDamage;

            RebuildWieldBonusFromBase(uid, component, wield);
        }

        Dirty(uid, component);
    }


    public void RebuildDamageFromBase(
        EntityUid uid,
        MedievalMeleeResourceComponent component,
        MeleeWeaponComponent? weapon = null)
    {
        if (weapon == null && !TryComp(uid, out weapon))
            return;

        var baseDamage = component.BaseDamage ?? weapon.Damage;
        var q = component.QualityMultiplier <= 0f ? 1f : component.QualityMultiplier;

        component.UpDamage = baseDamage * (q * component.UpModifier);
        component.FullDamage = baseDamage * (q * component.FullModifier);
        component.AlmostFullDamage = baseDamage * (q * component.AlmostFullModifier);
        component.DamagedDamage = baseDamage * (q * component.DamagedModifier);
        component.BadlyDamagedDamage = baseDamage * (q * component.BadlyDamagedModifier);
        component.BrokenDamage = baseDamage * (q * component.BrokenModifier);
    }

    public void RebuildWieldBonusFromBase(
        EntityUid uid,
        MedievalMeleeResourceComponent component,
        IncreaseDamageOnWieldComponent? wield = null)
    {
        if (wield == null && !TryComp(uid, out wield))
            return;

        var baseBonus = component.BaseWieldBonus ?? wield.BonusDamage;
        var q = component.QualityMultiplier <= 0f ? 1f : component.QualityMultiplier;
        var splitBaseDamage = TryComp<MedievalMeleeGripComponent>(uid, out var grip) && grip.DamageSplit
            ? component.BaseDamage ?? CompOrNull<MeleeWeaponComponent>(uid)?.Damage
            : null;

        component.UpWieldDamage = ScaleBonus(component.UpModifier);
        component.FullWieldDamage = ScaleBonus(component.FullModifier);
        component.AlmostFullWieldDamage = ScaleBonus(component.AlmostFullModifier);
        component.DamagedWieldDamage = ScaleBonus(component.DamagedModifier);
        component.BadlyDamagedWieldDamage = ScaleBonus(component.BadlyDamagedModifier);
        component.BrokenWieldDamage = ScaleBonus(component.BrokenModifier);

        DamageSpecifier ScaleBonus(float conditionModifier)
        {
            var multiplier = q * conditionModifier;
            return splitBaseDamage == null
                ? baseBonus * multiplier
                : MedievalMeleeGripSystem.ScaleSplitWieldBonus(splitBaseDamage, baseBonus, multiplier);
        }
    }

    private void OnMeleeHit(EntityUid uid, MedievalMeleeResourceComponent component, MeleeHitEvent args)
    {
        foreach (var hit in args.HitEntities)
            if (HasComp<Content.Server.Imperial.Medieval.Boss.BossEncounterComponent>(hit) &&
                EntityManager.System<Content.Server.Imperial.Medieval.Boss.BossTelegraphSystem>().TryGetArena(hit, out _))
                return;

        component.Resource -= component.ResourceWaste * CheckBadTarget(uid, component, args);

        if (component.Resource < 0f)
            component.Resource = 0f;
        else if (component.Resource > component.MaxResource)
            component.Resource = component.MaxResource;

        Dirty(uid, component);
        CheckResource(uid, component);
        // Full
        // AlmostFull
        // Damaged
        // BadlyDamaged
        // Broken
    }

    public float CheckBadTarget(EntityUid uid, MedievalMeleeResourceComponent component, MeleeHitEvent args)
    {
        foreach (var hit in args.HitEntities)
        {
            if (TryComp<MedievalMeleeBadTargetComponent>(hit, out var target) &&
                target.SafeToHitGroup != component.SafeToHitGroup)
                return target.BreakMultiplier;
        }

        return 1.0f;
    }
}
