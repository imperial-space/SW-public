using Content.Server.Administration.Logs;
using Content.Server.Destructible;
using Content.Server.Effects;
using Content.Server.Imperial.Medieval.Archery;
using Content.Server.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.NPCCombat; // Imperial medieval edit
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Events;
using Robust.Shared.Player;

namespace Content.Server.Projectiles;

public sealed class ProjectileSystem : SharedProjectileSystem
{
    [Dependency] private readonly IAdminLogManager _adminLogger = default!;
    [Dependency] private readonly MedievalBlockingSystem _medievalBlocking = default!;
    [Dependency] private readonly PoiseArcherySystem _archeryPoise = default!;
    [Dependency] private readonly PoiseImpactSystem _impactPoise = default!;
    [Dependency] private readonly ColorFlashEffectSystem _color = default!;
    [Dependency] private readonly DamageableSystem _damageableSystem = default!;
    [Dependency] private readonly DestructibleSystem _destructibleSystem = default!;
    [Dependency] private readonly GunSystem _guns = default!;
    [Dependency] private readonly SharedCameraRecoilSystem _sharedCameraRecoil = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ProjectileComponent, StartCollideEvent>(OnStartCollide);
    }

    private void OnStartCollide(EntityUid uid, ProjectileComponent component, ref StartCollideEvent args)
    {
        // This is so entities that shouldn't get a collision are ignored.
        if (!IsProjectileImpact(component, args)) // Imperial medieval edit - shared contact eligibility.
            return;

        // Imperial medieval start
        TryComp<ProjectilePredictionComponent>(uid, out var prediction);
        var excludedUser = prediction?.Shooter;
        // Imperial medieval end
        var target = args.OtherEntity;
        var targetNetEntity = GetNetEntity(target); // Imperial medieval edit - capture before hit listeners can delete the target.
        // it's here so this check is only done once before possible hit
        var attemptEv = new ProjectileReflectAttemptEvent(uid, component, false);
        RaiseLocalEvent(target, ref attemptEv);
        if (attemptEv.Cancelled)
        {
            SetShooter(uid, component, target);
            return;
        }

        // imperial medieval rideable start
        var before = new ProjectileBeforeHitEvent(target, component.Shooter);

        RaiseLocalEvent(uid, ref before);

        if (before.Cancelled) return;

        //Imperial medieval start
        using var arenaSource = EntityManager.System<Content.Shared.Imperial.Medieval.Boss.SharedBossArenaRulesSystem>().WithSource(uid);
        //Imperial medieval stop
        // imperial medieval rideable end


        // Experimental guards resolve direct projectile poise in the same hit,
        // after health damage, rather than waiting for a later system update.
        _impactPoise.FlushGuardPowerHits();
        using var guardHit = _medievalBlocking.BeginDirectGuardHit(target, component.Shooter);
        var ev = new ProjectileHitEvent(component.Damage * _damageableSystem.UniversalProjectileDamageModifier, target, component.Shooter);
        RaiseLocalEvent(uid, ref ev);

        var otherName = ToPrettyString(target);
        var damageRequired = _destructibleSystem.DestroyedAt(target);
        if (TryComp<DamageableComponent>(target, out var damageableComponent))
        {
            damageRequired -= damageableComponent.TotalDamage;
            damageRequired = FixedPoint2.Max(damageRequired, FixedPoint2.Zero);
        }
        // Imperial medieval start - an opted-in NPC can raise its shield against ranged pressure.
        if (HasComp<NpcDefenseComponent>(target))
        {
            var threat = new NpcProjectileThreatEvent(component.Shooter);
            RaiseLocalEvent(target, ref threat);
        }
        // Imperial medieval end
        var modifiedDamage = _damageableSystem.TryChangeDamage(target, ev.Damage, component.IgnoreResistances, damageable: damageableComponent, origin: component.Shooter);
        if (!TerminatingOrDeleted(target))
        {
            _archeryPoise.ResolveGuardPowerProjectileHit(uid, target, ev.Shooter);
            _impactPoise.ResolveGuardPowerProjectileHit(uid, target, ev.Shooter);
        }
        var deleted = Deleted(target);

        if (modifiedDamage is not null && Exists(component.Shooter))
        {
            if (modifiedDamage.AnyPositive() && !deleted)
            {
                _color.RaiseEffect(Color.Red, new List<EntityUid> { target }, Filter.Pvs(target, entityManager: EntityManager)
                    .RemoveWhereAttachedEntity(entity => entity == excludedUser)); // Imperial medieval edit
            }

            _adminLogger.Add(LogType.BulletHit,
                LogImpact.Medium,
                $"Projectile {ToPrettyString(uid):projectile} shot by {ToPrettyString(component.Shooter!.Value):user} hit {otherName:target} and dealt {modifiedDamage.GetTotal():damage} damage");
        }

        // If penetration is to be considered, we need to do some checks to see if the projectile should stop.
        if (modifiedDamage is not null && component.PenetrationThreshold != 0)
        {
            // If a damage type is required, stop the bullet if the hit entity doesn't have that type.
            if (component.PenetrationDamageTypeRequirement != null)
            {
                var stopPenetration = false;
                foreach (var requiredDamageType in component.PenetrationDamageTypeRequirement)
                {
                    if (!modifiedDamage.DamageDict.Keys.Contains(requiredDamageType))
                    {
                        stopPenetration = true;
                        break;
                    }
                }
                if (stopPenetration)
                    component.ProjectileSpent = true;
            }

            // If the object won't be destroyed, it "tanks" the penetration hit.
            if (modifiedDamage.GetTotal() < damageRequired)
            {
                component.ProjectileSpent = true;
            }

            if (!component.ProjectileSpent)
            {
                component.PenetrationAmount += damageRequired;
                // The projectile has dealt enough damage to be spent.
                if (component.PenetrationAmount >= component.PenetrationThreshold)
                {
                    component.ProjectileSpent = true;
                }
            }
        }
        else
        {
            component.ProjectileSpent = true;
        }

        if (!deleted)
        {
            _guns.PlayImpactSound(target, modifiedDamage, component.SoundHit, component.ForceSound, excludedUser); // Imperial medieval edit

            if (!args.OurBody.LinearVelocity.IsLengthZero())
                _sharedCameraRecoil.KickCamera(target, args.OurBody.LinearVelocity.Normalized());
        }

        // Imperial medieval start - deliver authoritative fallback to the shooter using the same shot identity.
        if (prediction != null && TryComp(uid, out TransformComponent? impactTransform))
        {
            var vary = false;
            var sound = deleted ? null : _guns.GetProjectileImpactSound(target, modifiedDamage,
                component.SoundHit, component.ForceSound, out vary);
            SendImpactPresentation(uid, new ProjectileImpactPresentationEvent
            {
                Key = prediction.Key, Target = targetNetEntity, Coordinates = GetNetCoordinates(impactTransform.Coordinates),
                Sound = sound, VaryPitch = vary,
                EmbedSound = TryComp<EmbeddableProjectileComponent>(uid, out var embedded) && embedded.EmbeddedIntoUid == target
                    ? embedded.Sound : null,
                Effect = component.ImpactEffect, Flash = !deleted && modifiedDamage?.AnyPositive() == true && Exists(component.Shooter),
                Embedded = embedded?.EmbeddedIntoUid == target,
            });
        }
        Dirty(uid, component);
        // Imperial medieval end

        if (component.DeleteOnCollide && component.ProjectileSpent)
            QueueDel(uid);

        if (component.ImpactEffect != null && TryComp(uid, out TransformComponent? xform))
        {
            RaiseNetworkEvent(new ImpactEffectEvent(component.ImpactEffect, GetNetCoordinates(xform.Coordinates)), Filter.Pvs(xform.Coordinates, entityMan: EntityManager)
                .RemoveWhereAttachedEntity(entity => entity == excludedUser)); // Imperial medieval edit
        }
    }
}
