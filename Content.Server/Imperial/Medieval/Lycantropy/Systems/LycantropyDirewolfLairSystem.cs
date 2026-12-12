using System;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Mobs.Systems;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed class LycantropyDirewolfLairSystem : EntitySystem
{
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LycantropyDirewolfLairComponent, MapInitEvent>(OnLairMapInit);
    }

    private void OnLairMapInit(EntityUid uid, LycantropyDirewolfLairComponent comp, MapInitEvent args)
    {
        var count = _random.Next(comp.InitialSpawnMin, comp.InitialSpawnMax + 1);
        for (var i = 0; i < count; i++)
        {
            SpawnDefender(uid, comp);
        }

        comp.NextSpawnCheck = _timing.CurTime + comp.SpawnInterval;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<LycantropyDirewolfLairComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (TerminatingOrDeleted(uid) || curTime < comp.NextSpawnCheck)
                continue;

            comp.NextSpawnCheck = curTime + comp.SpawnInterval;
            PruneDeadDefenders(comp);

            if (comp.Defenders.Count + comp.PendingSpawns >= comp.MaxDefenders)
                continue;

            if (HasUninfectedPlayerNearby(uid, comp.DetectionRadius))
                SpawnDefender(uid, comp);
        }
    }

    private void PruneDeadDefenders(LycantropyDirewolfLairComponent comp)
    {
        comp.Defenders.RemoveAll(uid => TerminatingOrDeleted(uid) || _mobState.IsDead(uid));
    }

    private bool HasUninfectedPlayerNearby(EntityUid lairUid, float radius)
    {
        var coords = Transform(lairUid).Coordinates;
        foreach (var ent in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(coords, radius))
        {
            var target = ent.Owner;
            if (TerminatingOrDeleted(target) ||
                !HasComp<ActorComponent>(target) ||
                !_mobState.IsAlive(target))
            {
                continue;
            }

            if (HasComp<LycantropyComponent>(target) ||
                HasComp<WerewolfComponent>(target) ||
                HasComp<LycantropyProgenitorComponent>(target) ||
                HasComp<LycantropyProgenitorWolfComponent>(target) ||
                HasComp<LycantropyInfectedComponent>(target))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private void SpawnDefender(EntityUid lairUid, LycantropyDirewolfLairComponent comp)
    {
        var baseCoords = Transform(lairUid).Coordinates;
        var offset = new System.Numerics.Vector2(
            _random.NextFloat(-0.8f, 0.8f),
            _random.NextFloat(-0.8f, 0.8f));
        var spawnCoords = new EntityCoordinates(baseCoords.EntityId, baseCoords.Position + offset);

        var effect = Spawn(comp.SpawnEffectPrototype, spawnCoords);
        _audio.PlayPvs(comp.SpawnSound, effect, AudioParams.Default.WithVariation(0.15f));
        comp.PendingSpawns++;

        Timer.Spawn(comp.SpawnEffectDelay, () =>
        {
            if (!TerminatingOrDeleted(effect))
                QueueDel(effect);

            if (TerminatingOrDeleted(lairUid) ||
                !TryComp<LycantropyDirewolfLairComponent>(lairUid, out var lairComp))
            {
                return;
            }

            lairComp.PendingSpawns = Math.Max(0, lairComp.PendingSpawns - 1);
            PruneDeadDefenders(lairComp);

            if (lairComp.Defenders.Count >= lairComp.MaxDefenders)
                return;

            var wolf = Spawn(lairComp.DirewolfPrototype, spawnCoords);
            lairComp.Defenders.Add(wolf);
        });
    }
}
