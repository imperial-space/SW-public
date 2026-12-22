using Content.Shared.Imperial.Medieval.Boss;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.MiniBoss;

public sealed class BossPhaseArenaSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedBossArenaRulesSystem _rules = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BossPhaseArenaComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BossPhaseArenaComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BossPhaseArenaComponent, EntityTerminatingEvent>(OnTerminating);
    }

    private void OnMapInit(Entity<BossPhaseArenaComponent> ent, ref MapInitEvent args)
    {
        var center = _transform.GetMapCoordinates(ent.Owner);

        foreach (var group in ent.Comp.Spawns)
        {
            foreach (var offset in group.Positions)
            {
                var coordinates = new MapCoordinates(center.Position + offset, center.MapId);
                if (!_rules.CanSpawn(group.Prototype, coordinates))
                    continue;

                using var source = _rules.WithSource(ent.Owner);
                var spawned = Spawn(group.Prototype, coordinates);
                _rules.TagSpell(spawned, ent.Owner);
                ent.Comp.SpawnedEntities.Add(spawned);
            }
        }
    }

    private void OnShutdown(EntityUid uid, BossPhaseArenaComponent comp, ComponentShutdown args)
    {
        ClearSpawned(comp);
    }

    private void OnTerminating(EntityUid uid, BossPhaseArenaComponent comp, ref EntityTerminatingEvent args)
    {
        ClearSpawned(comp);
    }

    private void ClearSpawned(BossPhaseArenaComponent comp)
    {
        foreach (var spawned in comp.SpawnedEntities)
        {
            if (Exists(spawned) && !Terminating(spawned))
                QueueDel(spawned);
        }

        comp.SpawnedEntities.Clear();
    }

    public void RemoveArena(EntityUid arena)
    {
        if (!Exists(arena) || Terminating(arena))
            return;

        if (TryComp<BossPhaseArenaComponent>(arena, out var comp))
            ClearSpawned(comp);

        QueueDel(arena);
    }
}
