using System.Linq;
using Content.Server.Imperial.Medieval.Magic;
using Content.Server.Imperial.Medieval.Magic.Triggers;
using Content.Server.Spawners.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Explosion.Components;
using Content.Shared.Imperial.Medieval.ArmorPiercing;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Projectiles;
using Content.Shared.Trigger.Components.Effects;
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
        SubscribeLocalEvent<NpcRangedAttackComponent, NpcRangedDeliveryEvent>(OnDelivery);
        SubscribeLocalEvent<NpcRangedAttackComponent, NpcRangedWindupStartedEvent>(OnWindupStarted);
        SubscribeLocalEvent<RangedAttackWindupComponent, RangedWindupFinishedEvent>(OnWindupFinished);
        SubscribeLocalEvent<NpcCrossbowReloadComponent, NpcCrossbowReloadDoAfterEvent>(OnCrossbowReloadFinished);
        SubscribeLocalEvent<NpcCrossbowReloadComponent, ComponentShutdown>(OnCrossbowReloadShutdown);
        InitializeProjectileBehaviors();
    }

    private void OnMapInit(Entity<NpcRangedAttackComponent> npc, ref MapInitEvent args)
    {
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

        if (!IsPositiveDuration(settings.RechargeCooldown))
        {
            Log.Error($"Invalid ranged recharge on {ToPrettyString(npc)}.");
            return;
        }

        if (!_prototypes.TryIndex(settings.ProjectilePreset, out var projectilePreset) ||
            !IsValidProjectileBehavior(settings, projectilePreset))
        {
            Log.Error($"Invalid ranged projectile preset or behavior on {ToPrettyString(npc)}.");
            return;
        }

        var gun = EnsureComp<GunComponent>(npc);
        var ammo = EnsureComp<BasicEntityAmmoProviderComponent>(npc);
        EnsureComp<RangedAttackWindupComponent>(npc);
        settings.FireDelay = timing.FireDelay;
        settings.ReleaseCueTime = timing.ReleaseCueTime;
        settings.Recovery = timing.Recovery;
        settings.PlayerShotStaminaCost = staminaCost;
        settings.WindupMovementMultiplier = float.IsFinite(settings.WindupMovementMultiplier)
            ? MathF.Max(0f, settings.WindupMovementMultiplier)
            : 1f;
        Dirty(npc, settings);

        _guns.ConfigureIntrinsicRangedGun((npc.Owner, gun), settings.UsesTravellingProjectile ? settings.ProjectileSpeed : 0f,
            timing.Recovery, projectilePreset.ReleaseSound);
        if (projectilePreset.Ammo is { } ammoPrototype)
            ammo.Proto = ammoPrototype.Id;
        ammo.Capacity = settings.AmmoCapacity;
        _guns.UpdateBasicEntityAmmoCount(npc, settings.AmmoCapacity, ammo);
        ConfigureAmmoReload(npc, projectilePreset.RechargeSound);

        var poise = EnsureComp<PoiseDamageComponent>(npc);
        poise.RangedPoiseDamage = attack.Poise;
        Dirty(npc, poise);
        _attacks[npc] = attack;
        _playerCombat.InitializeRangedPossession(npc);
    }

    private void OnShutdown(Entity<NpcRangedAttackComponent> npc, ref ComponentShutdown args)
    {
        RemoveCastingEffects(npc);
        if (!TerminatingOrDeleted(npc))
            RemComp<NpcCrossbowReloadComponent>(npc);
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

        var blastShare = settings.Explosion?.BudgetShare ?? 0f;
        if (InvalidFraction(blastShare) || settings.PoiseDamageMultiplier is not (>= 0f and <= 100f))
            return false;

        if (!TryResolveBlast(settings.Explosion, value * blastShare, out var blast))
            return false;

        if (settings.ProjectileBehavior == NpcProjectileBehavior.SpawnedExplosion)
        {
            if (blastShare != 1f || blast == null)
                return false;

            attack = new ResolvedAttack(new DamageSpecifier(), null, 0, blast);
            return true;
        }

        if (settings.DamageProfile is not { } profileId || !_prototypes.TryIndex(profileId, out var profile))
            return false;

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
    private bool IsValidProjectileBehavior(NpcRangedAttackComponent attack, NpcProjectilePresetPrototype preset)
    {
        if (!Enum.IsDefined(attack.WindupAnimation) || preset.ForwardEffectOffset is not (>= 0f and <= 30f))
            return false;

        if (!IsVisualEffect(preset.CastEffect) || !IsVisualEffect(preset.ForwardEffect))
            return false;

        if (attack.UsesTravellingProjectile)
        {
            if (preset.Ammo == null || preset.Hitscan != null || preset.SpawnedHitscan != null || preset.SpawnedExplosion != null)
                return false;

            if (attack.ProjectileSpeed is not (> 0f and <= 200f))
                return false;

            return attack.ProjectileBehavior == NpcProjectileBehavior.Straight ||
                (attack.HomingTurnRate is > 0f and <= 3600f && IsPositiveDuration(attack.HomingLifetime));
        }

        if (preset.Ammo != null)
            return false;

        if (attack.ProjectileBehavior == NpcProjectileBehavior.SpawnedExplosion)
        {
            if (preset.Hitscan != null || preset.SpawnedHitscan != null || preset.SpawnedExplosion is not { } source)
                return false;

            return IsVisualEffect(source.SpawnedEntity) && IsPositiveDuration(source.DetonationDelay);
        }

        if (preset.SpawnedExplosion != null || !_prototypes.TryIndex(preset.Hitscan, out var beam))
            return false;

        if (beam.MaxLength is not (> 0f and <= 1000f) || !IsValidHitscanAnimation(preset.HitscanAnimation))
            return false;

        return attack.ProjectileBehavior switch
        {
            NpcProjectileBehavior.Hitscan => preset.SpawnedHitscan == null,
            NpcProjectileBehavior.SpawnedHitscan => preset.SpawnedHitscan is { } spawn && IsValidSpawnedHitscan(spawn),
            _ => false,
        };
    }

    private bool IsValidSpawnedHitscan(NpcSpawnedHitscanSettings spawn)
    {
        if (!IsVisualEffect(spawn.SpawnedEntity) || spawn.SpawnCount is not (> 0 and <= 32))
            return false;

        if (spawn.MinSpawnRadius is not (>= 0f and <= 30f) || spawn.MaxSpawnRadius is not (> 0f and <= 30f) ||
            spawn.MaxSpawnRadius < spawn.MinSpawnRadius)
            return false;

        return IsPositiveDuration(spawn.SpawnFireDelay) && IsPositiveDuration(spawn.SpawnLifetime) &&
            spawn.SpawnLifetime > spawn.SpawnFireDelay;
    }

    private bool IsVisualEffect(EntProtoId? id)
    {
        if (id is not { } effect)
            return true;

        if (!_prototypes.TryIndex(effect, out var entity))
            return false;

        if (entity.TryGetComponent<ExplosiveComponent>(out _) || entity.TryGetComponent<ProjectileComponent>(out _) ||
            entity.TryGetComponent<DamageContactsComponent>(out _))
            return false;

        if (entity.TryGetComponent<ExplodeOnTriggerComponent>(out _) || entity.TryGetComponent<ExplosionOnTriggerComponent>(out _))
            return false;

        return !entity.TryGetComponent<BrarrierComponent>(out _) && !entity.TryGetComponent<SpawnOnDespawnComponent>(out _) &&
            !entity.TryGetComponent<SpawnEntityOnTriggerComponent>(out _);
    }

    private bool IsValidHitscanAnimation(NpcHitscanAnimationSettings animation)
    {
        if (!IsVisualEffect(animation.ImpactEffect))
            return false;

        if (animation.Type == NpcHitscanAnimation.Beam)
            return true;

        if (animation.Type != NpcHitscanAnimation.Lightning)
            return false;

        if (!IsPositiveDuration(animation.Lifetime) || animation.Intensity is not (> 0f and <= 100f))
            return false;

        if (!float.IsFinite(animation.Speed) || !float.IsFinite(animation.Amplitude) || !float.IsFinite(animation.Frequency))
            return false;

        if (!float.IsFinite(animation.Offset.X) || !float.IsFinite(animation.Offset.Y))
            return false;

        return animation.Seed is not { } seed || float.IsFinite(seed);
    }

    internal readonly record struct ResolvedAttack(DamageSpecifier Damage, DamageSpecifier? ArmorPiercing, int Poise, RangedBlast? Blast);
}
