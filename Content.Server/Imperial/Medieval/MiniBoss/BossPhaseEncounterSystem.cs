using System.Linq;
using System.Numerics;
using Content.Server.Destructible;
using Content.Server.Destructible.Thresholds.Triggers;
using Content.Server.Imperial.Medieval.Boss;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Ghost;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Preferences;
using Content.Shared.Popups;
using Content.Shared.Religion.Components;
using Content.Server.Popups;
using Content.Server.Preferences.Managers;
using Content.Shared.Traits;
using Content.Shared.Trigger;
using Robust.Server.Audio;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Управляет фазовыми боссами, создаваемыми по <see cref="BossPhaseEncounterPrototype"/>.
/// Создаёт арену при активации предмета, спавнит фазы по очереди, убирает арену после
/// смерти финальной фазы и возвращает предмет, если все участники боя погибли.
/// </summary>
public sealed class BossPhaseEncounterSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly BossPhaseArenaSystem _arenaSystem = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly BossHealthBarServerSystem _bossHealthBars = default!;
    [Dependency] private readonly IfritLabyrinthPhaseSystem _labyrinthPhase = default!;

    private static readonly Vector2i[] BfsDirections =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
    };

    private readonly HashSet<EntityUid> _nearby = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BossPhaseEncounterTriggerComponent, AttemptTriggerEvent>(OnTriggerAttempt);
        SubscribeLocalEvent<BossPhaseEncounterTriggerComponent, TriggerEvent>(OnTrigger);
        SubscribeLocalEvent<BossPhaseMobComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<BossPhaseMobComponent, EntityTerminatingEvent>(OnMobTerminating);
        SubscribeLocalEvent<BossPhaseEncounterComponent, ComponentShutdown>(OnEncounterShutdown);
    }

    private void OnTriggerAttempt(Entity<BossPhaseEncounterTriggerComponent> ent, ref AttemptTriggerEvent args)
    {
        if (string.IsNullOrEmpty(ent.Comp.RequiredReligion) && ent.Comp.RequiredTrait is null)
            return;

        if (IsAuthorizedActivator(args.User, ent.Comp))
            return;

        args.Cancelled = true;

        if (args.User is { } deniedUser)
            _popup.PopupEntity(Loc.GetString("ifrit-boss-requires-pirks-follower"), deniedUser, deniedUser, PopupType.MediumCaution);
    }

    private void OnTrigger(Entity<BossPhaseEncounterTriggerComponent> ent, ref TriggerEvent args)
    {
        if (ent.Comp.Triggered)
            return;

        if ((!string.IsNullOrEmpty(ent.Comp.RequiredReligion) || ent.Comp.RequiredTrait is not null) &&
            !IsAuthorizedActivator(args.User, ent.Comp))
        {
            return;
        }

        if (!StartEncounter(ent.Owner, ent.Comp.EncounterPrototype))
            return;

        ent.Comp.Triggered = true;
        // Delete the lamp only after the server accepted the activation. Leaving this to a
        // shared DeleteOnTrigger caused unauthorized clients to predict the lamp disappearing.
        QueueDel(ent.Owner);
    }

    private bool IsAuthorizedActivator(EntityUid? userId, BossPhaseEncounterTriggerComponent trigger)
    {
        if (userId is not { } user)
            return false;

        // Admin ghosts have CanGhostInteract enabled and are always allowed to activate the spawn.
        if (TryComp<GhostComponent>(user, out var ghost) && ghost.CanGhostInteract)
            return true;

        if (!string.IsNullOrEmpty(trigger.RequiredReligion))
        {
            var requiredReligion = trigger.RequiredReligion.Trim();
            if (HasMatchingReligion(user, requiredReligion))
                return true;

            if (_mind.TryGetMind(user, out var mindId, out _) && HasMatchingReligion(mindId, requiredReligion))
                return true;
        }

        if (trigger.RequiredTrait is { } requiredTrait &&
            _playerManager.TryGetSessionByEntity(user, out var session) &&
            session != null &&
            _preferences.GetPreferencesOrNull(session.UserId)?.SelectedCharacter is HumanoidCharacterProfile profile &&
            profile.TraitPreferences.Contains(requiredTrait))
        {
            return true;
        }

        return false;
    }

    private bool HasMatchingReligion(EntityUid uid, string requiredReligion)
    {
        return TryComp<ReligionMemberComponent>(uid, out var religion) &&
               !string.IsNullOrEmpty(religion.Religion) &&
               string.Equals(religion.Religion.Trim(), requiredReligion, StringComparison.OrdinalIgnoreCase);
    }

    private bool StartEncounter(EntityUid trigger, ProtoId<BossPhaseEncounterPrototype> encounterId)
    {
        if (!_prototypes.TryIndex(encounterId, out var prototype) || prototype.Phases.Count == 0)
        {
            Log.Error($"Не удалось запустить фазовый энкаунтер {encounterId}: прототип не найден или список фаз пуст.");
            return false;
        }

        var returnMapCoordinates = _transform.GetMapCoordinates(trigger);
        var usedItemPrototype = MetaData(trigger).EntityPrototype is { } metaProto
            ? new EntProtoId(metaProto.ID)
            : (EntProtoId?) null;

        var center = FindArenaCenter(returnMapCoordinates, prototype.CenterSearchRadius);

        EntityUid? arena = null;
        if (prototype.ArenaPrototype is { } arenaPrototype)
            arena = Spawn(arenaPrototype, center);

        var controller = Spawn(null, center);
        var encounter = AddComp<BossPhaseEncounterComponent>(controller);
        encounter.Prototype = prototype;
        encounter.PhaseIndex = -1;
        encounter.Center = center;
        encounter.Arena = arena;
        encounter.ReturnMapCoordinates = returnMapCoordinates;
        encounter.UsedItemPrototype = usedItemPrototype;
        encounter.ReturnItemPrototype = prototype.ReturnItemPrototype ?? usedItemPrototype;
        encounter.NextPhaseTime = _timing.CurTime + TimeSpan.FromSeconds(Math.Max(0f, prototype.StartDelay));

        if (prototype.StartEffectPrototype is { } effectPrototype)
            encounter.StartEffect = Spawn(effectPrototype, center);

        if (prototype.Music is { } music)
            StartMusic(controller, encounter, music);

        return true;
    }

    private void StartMusic(EntityUid controller, BossPhaseEncounterComponent encounter, SoundSpecifier music)
    {
        var resolved = _audio.ResolveSound(music);
        var stream = _audio.PlayPvs(resolved, controller, music.Params.WithLoop(true));
        if (stream == null)
            return;

        _audio.SetMapAudio(stream);
        encounter.MusicStream = stream.Value.Entity;
    }

    private void StopMusic(BossPhaseEncounterComponent encounter)
    {
        if (encounter.MusicStream is not { } stream)
            return;

        _audio.Stop(stream);
        encounter.MusicStream = null;
    }

    private void OnEncounterShutdown(EntityUid uid, BossPhaseEncounterComponent encounter, ComponentShutdown args)
    {
        StopMusic(encounter);
    }

    private void OnMobStateChanged(Entity<BossPhaseMobComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            HandlePhaseEnded(ent.Owner, ent.Comp);
    }

    private void OnMobTerminating(Entity<BossPhaseMobComponent> ent, ref EntityTerminatingEvent args)
    {
        if (args.Entity.Owner == ent.Owner)
            HandlePhaseEnded(ent.Owner, ent.Comp);
    }

    private void HandlePhaseEnded(EntityUid mob, BossPhaseMobComponent mobComponent)
    {
        var encounterUid = mobComponent.Encounter;
        if (!Exists(encounterUid) || Terminating(encounterUid))
            return;

        if (!TryComp<BossPhaseEncounterComponent>(encounterUid, out var encounter) || encounter.Finished)
            return;

        if (encounter.CurrentMob != mob)
            return;

        encounter.CurrentMob = null;
        encounter.WipeDeadline = null;

        if (mobComponent.PhaseIndex != encounter.PhaseIndex)
            return;

        if (encounter.PhaseIndex + 1 >= encounter.Prototype.Phases.Count)
        {
            FinishEncounter(encounterUid, encounter, false);
            return;
        }

        encounter.NextPhaseTime = _timing.CurTime + TimeSpan.FromSeconds(Math.Max(0f, encounter.Prototype.PhaseDelay));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BossPhaseEncounterComponent>();

        while (query.MoveNext(out var uid, out var encounter))
        {
            if (encounter.Finished)
                continue;

            UpdateParticipants(encounter);

            if (encounter.NextPhaseTime is { } nextPhaseTime && now >= nextPhaseTime)
            {
                encounter.NextPhaseTime = null;
                SpawnNextPhase(uid, encounter);
                if (encounter.Finished)
                    continue;
            }

            UpdateWipe(uid, encounter, now);
        }
    }

    private void SpawnNextPhase(EntityUid encounterUid, BossPhaseEncounterComponent encounter)
    {
        var nextIndex = encounter.PhaseIndex + 1;
        if (nextIndex >= encounter.Prototype.Phases.Count)
        {
            FinishEncounter(encounterUid, encounter, false);
            return;
        }

        var mob = Spawn(encounter.Prototype.Phases[nextIndex], encounter.Center);
        var mobComponent = AddComp<BossPhaseMobComponent>(mob);
        mobComponent.Encounter = encounterUid;
        mobComponent.PhaseIndex = nextIndex;

        encounter.PhaseIndex = nextIndex;
        encounter.CurrentMob = mob;
        encounter.WipeDeadline = null;

        ApplyPhaseHealthScaling(mob, GetPhaseHealthScale(encounter));
    }

    private float GetPhaseHealthScale(BossPhaseEncounterComponent encounter)
    {
        var minPlayers = Math.Max(1, encounter.Prototype.HealthScalingMinPlayers);
        var maxPlayers = Math.Max(minPlayers, encounter.Prototype.HealthScalingMaxPlayers);
        var maxMultiplier = MathF.Max(1f, encounter.Prototype.HealthScalingMaxMultiplier);

        if (maxPlayers <= minPlayers || maxMultiplier <= 1f)
            return 1f;

        var radius = MathF.Max(0f, encounter.Prototype.ParticipantRadius);
        var radiusSquared = radius * radius;
        var playerCount = 0;
        foreach (var participant in encounter.Participants)
        {
            if (!Exists(participant) || Terminating(participant))
                continue;

            if (!HasComp<ActorComponent>(participant) ||
                HasComp<GhostComponent>(participant) ||
                !TryComp<MobStateComponent>(participant, out var mobState) ||
                !_mobState.IsAlive(participant, mobState))
            {
                continue;
            }

            if (TryComp<TransformComponent>(participant, out var xform))
            {
                if (xform.MapID != encounter.Center.MapId ||
                    (_transform.GetWorldPosition(xform) - encounter.Center.Position).LengthSquared() > radiusSquared)
                {
                    continue;
                }
            }

            playerCount++;
        }

        if (playerCount <= minPlayers)
            return 1f;

        var t = Math.Clamp((playerCount - minPlayers) / (float)(maxPlayers - minPlayers), 0f, 1f);
        return 1f + (maxMultiplier - 1f) * t;
    }

    private void ApplyPhaseHealthScaling(EntityUid mob, float scale)
    {
        if (scale <= 1.0001f)
            return;

        // Labyrinth phases are controllers without mob health; the heart is their health pool.
        if (TryComp<IfritLabyrinthPhaseComponent>(mob, out var labyrinth))
        {
            _labyrinthPhase.ApplyHealthScale(mob, labyrinth, scale);
            return;
        }

        if (TryComp<MobThresholdsComponent>(mob, out var thresholds))
        {
            var original = thresholds.Thresholds.ToArray();
            FixedPoint2? scaledCritical = null;
            FixedPoint2? scaledDead = null;

            foreach (var (threshold, state) in original)
            {
                if (threshold <= FixedPoint2.Zero)
                    continue;

                var scaled = FixedPoint2.New(MathF.Max(1f, MathF.Round(threshold.Float() * scale)));
                if (state == MobState.Critical)
                    scaledCritical = scaled;
                else if (state == MobState.Dead)
                    scaledDead = scaled;

                _mobThreshold.SetMobStateThreshold(mob, scaled, state, thresholds);
            }

            if (scaledCritical is { } critical && scaledDead is { } dead && dead <= critical)
                _mobThreshold.SetMobStateThreshold(mob, critical + FixedPoint2.New(1), MobState.Dead, thresholds);
        }

        if (TryComp<DestructibleComponent>(mob, out var destructible))
        {
            foreach (var threshold in destructible.Thresholds)
                ScaleThresholdTrigger(threshold.Trigger, scale);
        }

        if (TryComp<PassiveDamageComponent>(mob, out var passive) && passive.DamageCap > FixedPoint2.Zero)
            passive.DamageCap = FixedPoint2.New(MathF.Max(1f, MathF.Round(passive.DamageCap.Float() * scale)));

        if (TryComp<SlowOnDamageComponent>(mob, out var slow))
        {
            var scaledThresholds = new Dictionary<FixedPoint2, float>();
            foreach (var (threshold, modifier) in slow.SpeedModifierThresholds)
            {
                var scaled = threshold <= FixedPoint2.Zero
                    ? threshold
                    : FixedPoint2.New(MathF.Max(1f, MathF.Round(threshold.Float() * scale)));
                scaledThresholds[scaled] = modifier;
            }

            slow.SpeedModifierThresholds = scaledThresholds;
        }

        _bossHealthBars.SyncNonBossHealth(mob);
    }

    private static void ScaleThresholdTrigger(IThresholdTrigger? trigger, float scale)
    {
        switch (trigger)
        {
            case DamageTrigger damage:
                damage.Damage = Math.Max(1, (int)MathF.Round(damage.Damage * scale));
                break;
            case DamageGroupTrigger group:
                group.Damage = Math.Max(1, (int)MathF.Round(group.Damage * scale));
                break;
            case AndTrigger and:
                foreach (var child in and.Triggers)
                    ScaleThresholdTrigger(child, scale);
                break;
            case OrTrigger or:
                foreach (var child in or.Triggers)
                    ScaleThresholdTrigger(child, scale);
                break;
        }
    }

    private void UpdateParticipants(BossPhaseEncounterComponent encounter)
    {
        _nearby.Clear();
        _lookup.GetEntitiesInRange(encounter.Center.MapId, encounter.Center.Position,
            encounter.Prototype.ParticipantRadius, _nearby, LookupFlags.Dynamic);

        foreach (var entity in _nearby)
        {
            if (!HasComp<ActorComponent>(entity) ||
                !HasComp<MobStateComponent>(entity) ||
                HasComp<GhostComponent>(entity))
            {
                continue;
            }

            encounter.Participants.Add(entity);
        }
    }

    private void UpdateWipe(EntityUid encounterUid, BossPhaseEncounterComponent encounter, TimeSpan now)
    {
        if (encounter.Participants.Count == 0 ||
            encounter.CurrentMob is not { } boss ||
            !Exists(boss) ||
            Terminating(boss) ||
            _mobState.IsDead(boss))
        {
            encounter.WipeDeadline = null;
            return;
        }

        if (AnyParticipantAlive(encounter))
        {
            encounter.WipeDeadline = null;
            return;
        }

        encounter.WipeDeadline ??= now + TimeSpan.FromSeconds(Math.Max(0f, encounter.Prototype.WipeDelay));

        if (now >= encounter.WipeDeadline)
            FinishEncounter(encounterUid, encounter, true);
    }

    private bool AnyParticipantAlive(BossPhaseEncounterComponent encounter)
    {
        foreach (var participant in encounter.Participants)
        {
            if (!Exists(participant) || Terminating(participant))
                continue;

            if (HasComp<GhostComponent>(participant))
                continue;

            if (TryComp<MobStateComponent>(participant, out var mobState) && _mobState.IsAlive(participant, mobState))
                return true;
        }

        return false;
    }

    private void FinishEncounter(EntityUid encounterUid, BossPhaseEncounterComponent encounter, bool wiped)
    {
        if (encounter.Finished)
            return;

        encounter.Finished = true;
        StopMusic(encounter);

        if (wiped && encounter.CurrentMob is { } boss && Exists(boss) && !Terminating(boss))
        {
            if (encounter.Prototype.DeleteBossOnWipe)
                QueueDel(boss);
            else
                RemComp<BossPhaseMobComponent>(boss);
        }

        if (encounter.CurrentMob is { } currentMob && Exists(currentMob) && !Terminating(currentMob))
            RemComp<BossPhaseMobComponent>(currentMob);

        encounter.CurrentMob = null;

        if (encounter.Arena is { } arena && Exists(arena) && !Terminating(arena))
            _arenaSystem.RemoveArena(arena);
        encounter.Arena = null;

        if (encounter.StartEffect is { } effect && Exists(effect) && !Terminating(effect))
            QueueDel(effect);
        encounter.StartEffect = null;

        if (wiped && encounter.Prototype.ReturnItemOnWipe && encounter.ReturnItemPrototype is { } returnPrototype)
            Spawn(returnPrototype, encounter.ReturnMapCoordinates);

        QueueDel(encounterUid);
    }

    private MapCoordinates FindArenaCenter(MapCoordinates origin, float searchRadius)
    {
        EntityUid gridUid = default;
        MapGridComponent? grid = null;

        if (!_mapManager.TryFindGridAt(origin, out gridUid, out grid))
        {
            var gridQuery = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
            var bestDistance = float.MaxValue;

            while (gridQuery.MoveNext(out var uid, out var gridComp, out var gridXform))
            {
                if (gridXform.MapID != origin.MapId)
                    continue;

                var distance = (_transform.GetWorldPosition(gridXform) - origin.Position).LengthSquared();
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                gridUid = uid;
                grid = gridComp;
            }
        }

        if (grid == null)
            return origin;

        var gridXformComp = Transform(gridUid);
        var (gridWorldPos, gridWorldRot) = _transform.GetWorldPositionRotation(gridXformComp);
        var localPos = (-gridWorldRot).RotateVec(origin.Position - gridWorldPos);
        var tileSize = grid.TileSize;

        var centerTile = new Vector2i(
            (int) MathF.Floor(localPos.X / tileSize),
            (int) MathF.Floor(localPos.Y / tileSize));

        var radiusTiles = Math.Max(0, (int) MathF.Ceiling(searchRadius));
        var visited = new HashSet<Vector2i> { centerTile };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(centerTile);

        Vector2i? chosen = null;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var dx = current.X - centerTile.X;
            var dy = current.Y - centerTile.Y;
            if (dx * dx + dy * dy > radiusTiles * radiusTiles)
                continue;

            if (IsOpenTile(gridUid, grid, current))
            {
                chosen = current;
                break;
            }

            foreach (var direction in BfsDirections)
            {
                var next = new Vector2i(current.X + direction.X, current.Y + direction.Y);
                if (visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        if (chosen is not { } tile)
            return origin;

        if (!_map.TryGetTileRef(gridUid, grid, tile, out var tileRef))
            return origin;

        return _transform.ToMapCoordinates(_turf.GetTileCenter(tileRef));
    }

    private bool IsOpenTile(EntityUid gridUid, MapGridComponent grid, Vector2i indices)
    {
        if (!_map.TryGetTileRef(gridUid, grid, indices, out var tileRef))
            return false;

        if (_turf.IsSpace(tileRef))
            return false;

        return !_turf.IsTileBlocked(tileRef, CollisionGroup.MobMask);
    }
}
