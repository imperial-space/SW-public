using System.Numerics;
using Content.Server.Projectiles.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Projectiles;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Projectiles.Systems;

/// <summary>
/// Обрабатывает <see cref="ProjectileTimerComponent"/> — периодическую стрельбу по таймеру.
/// </summary>
public sealed class ProjectileTimerSystem : EntitySystem
{
    [Dependency] private readonly TransformSystem _xform = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly GunSystem _gunSystem = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ProjectileTimerComponent, ComponentInit>(OnInit);
    }

    private void OnInit(EntityUid uid, ProjectileTimerComponent comp, ComponentInit args)
    {
        var delay = comp.InitialDelay > 0f ? comp.InitialDelay : comp.FireInterval;
        comp.NextFireTime = _timing.CurTime + TimeSpan.FromSeconds(delay);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<ProjectileTimerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            if (curTime < comp.NextFireTime)
                continue;

            var interval = MathF.Max(comp.FireInterval, 0.01f);
            comp.NextFireTime = curTime + TimeSpan.FromSeconds(interval);

            ShootProjectilesRandomly(uid, comp, xform);
        }
    }

    private void ShootProjectilesRandomly(EntityUid uid, ProjectileTimerComponent component, TransformComponent xform)
    {
        if (string.IsNullOrEmpty(component.ProjectilePrototype)
            || !_proto.HasIndex<EntityPrototype>(component.ProjectilePrototype))
        {
            Log.Error($"ProjectileTimerComponent на {ToPrettyString(uid)}: неверный projectilePrototype '{component.ProjectilePrototype}'");
            return;
        }

        var min = Math.Min(component.MinProjectiles, component.MaxProjectiles);
        var max = Math.Max(component.MinProjectiles, component.MaxProjectiles);

        if (max < 1)
            return;

        var projectileCount = _random.Next(min, max + 1);

        for (var i = 0; i < projectileCount; i++)
        {
            // Генерируем случайный угол от 0 до 2Пи (полный круг)
            var angle = _random.NextFloat(0f, MathF.PI * 2f);
            
            // Вектор направления на основе угла
            var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

            // Небольшой разброс по дистанции, чтобы снаряды не спавнились строго в одной точке
            var offset = direction * 0.5f;

            // Смещаем точку спавна снаряда (если нужно, чтобы они вылетали из края существа)
            // ИСПРАВЛЕНО: используем uid вместо xform.Owner
            var targetCoords = new EntityCoordinates(uid, offset);

            ShootProjectile(uid, component, xform.Coordinates, direction, targetCoords);
        }
    }

    private void ShootProjectile(
        EntityUid uid,
        ProjectileTimerComponent component,
        EntityCoordinates coords,
        Vector2 direction,
        EntityCoordinates targetCoords)
    {
        var mapPos = _xform.ToMapCoordinates(coords);

        var spawnCoords = _mapManager.TryFindGridAt(mapPos, out var gridUid, out _)
            ? _xform.WithEntityId(coords, gridUid)
            : new(_map.GetMapOrInvalid(mapPos.MapId), mapPos.Position);

        var ent = Spawn(component.ProjectilePrototype, spawnCoords);

        if (!TryComp<ProjectileComponent>(ent, out var comp))
        {
            Log.Error($"ProjectileTimerComponent на {ToPrettyString(uid)}: прототип '{component.ProjectilePrototype}' не содержит ProjectileComponent");
            QueueDel(ent);
            return;
        }

        var speed = MathF.Max(component.ProjectileSpeed, 0.1f);

        // Стреляем в случайном направлении
        _gunSystem.ShootProjectile(ent, direction, Vector2.Zero, uid, uid, speed);
        // The fireball sprite is authored facing backwards; rotate it 180 degrees so the thin end leads.
        _xform.SetWorldRotation(ent, _xform.GetWorldRotation(ent) + Angle.FromDegrees(180));
    }
}