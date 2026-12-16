using System.Numerics;
using Content.Server.Imperial.Medieval.Poise;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.ImperialLightning.Events;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Content.Shared.Weapons.Ranged;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Serialization;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.NPCCombat;

public sealed partial class NpcRangedAttackSystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly PoiseImpactSystem _poise = default!;

    private readonly Dictionary<EntityUid, (EntityUid? Attached, EntityUid? Forward)> _castingEffects = new();

    private void OnWindupStarted(Entity<NpcRangedAttackComponent> npc, ref NpcRangedWindupStartedEvent args)
    {
        if (npc.Comp.WindupAnimation != NpcRangedWindupAnimation.Magic ||
            !_prototypes.TryIndex(npc.Comp.ProjectilePreset, out var preset))
            return;

        RemoveCastingEffects(npc);
        EntityUid? attached = preset.CastEffect is { } cast
            ? Spawn(cast, new EntityCoordinates(npc, Vector2.Zero))
            : null;
        EntityUid? forward = preset.ForwardEffect is { } effect
            ? Spawn(effect, new EntityCoordinates(npc, new Vector2(0f, -preset.ForwardEffectOffset)))
            : null;
        if (attached != null || forward != null)
            _castingEffects[npc] = (attached, forward);
    }

    private void OnWindupFinished(Entity<RangedAttackWindupComponent> npc, ref RangedWindupFinishedEvent args)
        => RemoveCastingEffects(npc);

    private void RemoveCastingEffects(EntityUid npc)
    {
        if (!_castingEffects.Remove(npc, out var effects))
            return;

        if (effects.Attached is { } attached)
            QueueDel(attached);
        if (effects.Forward is { } forward)
            QueueDel(forward);
    }

    private void OnDelivery(Entity<NpcRangedAttackComponent> npc, ref NpcRangedDeliveryEvent args)
    {
        if (!_attacks.TryGetValue(npc, out var attack) || !_prototypes.TryIndex(npc.Comp.ProjectilePreset, out var preset))
            return;

        var target = _transform.ToMapCoordinates(args.Target);
        var origin = _transform.GetMapCoordinates(npc);
        var delta = target.Position - origin.Position;
        var distance = delta.Length();
        if (target.MapId == MapId.Nullspace || target.MapId != origin.MapId)
            return;

        if (distance is not (> 0f and <= float.MaxValue))
            return;

        if (npc.Comp.ProjectileBehavior == NpcProjectileBehavior.SpawnedExplosion &&
            preset.SpawnedExplosion is { } source && attack.Blast is { } blast)
        {
            if (distance <= npc.Comp.Ai.MaximumShootDistance)
                args.Released = ScheduleBlastPattern(target, delta / distance, npc, blast, source, preset.ReleaseSound);
            return;
        }

        if (preset.Hitscan is not { } id || !_prototypes.TryIndex(id, out var hitscan))
            return;

        if (npc.Comp.ProjectileBehavior == NpcProjectileBehavior.Hitscan && distance <= hitscan.MaxLength)
        {
            args.Released = TryFireNpcHitscan(npc, npc, target, args.TargetEntity, hitscan, preset, attack);
        }
        else if (npc.Comp.ProjectileBehavior == NpcProjectileBehavior.SpawnedHitscan &&
            preset.SpawnedHitscan is { } spawned && distance <= npc.Comp.Ai.MaximumShootDistance)
        {
            args.Released = SpawnHitscanSources(npc, target, args.TargetEntity, hitscan, preset, spawned, attack);
        }
    }

    private bool SpawnHitscanSources(EntityUid shooter, MapCoordinates target, EntityUid? targetEntity, HitscanPrototype hitscan,
        NpcProjectilePresetPrototype preset, NpcSpawnedHitscanSettings settings, ResolvedAttack attack)
    {
        var sources = new List<EntityUid>(settings.SpawnCount);
        var start = _random.NextFloat(0f, MathF.Tau);
        for (var i = 0; i < settings.SpawnCount; i++)
        {
            var bearing = start + MathF.Tau * i / settings.SpawnCount;
            var radius = _random.NextFloat(settings.MinSpawnRadius, settings.MaxSpawnRadius);
            var offset = new Angle(bearing).ToVec() * radius;
            if (offset == Vector2.Zero)
                continue;

            var location = new MapCoordinates(target.Position + offset, target.MapId);
            if (!IsClearPlacement(location) || !_arena.CanSpawn(settings.SpawnedEntity, location))
                continue;

            var source = Spawn(settings.SpawnedEntity, GroundCoordinates(location));
            _arena.TagSpell(source, shooter, BossArenaDamageKind.Projectiles);
            sources.Add(source);
        }

        var count = sources.Count;
        if (count == 0)
            return false;

        var now = _timing.CurTime;
        var fireAt = now + TimeSpan.FromSeconds(settings.SpawnFireDelay);
        var expireAt = now + TimeSpan.FromSeconds(settings.SpawnLifetime);
        var targetPoint = GroundCoordinates(target);
        for (var i = 0; i < count; i++)
        {
            var source = sources[i];
            RemComp<TimedDespawnComponent>(source);
            var pending = EnsureComp<NpcPendingHitscanComponent>(source);
            var share = new ResolvedAttack(
                SplitDamage(attack.Damage, i, count),
                attack.ArmorPiercing is { } piercing ? SplitDamage(piercing, i, count) : null,
                attack.Poise / count + (i < attack.Poise % count ? 1 : 0),
                attack.Blast?.Divide(count));
            pending.FireAt = fireAt;
            pending.ExpireAt = expireAt;
            pending.Shot = new SpawnedHitscanShot(shooter, targetPoint, targetEntity, settings.TrackTarget, hitscan, preset, share);
            _audio.PlayPvs(settings.SpawnSound, source);
        }

        return true;
    }

    private static DamageSpecifier SplitDamage(DamageSpecifier damage, int index, int count)
    {
        if (count == 1)
            return damage;

        var share = new DamageSpecifier();
        foreach (var (type, amount) in damage.DamageDict)
        {
            var hundredths = amount.Value / count + (index < amount.Value % count ? 1 : 0);
            share.DamageDict.Add(type, FixedPoint2.FromHundredths(hundredths));
        }

        return share;
    }

    private void UpdateSpawnedHitscan()
    {
        var query = EntityQueryEnumerator<NpcPendingHitscanComponent>();
        var now = _timing.CurTime;
        while (query.MoveNext(out var uid, out var pending))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            if (pending.Shot is { } shot && now >= pending.FireAt)
            {
                pending.Shot = null;
                FireSpawnedHitscan(uid, shot);
            }

            if (now >= pending.ExpireAt)
                QueueDel(uid);
        }
    }

    private void FireSpawnedHitscan(EntityUid source, SpawnedHitscanShot shot)
    {
        var origin = _transform.GetMapCoordinates(source);
        if (origin.MapId == MapId.Nullspace)
            return;

        var target = shot.TargetPoint.IsValid(EntityManager)
            ? _transform.ToMapCoordinates(shot.TargetPoint)
            : MapCoordinates.Nullspace;
        EntityUid? intendedTarget = null;
        if (shot.TargetEntity is { } candidate && !TerminatingOrDeleted(candidate))
        {
            var current = _transform.GetMapCoordinates(candidate);
            if (current.MapId == origin.MapId)
            {
                intendedTarget = candidate;
                if (shot.TrackTarget)
                    target = current;
            }
        }

        var shooter = TerminatingOrDeleted(shot.Shooter) ? source : shot.Shooter;
        TryFireNpcHitscan(source, shooter, target, intendedTarget, shot.Hitscan, shot.Preset, shot.Attack);
    }

    private bool TryFireNpcHitscan(EntityUid source, EntityUid shooter, MapCoordinates target, EntityUid? targetEntity,
        HitscanPrototype hitscan, NpcProjectilePresetPrototype preset, ResolvedAttack attack)
    {
        var origin = _transform.GetMapCoordinates(source);
        if (origin.MapId == MapId.Nullspace || target.MapId != origin.MapId)
            return false;

        var delta = target.Position - origin.Position;
        var distance = delta.Length();
        if (distance is not (> 0f and <= float.MaxValue))
            return false;

        var direction = delta / distance;
        var damaging = attack.Damage.AnyPositive() || attack.ArmorPiercing?.AnyPositive() == true || attack.Poise > 0;
        var segments = _guns.TraceHitscan(origin, direction, source, shooter, shooter, targetEntity, hitscan, damaging);
        _audio.PlayPvs(preset.ReleaseSound, source);
        foreach (var segment in segments)
            RenderHitscan(preset.HitscanAnimation, hitscan, segment);

        var last = segments[^1];
        if (!last.Reflected && last.Hit is { } victim && !TerminatingOrDeleted(victim))
            ApplyHitscanDamage(shooter, victim, hitscan, attack);

        if (last.Hit != null && preset.HitscanAnimation.ImpactEffect is { } impact && _arena.CanSpawn(impact, last.End))
            Spawn(impact, GroundCoordinates(last.End));

        if (distance <= hitscan.MaxLength && attack.Blast is { } blast)
            ScheduleBlastPattern(target, direction, shooter, blast);

        return true;
    }

    private void ApplyHitscanDamage(EntityUid shooter, EntityUid victim, HitscanPrototype hitscan, ResolvedAttack attack)
    {
        using var scope = _arena.WithSource(shooter, BossArenaDamageKind.Projectiles);
        var health = attack.Damage.AnyPositive() ? _damage.TryChangeDamage(victim, attack.Damage, origin: shooter) : null;
        if (attack.ArmorPiercing is { } piercing && piercing.AnyPositive() && !TerminatingOrDeleted(victim))
        {
            var applied = _damage.TryChangeDamage(victim, piercing, ignoreResistances: true, origin: shooter);
            if (applied != null)
                health = health == null ? applied : health + applied;
        }

        if (TerminatingOrDeleted(victim))
            return;

        _poise.QueueHitscan(shooter, victim, shooter, attack.Poise);
        _guns.PlayImpactSound(victim, health, hitscan.Sound, hitscan.ForceSound);
    }

    private void RenderHitscan(NpcHitscanAnimationSettings animation, HitscanPrototype hitscan, GunSystem.HitscanSegment segment)
    {
        var origin = GroundCoordinates(segment.Origin);
        if (animation.Type == NpcHitscanAnimation.Beam)
        {
            _guns.FireEffects(origin, segment.Distance, segment.Direction.ToAngle(), hitscan);
            return;
        }

        if (segment.Distance <= 0f)
            return;

        RaiseNetworkEvent(new SpawnLightningEffectsMessage
        {
            StartPoint = (segment.Origin.Position, null),
            TargetPoint = (segment.End.Position, null),
            LightningColor = animation.Color,
            Offset = animation.Offset,
            Speed = animation.Speed,
            Intensity = animation.Intensity,
            Amplitude = animation.Amplitude,
            Frequency = animation.Frequency,
            Seed = animation.Seed ?? _random.NextFloat(),
            LifeTime = TimeSpan.FromSeconds(animation.Lifetime),
        }, Filter.Pvs(origin, entityMan: EntityManager));
    }

    internal readonly record struct SpawnedHitscanShot(EntityUid Shooter, EntityCoordinates TargetPoint,
        EntityUid? TargetEntity, bool TrackTarget, HitscanPrototype Hitscan, NpcProjectilePresetPrototype Preset, ResolvedAttack Attack);
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class NpcPendingHitscanComponent : Component
{
    [AutoPausedField] public TimeSpan FireAt;
    [AutoPausedField] public TimeSpan ExpireAt;
    internal NpcRangedAttackSystem.SpawnedHitscanShot? Shot;
}
