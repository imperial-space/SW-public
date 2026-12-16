using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Projectiles;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;

namespace Content.Server.Imperial.Medieval.NPCCombat;

public sealed partial class NpcRangedAttackSystem
{
    [Dependency] private readonly ExplosionSystem _explosions = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private void InitializeProjectileBehaviors()
        => SubscribeLocalEvent<NpcRangedProjectileComponent, ProjectileHitEvent>(OnProjectileHit);

    private bool TryResolveBlast(NpcRangedExplosionSettings? settings, double budget, out RangedBlast? blast)
    {
        blast = null;
        if (settings == null)
            return true;

        if (!_prototypes.TryIndex(settings.Type, out var typePreset) || !_prototypes.TryIndex(typePreset.Explosion, out var type))
            return false;

        if (!_prototypes.TryIndex(settings.Radius, out var radiusPreset) || !IsValidChain(settings.Chain))
            return false;

        var radius = radiusPreset.Radius;
        var damagePerIntensity = (float)type.DamagePerIntensity.GetTotal();
        if (damagePerIntensity <= 0f || radius is not (> 0f and <= 30f))
            return false;

        if (budget == 0)
            return true;

        var peak = (float)budget / damagePerIntensity;
        var slope = peak / radius;
        blast = new RangedBlast(type.ID, _explosions.RadiusToIntensity(radius, slope, peak), slope, peak, settings.Chain);
        return true;
    }

    private void ConfigureProjectileBehavior(Entity<NpcRangedAttackComponent> npc, EntityUid projectile, RangedBlast? blast)
    {
        var homing = npc.Comp.ProjectileBehavior == NpcProjectileBehavior.Homing;
        if (!homing && blast == null)
            return;

        var runtime = EnsureComp<NpcRangedProjectileComponent>(projectile);
        runtime.Blast = blast;
        if (!homing)
            return;

        runtime.Target = npc.Comp.AimTarget;
        runtime.TurnRate = npc.Comp.HomingTurnRate;
        EnsureComp<TimedDespawnComponent>(projectile).Lifetime = npc.Comp.HomingLifetime;
    }

    public override void Update(float frameTime)
    {
        UpdateCrossbowReloads();
        UpdateSpawnedHitscan();
        UpdateBlastSchedule();
        var query = EntityQueryEnumerator<NpcRangedProjectileComponent, ProjectileComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var runtime, out var shot, out var body))
        {
            if (shot.ProjectileSpent || runtime.Target is not { } target || !Exists(target))
                continue;

            var position = _transform.GetMapCoordinates(uid);
            var destination = _transform.GetMapCoordinates(target);
            if (position.MapId != destination.MapId)
                continue;

            var transform = Transform(uid);
            var parentRotation = _transform.GetWorldRotation(transform.ParentUid);
            var goal = (destination.Position - position.Position).ToAngle() - parentRotation;
            var speed = body.LinearVelocity.Length();
            var heading = body.LinearVelocity.ToAngle();
            var maxTurn = Angle.FromDegrees(runtime.TurnRate * frameTime).Theta;
            var turn = Math.Clamp(Angle.ShortestDistance(heading, goal).Theta, -maxTurn, maxTurn);
            var next = heading + new Angle(turn);
            _physics.SetLinearVelocity(uid, next.ToVec() * speed, body: body);
            _transform.SetLocalRotation(uid, transform.LocalRotation + new Angle(turn));
        }
    }

    private void OnProjectileHit(Entity<NpcRangedProjectileComponent> projectile, ref ProjectileHitEvent args)
    {
        if (projectile.Comp.Blast is not { } blast)
            return;

        projectile.Comp.Blast = null;
        if (blast.Chain == null)
        {
            _explosions.QueueExplosion(projectile, blast.Type, blast.Intensity, blast.Slope, blast.Peak, user: args.Shooter);
            return;
        }

        var direction = _transform.GetWorldRotation(projectile).ToVec();
        ScheduleBlastPattern(_transform.GetMapCoordinates(projectile), direction, args.Shooter, blast);
    }
}

internal readonly record struct RangedBlast(string Type, float Intensity, float Slope, float Peak,
    NpcRangedExplosionChainSettings? Chain)
{
    public RangedBlast Divide(int count) => this with { Intensity = Intensity / count, Slope = Slope / count, Peak = Peak / count };
}

[RegisterComponent]
public sealed partial class NpcRangedProjectileComponent : Component
{
    internal EntityUid? Target;
    internal float TurnRate;
    internal RangedBlast? Blast;
}
