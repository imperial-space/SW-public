using System.Linq;
using Content.Shared.Imperial.Medieval.ArmorPiercing;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.NPCCombat;

public sealed partial class NpcRangedAttackSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly GunSystem _guns = default!;
    [Dependency] private readonly NpcMeleeBudgetSystem _playerCombat = default!;

    private readonly Dictionary<EntityUid, ResolvedAttack> _attacks = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<NpcRangedAttackComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NpcRangedAttackComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<NpcRangedAttackComponent, AmmoShotEvent>(OnAmmoShot);
        InitializeProjectileBehaviors();
    }

    private void OnMapInit(Entity<NpcRangedAttackComponent> npc, ref MapInitEvent args)
    {
        if (!TryComp<GunComponent>(npc, out var gun) ||
            !TryComp<BasicEntityAmmoProviderComponent>(npc, out var ammo) ||
            !TryComp<RechargeBasicEntityAmmoComponent>(npc, out var recharge))
        {
            Log.Error($"Intrinsic ranged attack on {ToPrettyString(npc)} needs a Gun and a recharging basic ammo provider.");
            return;
        }

        var settings = npc.Comp;
        var timing = _prototypes.Index(settings.TimingPreset);
        var preset = _prototypes.Index(settings.DamageBudgetPreset);
        var staminaCost = (preset.PlayerStaminaCost ?? 0f) * settings.ShotStaminaMultiplier;
        if (!IsPositiveDuration(timing.FireDelay) || !IsPositiveDuration(timing.ReleaseCueTime) ||
            !IsPositiveDuration(timing.Recovery))
        {
            Log.Error($"Invalid ranged timing on {ToPrettyString(npc)}.");
            return;
        }

        if (!TryResolveAttack(settings, settings.DamageBudgetOverride ?? preset.DamageBudget, out var attack))
        {
            Log.Error($"Invalid ranged damage budget on {ToPrettyString(npc)}.");
            return;
        }

        if (!float.IsFinite(staminaCost) || staminaCost < 0f || settings.AmmoCapacity <= 0)
        {
            Log.Error($"Invalid shot stamina cost or ammo capacity on {ToPrettyString(npc)}.");
            return;
        }

        if (!IsPositiveDuration(settings.RechargeCooldown) || settings.ProjectileSpeed is not (> 0f and <= 200f) ||
            !IsValidProjectileBehavior(settings))
        {
            Log.Error($"Invalid ranged speed, recharge or projectile behavior on {ToPrettyString(npc)}.");
            return;
        }

        EnsureComp<RangedAttackWindupComponent>(npc);
        settings.FireDelay = timing.FireDelay;
        settings.ReleaseCueTime = timing.ReleaseCueTime;
        settings.Recovery = timing.Recovery;
        settings.PlayerShotStaminaCost = staminaCost;
        settings.WindupMovementMultiplier = float.IsFinite(settings.WindupMovementMultiplier)
            ? MathF.Max(0f, settings.WindupMovementMultiplier)
            : 1f;
        Dirty(npc, settings);

        _guns.ConfigureIntrinsicRangedGun((npc.Owner, gun), settings.ProjectileSpeed, timing.Recovery);
        ammo.Proto = _prototypes.Index(settings.ProjectileSprite).Ammo.Id;
        ammo.Capacity = settings.AmmoCapacity;
        _guns.UpdateBasicEntityAmmoCount(npc, settings.AmmoCapacity, ammo);
        recharge.RechargeCooldown = settings.RechargeCooldown;
        Dirty(npc, recharge);

        var poise = EnsureComp<PoiseDamageComponent>(npc);
        poise.RangedPoiseDamage = attack.Poise;
        Dirty(npc, poise);
        _attacks[npc] = attack;
        _playerCombat.InitializeRangedPossession(npc);
    }

    private void OnShutdown(Entity<NpcRangedAttackComponent> npc, ref ComponentShutdown args)
    {
        _attacks.Remove(npc);
        _playerCombat.RemoveRangedPossession(npc);
    }

    private void OnAmmoShot(Entity<NpcRangedAttackComponent> npc, ref AmmoShotEvent args)
    {
        if (!_attacks.TryGetValue(npc, out var attack))
            return;

        foreach (var projectile in args.FiredProjectiles)
        {
            if (!TryComp<ProjectileComponent>(projectile, out var shot))
                continue;

            shot.Damage = new DamageSpecifier(attack.Damage);
            if (attack.ArmorPiercing is { } armorPiercing)
            {
                var piercingDamage = EnsureComp<APDamageOnHitComponent>(projectile);
                piercingDamage.Damage = new DamageSpecifier(armorPiercing);
                Dirty(projectile, piercingDamage);
            }
            else
                RemComp<APDamageOnHitComponent>(projectile);

            ConfigureProjectileBehavior(npc, projectile, attack.Blast);
        }
    }

    private bool TryResolveAttack(NpcRangedAttackComponent settings, double value, out ResolvedAttack attack)
    {
        attack = default;
        if (!double.IsFinite(value) || value < 0 || value > int.MaxValue / 100d)
            return false;

        var profile = _prototypes.Index(settings.DamageProfile);
        var armorFraction = profile.ArmorPiercingDamageShares.Values.Sum(share => (double) share);
        var healthFraction = profile.HealthDamageShares.Values.Sum(share => (double) share);
        if (InvalidFraction(profile.PoiseShare) || armorFraction > 1d + NpcMeleeBudget.ShareTolerance)
            return false;
        if (profile.HealthDamageShares.Values.Any(InvalidFraction) ||
            profile.ArmorPiercingDamageShares.Values.Any(InvalidFraction))
            return false;

        var allocateHealth = armorFraction < 1d && Math.Abs(healthFraction - 1d) <= NpcMeleeBudget.ShareTolerance;
        if (!allocateHealth && armorFraction < 1d - NpcMeleeBudget.ShareTolerance)
            return false;

        var blastShare = settings.Explosion?.BudgetShare ?? 0f;
        if (InvalidFraction(blastShare) || settings.PoiseDamageMultiplier is not (>= 0f and <= 100f))
            return false;

        if (!TryResolveBlast(settings.Explosion, value * blastShare, out var blast))
            return false;

        var directHundredths = Math.Ceiling(value * (1d - blastShare) * 100d);
        var healthHundredths = directHundredths * (1d - profile.PoiseShare);
        var poise = NpcMeleeBudget.RoundDamageAmount(
            directHundredths / 100d * profile.PoiseShare * settings.PoiseDamageMultiplier);
        if (poise > int.MaxValue)
            return false;

        var shares = new List<NpcMeleeBudget.DamageShare>();
        if (allocateHealth)
        {
            var healthScale = (1d - armorFraction) / healthFraction;
            foreach (var (type, share) in profile.HealthDamageShares.OrderBy(pair => pair.Key))
                shares.Add(new NpcMeleeBudget.DamageShare(type.Id, healthScale * share, false));
        }
        foreach (var (type, share) in profile.ArmorPiercingDamageShares.OrderBy(pair => pair.Key))
            shares.Add(new NpcMeleeBudget.DamageShare(type.Id, share, true));

        var (damage, piercing) = NpcMeleeBudget.AllocateHealthDamage(healthHundredths, shares);
        attack = new ResolvedAttack(damage, piercing, (int)poise, blast);
        return true;
    }

    private static bool InvalidFraction(float fraction) => fraction is not (>= 0f and <= 1f);
    private static bool IsPositiveDuration(float seconds) => seconds is > 0f and <= 60f;
    private static bool IsValidProjectileBehavior(NpcRangedAttackComponent attack)
        => attack.ProjectileBehavior == NpcProjectileBehavior.Straight ||
           attack.ProjectileBehavior == NpcProjectileBehavior.Homing &&
           attack.HomingTurnRate is > 0f and <= 3600f && IsPositiveDuration(attack.HomingLifetime);

    private readonly record struct ResolvedAttack(DamageSpecifier Damage, DamageSpecifier? ArmorPiercing, int Poise, RangedBlast? Blast);
}
