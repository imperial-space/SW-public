using System.Numerics;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Server.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

public sealed class CarpetBombingSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly GunSystem _gun = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly KeepProjectileSpeedSystem _keepSpeed = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CarpetBombingComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<CarpetBombingComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextWaveTime = _timing.CurTime;
        ent.Comp.CurrentGapOffset = 0f;
        ent.Comp.CurrentGapWidth = _random.NextFloat(ent.Comp.MinGapWidth, ent.Comp.MaxGapWidth);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CarpetBombingComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (comp.RequireAlive && !_mobState.IsAlive(uid))
            {
                RemComp<CarpetBombingComponent>(uid);
                continue;
            }

            if (now < comp.NextWaveTime)
                continue;

            comp.NextWaveTime = now + TimeSpan.FromSeconds(comp.WaveInterval);

            FireWave(uid, comp, xform);
        }
    }

    private void FireWave(EntityUid uid, CarpetBombingComponent comp, TransformComponent xform)
    {
        var bossPos = _transform.GetWorldPosition(xform);
        var centerX = bossPos.X + comp.CenterOffsetX;
        var spawnY = bossPos.Y + comp.SpawnDistance;
        var spawnLineCenter = new Vector2(centerX, spawnY);

        // 1. Случайно меняем смещение коридора (в пределах ±RandomGapShift)
        var shift = _random.NextFloat(-comp.RandomGapShift, comp.RandomGapShift);
        comp.CurrentGapOffset += shift;

        // Ограничиваем коридор краями волны
        var maxOffset = (comp.WaveWidth / 2f) - (comp.CurrentGapWidth / 2f);
        if (MathF.Abs(comp.CurrentGapOffset) > maxOffset)
        {
            comp.CurrentGapOffset = Math.Clamp(comp.CurrentGapOffset, -maxOffset, maxOffset);
            comp.CurrentGapOffset = -comp.CurrentGapOffset; // отскок от края
        }

        // 2. Случайно меняем ширину коридора
        comp.CurrentGapWidth = _random.NextFloat(comp.MinGapWidth, comp.MaxGapWidth);

        var halfWidth = comp.WaveWidth / 2f;
        var halfGap = comp.CurrentGapWidth / 2f;
        const float spacing = 1.0f;

        for (var x = -halfWidth; x <= halfWidth; x += spacing)
        {
            // Пропускаем коридор
            if (x >= comp.CurrentGapOffset - halfGap && x <= comp.CurrentGapOffset + halfGap)
                continue;

            // 3. Случайный пропуск снаряда (рваный край)
            if (_random.Prob(comp.SkipProjectileChance))
                continue;

            var spawnPos = spawnLineCenter + new Vector2(x, 0);
            var direction = new Vector2(0, -1);

            SpawnProjectile(uid, comp, spawnPos, direction, xform.MapID);
        }
    }

    private void SpawnProjectile(EntityUid shooter, CarpetBombingComponent comp, Vector2 spawnPos, Vector2 direction, MapId mapId)
    {
        var mapCoords = new MapCoordinates(spawnPos, mapId);
        var spawnCoords = _transform.ToCoordinates(mapCoords);

        var proj = Spawn(comp.ProjectilePrototype, spawnCoords);

        if (TryComp<PhysicsComponent>(proj, out var physics))
        {
            _physics.SetLinearDamping(proj, physics, 0f);
            _physics.SetAngularDamping(proj, physics, 0f);
            _physics.SetFriction(proj, physics, 0f);
        }

        EnsureComp<IgnoreWallsComponent>(proj);

        _keepSpeed.SetVelocity(proj, direction * comp.ProjectileSpeed);

        if (!TryComp<ProjectileComponent>(proj, out _))
        {
            QueueDel(proj);
            return;
        }

        _gun.ShootProjectile(proj, direction, Vector2.Zero, shooter, shooter, comp.ProjectileSpeed);
    }
}