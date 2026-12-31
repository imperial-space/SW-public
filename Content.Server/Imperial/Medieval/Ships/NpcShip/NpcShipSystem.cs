using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.Body.Systems;
using Content.Server.Imperial.Medieval.Cannon;
using Content.Server.Imperial.Medieval.Ships.Anchor;
using Content.Server.Imperial.Medieval.Ships.Hull;
using Content.Shared.Imperial.Medieval.NeedSleep;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Administration.Ships;
using Content.Shared.Imperial.Medieval.CartographerTable;
using Content.Shared.Imperial.Medieval.Ships.Anchor;
using Content.Shared.Imperial.Medieval.Ships.Flagpole;
using Content.Shared.Imperial.Medieval.Ships.Helm;
using Content.Shared.Imperial.Medieval.Ships.Islands;
using Content.Shared.Imperial.Medieval.Ships.NpcShip;
using Content.Shared.Imperial.Medieval.Ships.Sail;
using Content.Shared.Imperial.Medieval.Ships.Sea;
using Content.Shared.Imperial.Medieval.Ships.ShipDrowning;
using Content.Shared.Imperial.Medieval.Sleep;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Content.Shared.SSDIndicator;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Runs the ship AI: picks targets, steers the helm, trims the sails and fires the cannons.
/// </summary>
public sealed class NpcShipSystem : EntitySystem
{
    private const float UpdateIntervalSeconds = 0.2f;
    private const float RetargetIntervalSeconds = 0.75f;
    private const float IdleRetargetIntervalSeconds = 2f;
    private const float SteeringIntervalSeconds = 0.2f;
    private const float LookAheadDistance = 14f;
    private const float ExtraLookAheadDistance = 10f;
    private const float LookAheadSpeedFactor = 1.2f;
    private const float CombatLookAheadBonus = 18f;
    private const float IntruderVisionRange = 10.5f;
    private const float IntruderAlertMemorySeconds = 5f;
    private const float PirateSailSize = 10f;
    public const float BossShipClearance = 12f;
    private const float CrewSpawnSpacing = 0.72f;
    private const float AvoidanceBuffer = 1.5f;
    private const float ContactMargin = 1f;
    private const float NpcHelmTurnMultiplier = 8f;
    private const float NpcHelmStabilizingMultiplier = 6f;
    private const float NpcHelmMotionMultiplier = 1.5f;
    private const int AvoidanceSectorStepDegrees = 15;
    private const int AvoidanceSectorCount = 12;
    private const float AvoidanceAlignmentDegrees = 15f;
    private const float OrbitAlignmentErrorDegrees = 30f;
    private const float FullHelmWheelAngle = 180f;
    private const int RecoverySectorStepDegrees = 30;
    private const int RecoverySectorCount = 6;

    private const string BossShipPath = "/Maps/Imperial/Medieval/Ships/LargeShip12GRID.yml";
    private const string FogVisualPrototype = "MedievalNpcShipFog";
    private const string FogVeilVisualPrototype = "MedievalNpcShipFogVeil";
    private const string FogVisualSmallPrototype = "MedievalNpcShipFogSmall";
    private const string FogVeilVisualSmallPrototype = "MedievalNpcShipFogVeilSmall";
    private const string PirateSailPrototype = "MedievalNpcShipPirateSailReady";

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly MapLoaderSystem _mapLoader = default!;
    [Dependency] private readonly AppearanceSystem _appearance = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly CannonSystem _cannonSystem = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly ServerMedievalAnchorSystem _anchor = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedGodmodeSystem _godmode = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly NpcFactionSystem _npcFaction = default!;
    [Dependency] private readonly MedievalShipFlagpoleSystemShared _flagpole = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly PvsOverrideSystem _pvsOverride = default!;

    private TimeSpan _nextUpdate;
    private readonly List<EntityUid> _cannonCache = new();
    private List<Entity<MapGridComponent>> _obstacleGrids = new();
    private readonly HashSet<Entity<CannonComponent>> _cannonLookup = new();
    private readonly List<EntityUid> _staleCooldownKeys = new();
    private readonly List<EntityUid> _stationOperatorsCache = new();
    private readonly List<EntityUid> _shootableCannons = new();
    private readonly List<(EntityUid Cannon, int Priority)> _cannonPriorityCache = new();
    private readonly HashSet<EntityUid> _stationTileContents = new();
    private readonly HashSet<Entity<MobStateComponent>> _shipEnemyLookup = new();
    private readonly List<EntityUid> _shipEnemies = new();

    private static readonly Vector2i[] StationStandOffsets =
    {
        new(0, -1),
        new(0, 1),
        new(-1, 0),
        new(1, 0),
        new(-1, -1),
        new(1, -1),
        new(-1, 1),
        new(1, 1),
    };

    private static readonly Vector2i[] CardinalTileOffsets =
    {
        new(0, 1),
        new(0, -1),
        new(1, 0),
        new(-1, 0),
    };

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NpcShipComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<NpcShipComponent, NpcShipTakeStationDoAfterEvent>(OnTakeStationDoAfter);
        SubscribeLocalEvent<NpcShipComponent, NpcShipCannonFireDoAfterEvent>(OnCannonFireDoAfter);
        SubscribeLocalEvent<NpcShipCrewComponent, TryingToSleepEvent>(OnCrewTryingToSleep);
        SubscribeLocalEvent<NpcShipCrewComponent, RefreshMovementSpeedModifiersEvent>(OnCrewRefreshMovementSpeedModifiers);
    }

    private void OnCrewTryingToSleep(EntityUid uid, NpcShipCrewComponent component, ref TryingToSleepEvent args)
    {
        args.Cancelled = true;
    }

    private void OnCrewRefreshMovementSpeedModifiers(
        EntityUid uid,
        NpcShipCrewComponent component,
        ref RefreshMovementSpeedModifiersEvent args)
    {
        if (component.CaptainAliveSpeedBuffActive && component.CaptainAliveSpeedMultiplier > 0f)
            args.ModifySpeed(component.CaptainAliveSpeedMultiplier);
    }

    public bool IsSeaMap(MapId mapId)
    {
        return _map.TryGetMap(mapId, out var mapUid) && HasComp<SeaComponent>(mapUid.Value);
    }

    public bool TryGetRandomSeaMap(out MapId mapId)
    {
        var seaMaps = new List<MapId>();
        var query = EntityQueryEnumerator<SeaComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var xform))
        {
            seaMaps.Add(xform.MapID);
        }

        if (seaMaps.Count == 0)
        {
            mapId = MapId.Nullspace;
            return false;
        }

        mapId = _random.Pick(seaMaps);
        return true;
    }

    public bool HasActiveNpcShip()
    {
        var query = EntityQueryEnumerator<NpcShipComponent>();
        while (query.MoveNext(out var ship, out _))
        {
            if (!TerminatingOrDeleted(ship))
                return true;
        }

        return false;
    }

    private void OnShutdown(EntityUid uid, NpcShipComponent component, ComponentShutdown args)
    {
        RestoreHelmBoost(uid, component);
        RemoveShipFog(component);
        RemoveTargetFog(component);
        component.StationOperators.Clear();
        component.StationRetryAfter.Clear();

        foreach (var crew in component.Crew)
        {
            if (!TerminatingOrDeleted(crew))
                QueueDel(crew);
        }

        component.Crew.Clear();
    }

    private void ApplyHelmBoost(EntityUid ship, NpcShipComponent component, ShipGridComponent shipGrid)
    {
        if (component.HelmBoostApplied ||
            shipGrid.Helm is not { } helmUid ||
            TerminatingOrDeleted(helmUid) ||
            !TryComp<HelmComponent>(helmUid, out var helm))
        {
            return;
        }

        component.BaseHelmTurnImpulseScalar = helm.TurnImpulseScalar;
        component.BaseHelmStabilizingImpulseScalar = helm.StabilizingImpulseScalar;
        component.BaseHelmMinMotionFactor = helm.MinMotionFactor;

        helm.TurnImpulseScalar *= NpcHelmTurnMultiplier;
        helm.StabilizingImpulseScalar *= NpcHelmStabilizingMultiplier;
        helm.MinMotionFactor *= NpcHelmMotionMultiplier;
        component.HelmBoostApplied = true;
    }

    private void RestoreHelmBoost(EntityUid ship, NpcShipComponent component)
    {
        if (!component.HelmBoostApplied)
            return;

        component.HelmBoostApplied = false;

        if (TryComp<ShipGridComponent>(ship, out var shipGrid) &&
            shipGrid.Helm is { } helmUid &&
            !TerminatingOrDeleted(helmUid) &&
            TryComp<HelmComponent>(helmUid, out var helm))
        {
            helm.TurnImpulseScalar = component.BaseHelmTurnImpulseScalar;
            helm.StabilizingImpulseScalar = component.BaseHelmStabilizingImpulseScalar;
            helm.MinMotionFactor = component.BaseHelmMinMotionFactor;
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        if (curTime < _nextUpdate)
            return;

        _nextUpdate = curTime + TimeSpan.FromSeconds(UpdateIntervalSeconds);

        var windEnabled = _cfg.GetCVar(ShipsCCVars.WindEnabled);
        var windRotation = _cfg.GetCVar(ShipsCCVars.WindRotation);
        var windAngle = Angle.FromDegrees(float.IsFinite(windRotation) ? windRotation : 0f);

        var query = EntityQueryEnumerator<NpcShipComponent>();
        while (query.MoveNext(out var ship, out var component))
        {
            UpdateShip(ship, component, curTime, windEnabled, windAngle);
        }
    }

    private void UpdateShip(
        EntityUid ship,
        NpcShipComponent component,
        TimeSpan curTime,
        bool windEnabled,
        Angle windAngle)
    {
        if (TerminatingOrDeleted(ship))
            return;

        if (!component.AiInitialized)
        {
            InitializeShip(ship, component);
            if (!component.AiInitialized)
                return;
        }

        if (!TryComp<ShipGridComponent>(ship, out var shipGrid) ||
            !TryComp<MapGridComponent>(ship, out var mapGrid) ||
            shipGrid.TileCount <= 0)
        {
            QueueDel(ship);
            return;
        }

        // Keep the grid awake while the AI is sailing: small sail or helm impulses can otherwise fall
        // below the physics sleep threshold, get cleared on sleep, and leave the ship unable to turn or move.
        if (TryComp<PhysicsComponent>(ship, out var shipPhysics))
        {
            _physics.SetSleepingAllowed(ship, shipPhysics, false);
            _physics.WakeBody(ship, body: shipPhysics);
            _physics.SetSleepTime(shipPhysics, 0f);
        }

        var mapId = _transform.GetMapId(ship);
        CheckCrewLeftShip(ship, component, mapId, mapGrid);
        UpdateCrewSpeedBuff(component);
        KeepTreasureChestsAlive(ship, component);

        FindEnemiesOnShip(ship, component, mapGrid);
        HandleIntruderAlert(ship, component, curTime);

        if (component.Disabled)
        {
            RemoveTargetFog(component);
            return;
        }

        if (IsHelmBroken(shipGrid))
        {
            HandleBrokenHelm(ship, component, shipGrid);
            return;
        }

        if (curTime >= component.NextRetarget)
        {
            component.NextRetarget = curTime + TimeSpan.FromSeconds(
                component.Target == null ? IdleRetargetIntervalSeconds : RetargetIntervalSeconds);
            UpdateTarget(ship, component, mapGrid);
        }

        UpdateStations(ship, component, shipGrid, mapGrid, curTime);

        UpdateTargetFog(ship, component);

        if (curTime < component.NextSteer)
            return;

        component.NextSteer = curTime + TimeSpan.FromSeconds(SteeringIntervalSeconds);

        if (TryCapture(ship, component, shipGrid))
            return;

        SteerShip(ship, component, shipGrid, mapGrid, curTime, windEnabled, windAngle);
        UpdateCannons(ship, component, mapGrid, curTime);
    }

    private void InitializeShip(EntityUid ship, NpcShipComponent component)
    {
        if (!TryComp<MapGridComponent>(ship, out var mapGrid) ||
            !TryComp<ShipGridComponent>(ship, out var shipGrid))
        {
            RemCompDeferred<NpcShipComponent>(ship);
            return;
        }

        EnsureComp<ShipDrowningComponent>(ship);

        var mapId = _transform.GetMapId(ship);
        component.HomeSet = true;
        component.HomeMap = mapId;
        component.HomePosition = GetGridCenter(ship, mapGrid);

        RefreshCannons(ship, component, mapGrid);
        ApplyHelmBoost(ship, component, shipGrid);
        RaisePirateFlag(ship);
        SpawnTreasureChests(ship, component);
        SpawnShipFog(ship, component, mapGrid);
        ReplaceSailsWithPirate(ship, shipGrid);

        foreach (var sailUid in shipGrid.Sails)
        {
            if (TerminatingOrDeleted(sailUid) ||
                EntityManager.IsQueuedForDeletion(sailUid) ||
                !TryComp<SailComponent>(sailUid, out var sail))
            {
                continue;
            }

            if (!sail.Folded)
                continue;

            sail.Folded = false;
            Dirty(sailUid, sail);
            _appearance.SetData(sailUid, SailVisuals.Folded, false);
        }

        SpawnCrew(ship, component, shipGrid, mapGrid);

        component.AiInitialized = true;
        component.NextRetarget = TimeSpan.Zero;
        component.NextSteer = TimeSpan.Zero;
        component.NextWeaponRefresh = TimeSpan.Zero;
        component.Orbiting = false;
        component.SailsForward = true;
        component.HelmEverReady = false;
        component.PatrolHeading = Vector2.Zero;
        component.PatrolReturning = false;
        component.NextPatrolTurn = TimeSpan.Zero;
    }

    private void RaisePirateFlag(EntityUid ship)
    {
        var query = EntityQueryEnumerator<MedievalShipFlagpoleComponent, TransformComponent>();
        while (query.MoveNext(out var flagpoleUid, out var flagpole, out var xform))
        {
            if (xform.GridUid != ship)
                continue;

            _flagpole.SetFlag((flagpoleUid, flagpole), MedievalShipFlagpoleMenuAction.Pirate);
        }
    }

    private void ReplaceSailsWithPirate(EntityUid ship, ShipGridComponent shipGrid)
    {
        if (!_prototype.HasIndex<EntityPrototype>(PirateSailPrototype))
            return;

        var oldSails = new List<EntityUid>(shipGrid.Sails);
        foreach (var oldSail in oldSails)
        {
            if (TerminatingOrDeleted(oldSail) || EntityManager.IsQueuedForDeletion(oldSail))
                continue;

            var oldXform = Transform(oldSail);
            var localPosition = oldXform.LocalPosition;
            var localRotation = oldXform.LocalRotation;
            var anchored = oldXform.Anchored;
            TryComp<SailComponent>(oldSail, out var oldSailComp);

            var newSail = Spawn(PirateSailPrototype, new EntityCoordinates(ship, localPosition));
            _transform.SetLocalRotation(newSail, localRotation);

            if (anchored && !Transform(newSail).Anchored)
                _transform.AnchorEntity(newSail);

            if (oldSailComp != null && TryComp<SailComponent>(newSail, out var newSailComp))
            {
                // The updated base lowered sail power; keep pirate sails strong enough to reach the ship speed cap.
                newSailComp.SailSize = MathF.Max(oldSailComp.SailSize, PirateSailSize);
                newSailComp.Push = oldSailComp.Push;
                newSailComp.Folded = oldSailComp.Folded;
                Dirty(newSail, newSailComp);
            }

            QueueDel(oldSail);
        }
    }

    private static readonly Vector2[] TreasureChestOffsets =
    {
        new(1.5f, -0.5f),
        new(0.5f, 2.5f),
        new(-2.5f, 0.5f),
    };

    private void SpawnTreasureChests(EntityUid ship, NpcShipComponent component)
    {
        foreach (var offset in TreasureChestOffsets)
        {
            // MedievalTreasureChest fills itself from MedievalTreasureChestLootTable.
            var chest = Spawn("MedievalTreasureChest", new EntityCoordinates(ship, offset));
            EnsureComp<CartographerRadarMarkerComponent>(chest, out var radarMarker);
            radarMarker.Color = Color.FromHex("#F7C948");
            radarMarker.Size = 0.5f;
            radarMarker.ZoomScaling = false;
            radarMarker.RsiPath = "/Textures/Imperial/Medieval/Ships/CartographerTableMarkers.rsi";
            radarMarker.State = "circle32x32";
            component.TreasureChests.Add(chest);

            if (TryComp<TimedDespawnComponent>(chest, out var timedDespawn))
                component.TreasureChestLifetimes[chest] = timedDespawn.Lifetime;
        }
    }

    private void SpawnShipFog(EntityUid ship, NpcShipComponent component, MapGridComponent mapGrid)
    {
        RemoveShipFog(component);
        component.FogCarrier = CreateFogShroud(ship, mapGrid, component.FogVisuals);
    }

    private void UpdateTargetFog(EntityUid ship, NpcShipComponent component)
    {
        if (component.Target is not { } target ||
            TerminatingOrDeleted(target) ||
            EntityManager.IsQueuedForDeletion(target) ||
            target == ship ||
            HasComp<NpcShipComponent>(target) ||
            !HasComp<ShipGridComponent>(target) ||
            _transform.GetMapId(target) != _transform.GetMapId(ship) ||
            !TryComp<MapGridComponent>(target, out var targetMapGrid))
        {
            RemoveTargetFog(component);
            return;
        }

        if (component.TargetFogTarget == target &&
            component.TargetFogCarrier is { } existingCarrier &&
            !TerminatingOrDeleted(existingCarrier) &&
            Transform(existingCarrier).GridUid == target)
        {
            return;
        }

        RemoveTargetFog(component);
        var carrier = CreateFogShroud(target, targetMapGrid, component.TargetFogVisuals);
        if (carrier == null)
            return;

        component.TargetFogTarget = target;
        component.TargetFogCarrier = carrier;
    }

    private EntityUid? CreateFogShroud(EntityUid grid, MapGridComponent mapGrid, List<EntityUid> visuals)
    {
        visuals.Clear();

        var aabb = mapGrid.LocalAABB;
        var size = MathF.Max(aabb.Width, aabb.Height);
        var small = size < 26f;
        var fogPrototype = small ? FogVisualSmallPrototype : FogVisualPrototype;
        var veilPrototype = small ? FogVeilVisualSmallPrototype : FogVeilVisualPrototype;
        if (!_prototype.HasIndex<EntityPrototype>(fogPrototype) ||
            !TryFindFogCarrierPosition(grid, mapGrid, out var carrierPosition))
        {
            return null;
        }

        // Keep the fog on a carrier standing on a ship tile: entities placed on empty grid tiles get
        // detached from the grid, while transform children of the carrier inherit its grid and
        // follow the ship everywhere, including over open water around the hull.
        var carrier = Spawn(null, new EntityCoordinates(grid, carrierPosition));
        if (Transform(carrier).GridUid != grid)
        {
            QueueDel(carrier);
            return null;
        }

        // Puffs are children of the carrier, so one global override keeps the whole shroud sent to every player
        // wherever they are: at the bow, at the stern, or out at sea.
        _pvsOverride.AddGlobalOverride(carrier);

        var center = aabb.Center;
        var half = aabb.Size * 0.5f;
        var baseOffset = center - carrierPosition;

        // Ring of fog banks hugging the hull; the puffs overlap into a drifting shroud around the ship.
        var ringCount = small ? 6 : 8;
        var radiusX = MathF.Max(half.X + 1f, 2f) * 0.8f;
        var radiusY = MathF.Max(half.Y + 1f, 2f) * 0.82f;
        var jitterX = small ? 0.45f : 0.8f;
        var jitterY = small ? 0.7f : 1.2f;
        for (var i = 0; i < ringCount; i++)
        {
            var angle = MathF.Tau * i / ringCount + _random.NextFloat(-0.16f, 0.16f);
            var offset = baseOffset + new Vector2(
                MathF.Cos(angle) * radiusX + _random.NextFloat(-jitterX, jitterX),
                MathF.Sin(angle) * radiusY + _random.NextFloat(-jitterY, jitterY));
            SpawnFogVisual(
                carrier,
                visuals,
                fogPrototype,
                offset,
                Angle.FromDegrees(_random.NextFloat(0f, 360f)));
        }

        // Interior puffs spread over the whole deck so the fog is visible across the entire ship,
        // not only around its perimeter.
        var spacing = small ? 5.5f : 10f;
        var columns = Math.Clamp((int)MathF.Ceiling(aabb.Width / spacing), 1, 6);
        var rows = Math.Clamp((int)MathF.Ceiling(aabb.Height / spacing), 1, 10);
        var gridJitter = small ? 0.5f : 1f;
        for (var ix = 0; ix < columns; ix++)
        {
            for (var iy = 0; iy < rows; iy++)
            {
                var u = (ix + 0.5f) / columns;
                var v = (iy + 0.5f) / rows;
                var offset = baseOffset + new Vector2(
                    (u - 0.5f) * aabb.Width + _random.NextFloat(-gridJitter, gridJitter),
                    (v - 0.5f) * aabb.Height + _random.NextFloat(-gridJitter, gridJitter));
                SpawnFogVisual(
                    carrier,
                    visuals,
                    fogPrototype,
                    offset,
                    Angle.FromDegrees(_random.NextFloat(0f, 360f)));
            }
        }

        if (!_prototype.HasIndex<EntityPrototype>(veilPrototype))
            return carrier;

        // Two large, thinner veils stretch along the length of the ship to tie the banks together.
        for (var i = 0; i < 2; i++)
        {
            var sign = i == 0 ? -1f : 1f;
            var offset = baseOffset + new Vector2(
                _random.NextFloat(-half.X * 0.25f, half.X * 0.25f),
                sign * half.Y * 0.38f);
            SpawnFogVisual(
                carrier,
                visuals,
                veilPrototype,
                offset,
                Angle.FromDegrees(_random.NextFloat(0f, 360f)));
        }

        return carrier;
    }

    private bool TryFindFogCarrierPosition(EntityUid grid, MapGridComponent mapGrid, out Vector2 localPosition)
    {
        var center = mapGrid.LocalAABB.Center;
        var best = center;
        var bestDistance = float.MaxValue;

        foreach (var tile in _map.GetAllTiles(grid, mapGrid))
        {
            var position = _map.GridTileToLocal(grid, mapGrid, tile.GridIndices).Position;
            var distance = Vector2.DistanceSquared(position, center);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = position;
        }

        localPosition = best;
        return bestDistance < float.MaxValue;
    }

    private void SpawnFogVisual(
        EntityUid carrier,
        List<EntityUid> visuals,
        string prototype,
        Vector2 localPosition,
        Angle rotation)
    {
        var fog = SpawnAttachedTo(
            prototype,
            new EntityCoordinates(carrier, localPosition),
            rotation: rotation);
        visuals.Add(fog);
    }

    private void RemoveShipFog(NpcShipComponent component)
    {
        RemoveFogShroud(component.FogCarrier, component.FogVisuals);
        component.FogCarrier = null;
    }

    private void RemoveTargetFog(NpcShipComponent component)
    {
        RemoveFogShroud(component.TargetFogCarrier, component.TargetFogVisuals);
        component.TargetFogCarrier = null;
        component.TargetFogTarget = null;
    }

    private void RemoveFogShroud(EntityUid? carrier, List<EntityUid> visuals)
    {
        if (carrier is { } carrierUid &&
            !TerminatingOrDeleted(carrierUid) &&
            !EntityManager.IsQueuedForDeletion(carrierUid))
        {
            // Removing the carrier also removes all fog puffs attached to it.
            _pvsOverride.RemoveGlobalOverride(carrierUid);
            QueueDel(carrierUid);
        }
        else
        {
            foreach (var fog in visuals)
            {
                if (!TerminatingOrDeleted(fog) && !EntityManager.IsQueuedForDeletion(fog))
                    QueueDel(fog);
            }
        }

        visuals.Clear();
    }

    private void SpawnCrew(EntityUid ship, NpcShipComponent component, ShipGridComponent shipGrid, MapGridComponent mapGrid)
    {
        if (component.CrewCount > 0 && _prototype.HasIndex<EntityPrototype>(component.CrewPrototype))
        {
            var center = mapGrid.LocalAABB.Center;
            var armoredCount = Math.Clamp(component.ArmoredCrewCount, 0, component.CrewCount);
            for (var i = 0; i < component.CrewCount; i++)
            {
                var crew = Spawn(component.CrewPrototype, new EntityCoordinates(ship, center + GetCrewSpawnOffset(i)));
                SetupCrewMember(crew, captain: false, armored: i >= component.CrewCount - armoredCount);
                component.Crew.Add(crew);
            }
        }

        if (!_prototype.HasIndex<EntityPrototype>(component.CaptainPrototype))
            return;

        var captainPosition = GetCaptainSpawnPosition(ship, mapGrid, component);
        var captain = Spawn(component.CaptainPrototype, new EntityCoordinates(ship, captainPosition));
        SetupCrewMember(captain, captain: true);
        component.Crew.Add(captain);
        component.Captain = captain;
    }

    private static Vector2 GetCrewSpawnOffset(int index)
    {
        // Spawn the sailors in a loose grid around the ship center instead of a random clump.
        // Overlapping crew at spawn can wedge each other against railings and keep a replacement
        // helmsman from ever leaving the muster point.
        const int columns = 4;
        const int rows = 3;
        if (index < columns * rows)
        {
            var column = index % columns;
            var row = index / columns;
            return new Vector2(
                (column - (columns - 1) * 0.5f) * CrewSpawnSpacing,
                (row - (rows - 1) * 0.5f) * CrewSpawnSpacing);
        }

        var angle = index * 2.3999632f;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 1.1f;
    }

    private Vector2 GetCaptainSpawnPosition(EntityUid ship, MapGridComponent mapGrid, NpcShipComponent component)
    {
        var localPosition = component.CaptainSpawnLocal;
        var worldPosition = _transform.ToMapCoordinates(new EntityCoordinates(ship, localPosition)).Position;
        var tile = _map.WorldToTile(ship, mapGrid, worldPosition);
        if (_map.TryGetTileRef(ship, mapGrid, tile, out var tileRef) && !tileRef.Tile.IsEmpty)
            return localPosition;

        return mapGrid.LocalAABB.Center;
    }

    private void SetupCrewMember(EntityUid crew, bool captain, bool armored = false)
    {
        var marker = EnsureComp<NpcShipCrewComponent>(crew);
        marker.Captain = captain;
        marker.Armored = armored;
        EnsureComp<NpcShipCrewMarkerComponent>(crew);

        // BaseMobSpecies has SSDIndicator with IsSSD=true by default; without a player attached
        // the SSD sleep timer puts map-spawned crew to sleep after ic.ssd_sleep_time.
        var ssd = EnsureComp<SSDIndicatorComponent>(crew);
        ssd.IsSSD = false;
        Dirty(crew, ssd);

        RemComp<NeedSleepComponent>(crew);
        RemComp<SleepingComponent>(crew);
        EnsureComp<ForcedSleepImmuneComponent>(crew);

        if (captain)
        {
            EquipClothing(crew, "ClothingHeadHatPirate", "head");
            EquipClothing(crew, "ClothingEyesEyepatch", "eyes");
            EquipClothing(crew, "ClothingOuterCoatPirate", "outerClothing");
            EquipClothing(crew, "MedievalShoesSpeed", "shoes");
            EquipClothing(crew, "MedievalForstoneGloves", "gloves");
            if (!EquipClothing(crew, "MedaljonDef", "neck"))
                EquipClothing(crew, "MedaljonDef", "ears");
        }
        else
        {
            EquipClothing(crew, "ClothingHeadBandBlack", "head");
            if (armored)
                EquipClothing(crew, "MedievalClothingOuterArmorIronCuirassLight", "outerClothing");
        }

        EquipHand(crew, "MedievalSaberSteel");
    }

    private bool EquipClothing(EntityUid mob, string prototype, string slot)
    {
        var item = Spawn(prototype, Transform(mob).Coordinates);
        if (_inventory.TryEquip(mob, item, slot, silent: true, force: true))
            return true;

        Log.Warning($"Failed to equip {prototype} on NPC ship crew {ToPrettyString(mob)} in slot {slot}.");
        QueueDel(item);
        return false;
    }

    private void EquipHand(EntityUid mob, string prototype)
    {
        var item = Spawn(prototype, Transform(mob).Coordinates);
        if (_hands.TryPickupAnyHand(mob, item, checkActionBlocker: false, animate: false))
            return;

        _hands.PickupOrDrop(mob, item, checkActionBlocker: false, animate: false);
    }

    private void CheckCrewLeftShip(EntityUid ship, NpcShipComponent component, MapId mapId, MapGridComponent mapGrid)
    {
        if (component.Crew.Count == 0)
            return;

        foreach (var crew in component.Crew)
        {
            if (TerminatingOrDeleted(crew) ||
                EntityManager.IsQueuedForDeletion(crew) ||
                !_mobState.IsAlive(crew))
            {
                continue;
            }

            var crewXform = Transform(crew);
            var onShip = crewXform.MapID == mapId && crewXform.GridUid == ship;

            if (onShip)
            {
                var worldPos = _transform.GetWorldPosition(crewXform);
                var tile = _map.WorldToTile(ship, mapGrid, worldPos);
                onShip = _map.TryGetTileRef(ship, mapGrid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
            }

            if (!onShip)
            {
                if (TryComp<NpcShipCrewComponent>(crew, out var crewComp) &&
                    crewComp.Station is { } station)
                {
                    ReleaseStation(ship, component, station, crew, retryLater: false, restoreHtn: false);
                }

                CrumbleCrew(crew, ship);
            }
        }
    }

    /// <summary>
    /// A skeleton leaving the ship crumbles into its bones instead of just dying.
    /// </summary>
    private void CrumbleCrew(EntityUid crew, EntityUid ship)
    {
        if (TerminatingOrDeleted(crew) || EntityManager.IsQueuedForDeletion(crew))
            return;

        if (TryComp<BodyComponent>(crew, out var body))
        {
            _body.GibBody(crew, body: body, gibSoundOverride: body.GibSound);
            return;
        }

        _mobState.ChangeMobState(crew, MobState.Dead, origin: ship);
    }

    private void UpdateCrewSpeedBuff(NpcShipComponent component)
    {
        var captainAlive = component.Captain is { } captain &&
                           !TerminatingOrDeleted(captain) &&
                           !EntityManager.IsQueuedForDeletion(captain) &&
                           _mobState.IsAlive(captain);
        var multiplier = MathF.Max(0.1f, component.CaptainAliveSpeedMultiplier);

        foreach (var crew in component.Crew)
        {
            if (TerminatingOrDeleted(crew) ||
                EntityManager.IsQueuedForDeletion(crew) ||
                !TryComp<NpcShipCrewComponent>(crew, out var crewComp))
            {
                continue;
            }

            var crewAlive = _mobState.IsAlive(crew);
            var shouldBuff = captainAlive && crewAlive;

            if (crewComp.CaptainAliveSpeedBuffActive != shouldBuff ||
                !MathHelper.CloseTo(crewComp.CaptainAliveSpeedMultiplier, multiplier))
            {
                crewComp.CaptainAliveSpeedBuffActive = shouldBuff;
                crewComp.CaptainAliveSpeedMultiplier = multiplier;

                if (crewAlive && TryComp<MovementSpeedModifierComponent>(crew, out _))
                    _movementSpeed.RefreshMovementSpeedModifiers(crew);
            }
        }
    }

    private void KeepTreasureChestsAlive(EntityUid ship, NpcShipComponent component)
    {
        if (component.TreasureChests.Count == 0)
            return;

        if (component.Captain is not { } captain ||
            TerminatingOrDeleted(captain) ||
            EntityManager.IsQueuedForDeletion(captain) ||
            !_mobState.IsAlive(captain))
        {
            return;
        }

        foreach (var chest in component.TreasureChests)
        {
            if (TerminatingOrDeleted(chest) || !TryComp<TimedDespawnComponent>(chest, out var timed))
                continue;

            if (component.TreasureChestLifetimes.TryGetValue(chest, out var lifetime))
                timed.Lifetime = lifetime;
            else
                timed.Lifetime = MathF.Max(timed.Lifetime, 600f);
        }
    }

    private void FindEnemiesOnShip(EntityUid ship, NpcShipComponent component, MapGridComponent mapGrid)
    {
        _shipEnemies.Clear();
        _shipEnemyLookup.Clear();
        _lookup.GetLocalEntitiesIntersecting(ship, mapGrid.LocalAABB, _shipEnemyLookup);

        foreach (var (mob, _) in _shipEnemyLookup)
        {
            if (TerminatingOrDeleted(mob) ||
                EntityManager.IsQueuedForDeletion(mob) ||
                !_mobState.IsAlive(mob) ||
                HasComp<NpcShipCrewComponent>(mob) ||
                !HasComp<BodyComponent>(mob))
            {
                continue;
            }

            if (IsHostileToCrew(component, mob))
                _shipEnemies.Add(mob);
        }
    }

    private bool IsHostileToCrew(NpcShipComponent component, EntityUid target)
    {
        if (!TryComp<NpcFactionMemberComponent>(target, out var targetFaction))
            return true;

        foreach (var crew in component.Crew)
        {
            if (TerminatingOrDeleted(crew) || !TryComp<NpcFactionMemberComponent>(crew, out var crewFaction))
                continue;

            if (_npcFaction.IsEntityFriendly((crew, crewFaction), (target, targetFaction)) ||
                _npcFaction.IsEntityFriendly((target, targetFaction), (crew, crewFaction)))
            {
                return false;
            }

            return IsHostileFactions(crewFaction, targetFaction);
        }

        return false;
    }

    private static bool IsHostileFactions(NpcFactionMemberComponent crewFaction, NpcFactionMemberComponent targetFaction)
    {
        var crewFactions = crewFaction.Factions;
        var targetFactions = targetFaction.Factions;
        var crewHostile = crewFaction.HostileFactions;
        var targetHostile = targetFaction.HostileFactions;
        return crewHostile.Overlaps(targetFactions) ||
               targetHostile.Overlaps(crewFactions);
    }

    /// <summary>
    /// Only the crew members that actually see a boarder leave their posts and fight. Everyone else
    /// keeps operating the ship. Once a boarder is gone or hides for long enough, the alerted crew
    /// drops the combat state and can take a station again.
    /// </summary>
    private void HandleIntruderAlert(EntityUid ship, NpcShipComponent component, TimeSpan curTime)
    {
        var hasIntruders = _shipEnemies.Count > 0;
        var hadIntruder = component.Intruder != null;
        component.Intruder = hasIntruders ? _shipEnemies[0] : null;

        if (!hasIntruders)
        {
            if (!hadIntruder)
                return;

            foreach (var crew in component.Crew)
            {
                if (TerminatingOrDeleted(crew) ||
                    EntityManager.IsQueuedForDeletion(crew) ||
                    !TryComp<NpcShipCrewComponent>(crew, out var crewComp) ||
                    crewComp.IntruderAlertUntil == TimeSpan.Zero)
                {
                    continue;
                }

                ClearCrewIntruderAlert(ship, component, crew, crewComp);
            }

            return;
        }

        foreach (var crew in component.Crew)
        {
            if (TerminatingOrDeleted(crew) ||
                EntityManager.IsQueuedForDeletion(crew) ||
                !_mobState.IsAlive(crew) ||
                !TryComp<NpcShipCrewComponent>(crew, out var crewComp))
            {
                continue;
            }

            var seesIntruder = false;
            foreach (var enemy in _shipEnemies)
            {
                if (TerminatingOrDeleted(enemy) ||
                    EntityManager.IsQueuedForDeletion(enemy) ||
                    !_mobState.IsAlive(enemy))
                {
                    continue;
                }

                if (_examine.InRangeUnOccluded(crew, enemy, IntruderVisionRange, null))
                {
                    seesIntruder = true;
                    break;
                }
            }

            var wasAlerted = curTime < crewComp.IntruderAlertUntil;
            if (seesIntruder)
            {
                crewComp.IntruderAlertUntil = curTime + TimeSpan.FromSeconds(IntruderAlertMemorySeconds);
                if (wasAlerted)
                    continue;

                // Only this crew member spotted the boarder: free its station and let its own HTN fight.
                if (crewComp.Station is { } station &&
                    component.StationOperators.TryGetValue(station, out var operatorUid) &&
                    operatorUid == crew)
                {
                    ReleaseStation(ship, component, station, crew, retryLater: false);
                }

                if (TryComp<HTNComponent>(crew, out var htn))
                {
                    if (!htn.Enabled)
                        _htn.SetHTNEnabled((crew, htn), true);

                    _npc.WakeNPC(crew, htn);
                    _htn.Replan(htn);
                }

                continue;
            }

            if (crewComp.IntruderAlertUntil != TimeSpan.Zero && curTime >= crewComp.IntruderAlertUntil)
                ClearCrewIntruderAlert(ship, component, crew, crewComp);
        }
    }

    private void ClearCrewIntruderAlert(
        EntityUid ship,
        NpcShipComponent component,
        EntityUid crew,
        NpcShipCrewComponent crewComp)
    {
        crewComp.IntruderAlertUntil = TimeSpan.Zero;

        if (crewComp.Station is { } station &&
            component.StationOperators.TryGetValue(station, out var operatorUid) &&
            operatorUid == crew)
        {
            ReleaseStation(ship, component, station, crew, retryLater: false, restoreHtn: false);
        }

        if (TryComp<NPCTargetMemoryComponent>(crew, out var memory))
        {
            memory.Target = null;
            memory.LastSeen = TimeSpan.Zero;
            memory.LastKnownCoordinates = null;
        }

        if (TryComp<HTNComponent>(crew, out var htn))
        {
            var blackboard = htn.Blackboard;
            blackboard.Remove<object>("Target");
            blackboard.Remove<object>("TargetCoordinates");
            blackboard.Remove<object>("TargetPathfind");
            blackboard.Remove<object>(NPCBlackboard.PathfindKey);

            if (_mobState.IsAlive(crew))
            {
                _htn.SetHTNEnabled((crew, htn), false);
                _htn.SetHTNEnabled((crew, htn), true);
                _npc.WakeNPC(crew, htn);
            }
        }

        if (HasComp<NPCMeleeCombatComponent>(crew))
            RemComp<NPCMeleeCombatComponent>(crew);
        if (HasComp<NPCRangedCombatComponent>(crew))
            RemComp<NPCRangedCombatComponent>(crew);

        _steering.Unregister(crew);
    }

    /// <summary>
    /// Assigns available crew members to the helm and cannons. A crew member walks to the station, takes it with
    /// a do-after and then operates it. If the operator dies, leaves or is moved away, the station is freed.
    /// </summary>
    private void UpdateStations(
        EntityUid ship,
        NpcShipComponent component,
        ShipGridComponent shipGrid,
        MapGridComponent mapGrid,
        TimeSpan curTime)
    {
        EntityUid target = default;
        var hasTarget = HasValidCannonTarget(ship, component, out target);
        MapGridComponent? targetMapGrid = null;
        if (hasTarget)
            hasTarget = TryComp(target, out targetMapGrid);

        if (component.StationOperators.Count > 0)
        {
            _stationOperatorsCache.Clear();
            foreach (var station in component.StationOperators.Keys)
                _stationOperatorsCache.Add(station);

            foreach (var station in _stationOperatorsCache)
            {
                if (!component.StationOperators.TryGetValue(station, out var crew))
                    continue;

                if (!IsValidStationOperator(ship, station, crew) ||
                    !TryComp<NpcShipCrewComponent>(crew, out var crewComp) ||
                    crewComp.Station != station)
                {
                    ReleaseStation(ship, component, station, crew, retryLater: false);
                    continue;
                }

                var crewXform = Transform(crew);
                var stationXform = Transform(station);
                var sameGrid = crewXform.GridUid == ship && stationXform.GridUid == ship;
                var distance = Vector2.Distance(
                    _transform.GetWorldPosition(crewXform),
                    _transform.GetWorldPosition(stationXform));

                if (crewComp.StationReady)
                {
                    if (!sameGrid || distance > component.StationLeaveRange)
                        ReleaseStation(ship, component, station, crew, retryLater: false);

                    continue;
                }

                if (crewComp.StationDoAfter != null)
                {
                    if (!sameGrid || distance > component.StationLeaveRange)
                        ReleaseStation(ship, component, station, crew, retryLater: true);

                    continue;
                }

                if (!sameGrid)
                {
                    ReleaseStation(ship, component, station, crew, retryLater: true);
                    continue;
                }

                var interactRange = component.StationInteractRange;
                if (crewComp.StationStandOccupied)
                    interactRange += 1f;

                if (distance <= interactRange)
                {
                    _steering.Unregister(crew);
                    StartTakeStationDoAfter(ship, component, station, crew);
                    continue;
                }

                if (TryComp<NPCSteeringComponent>(crew, out var steering))
                {
                    if (steering.Status == SteeringStatus.InRange)
                    {
                        _steering.Unregister(crew);
                        StartTakeStationDoAfter(ship, component, station, crew);
                    }
                    else if (steering.Status == SteeringStatus.NoPath)
                    {
                        ReleaseStation(ship, component, station, crew, retryLater: true);
                    }
                    else if (curTime >= crewComp.StationMoveDeadline)
                    {
                        ReleaseStation(ship, component, station, crew, retryLater: true);
                    }

                    continue;
                }

                if (curTime >= crewComp.StationMoveDeadline)
                {
                    ReleaseStation(ship, component, station, crew, retryLater: true);
                    continue;
                }

                // Steering was removed unexpectedly; resume walking to the saved stand point.
                var resumed = _steering.Register(crew, crewComp.StationStandCoordinates);
                resumed.Range = 0.25f;
            }
        }

        if (shipGrid.Helm is { } helmUid && !TerminatingOrDeleted(helmUid))
        {
            // The helm is critical: do not leave it waiting for a retry cooldown from an earlier failure.
            component.StationRetryAfter.Remove(helmUid);

            var captainWaitingToShoot = false;
            if (component.Captain is { } captain &&
                !TerminatingOrDeleted(captain) &&
                !EntityManager.IsQueuedForDeletion(captain) &&
                _mobState.IsAlive(captain) &&
                TryComp<NpcShipCrewComponent>(captain, out var captainCrew) &&
                curTime >= captainCrew.IntruderAlertUntil)
            {
                if (captainCrew.FireDoAfter != null)
                {
                    // The captain has priority for the helm, but must finish an already prepared shot first.
                    captainWaitingToShoot = true;
                }
                else if (_timing.CurTime >= captainCrew.StationCooldownUntil &&
                         TryComp(captain, out TransformComponent? captainXform) &&
                         captainXform.GridUid == ship)
                {
                    // If another crew member has taken the helm (for example right after an intruder fight),
                    // the captain takes priority and takes the wheel back.
                    if (component.StationOperators.TryGetValue(helmUid, out var currentHelmOperator) &&
                        currentHelmOperator != captain &&
                        IsValidStationOperator(ship, helmUid, currentHelmOperator))
                    {
                        ReleaseStation(ship, component, helmUid, currentHelmOperator, retryLater: false);
                    }

                    // The captain may have been sent to a cannon while the helm was occupied; free him.
                    if (captainCrew.Station is { } captainStation && captainStation != helmUid)
                    {
                        if (!component.StationOperators.TryGetValue(captainStation, out var captainOperator) ||
                            captainOperator == captain)
                        {
                            ReleaseStation(ship, component, captainStation, captain, retryLater: false);
                        }
                    }

                    if (captainCrew.Station == helmUid &&
                        (!component.StationOperators.TryGetValue(helmUid, out var helmOwner) || helmOwner != captain))
                    {
                        ReleaseStation(ship, component, helmUid, captain, retryLater: false);
                    }
                }
            }

            if (!captainWaitingToShoot &&
                !component.StationOperators.ContainsKey(helmUid) &&
                TryGetStationStandCoordinates(ship, component, mapGrid, helmUid, out _, out _))
            {
                if (!TryAssignStation(ship, component, mapGrid, helmUid, curTime, preferredCrew: component.Captain) &&
                    TryPreemptCannonForHelm(ship, component, mapGrid, helmUid, curTime))
                {
                    TryAssignStation(ship, component, mapGrid, helmUid, curTime, preferredCrew: component.Captain);
                }
            }
        }

        UpdateCannonAssignments(
            ship,
            component,
            mapGrid,
            _transform.GetMapId(ship),
            hasTarget ? target : null,
            hasTarget ? targetMapGrid : null,
            curTime);
    }

    /// <summary>
    /// Keeps cannons that can fire manned, and pre-man's the guns that will get a shot first while the
    /// ship turns: the broadside facing the target is preferred, then other broadside guns, then bow/stern.
    /// Operators keep their cannon for a grace period after losing the firing arc so preparation is not interrupted,
    /// but idle operators can be moved to a higher-priority cannon.
    /// </summary>
    private void UpdateCannonAssignments(
        EntityUid ship,
        NpcShipComponent component,
        MapGridComponent mapGrid,
        MapId mapId,
        EntityUid? target,
        MapGridComponent? targetMapGrid,
        TimeSpan curTime)
    {
        _shootableCannons.Clear();
        if (target is { } aimTarget && targetMapGrid != null)
        {
            foreach (var cannonUid in component.Cannons)
            {
                if (TerminatingOrDeleted(cannonUid) ||
                    EntityManager.IsQueuedForDeletion(cannonUid) ||
                    !HasComp<CannonComponent>(cannonUid) ||
                    !TryComp<GunComponent>(cannonUid, out var gun))
                {
                    continue;
                }

                if (!TryGetCannonAim(ship, aimTarget, cannonUid, component, gun, mapId, mapGrid, targetMapGrid, out _))
                    continue;

                component.CannonAimValidUntil[cannonUid] = curTime
                    + TimeSpan.FromSeconds(MathF.Max(0f, component.CannonAimGraceSeconds));
                _shootableCannons.Add(cannonUid);
            }
        }

        var preferredSide = GetPreferredBroadsideSide(ship, component, mapId, mapGrid);
        _cannonPriorityCache.Clear();
        foreach (var cannonUid in component.Cannons)
        {
            if (TerminatingOrDeleted(cannonUid) ||
                EntityManager.IsQueuedForDeletion(cannonUid) ||
                !HasComp<CannonComponent>(cannonUid) ||
                !TryComp<GunComponent>(cannonUid, out _))
            {
                continue;
            }

            var priority = GetCannonAssignmentPriority(
                ship,
                cannonUid,
                preferredSide,
                _shootableCannons.Contains(cannonUid));
            _cannonPriorityCache.Add((cannonUid, priority));
        }

        _cannonPriorityCache.Sort((a, b) => b.Priority.CompareTo(a.Priority));

        foreach (var (cannonUid, priority) in _cannonPriorityCache)
        {
            if (component.StationOperators.ContainsKey(cannonUid))
                continue;

            if (!TryFindAvailableCrew(ship, component, out _, out _) &&
                !TryReleaseCannonForReassignment(
                    ship,
                    component,
                    preferredSide,
                    curTime,
                    priority))
            {
                continue;
            }

            TryAssignStation(ship, component, mapGrid, cannonUid, curTime);
        }
    }

    private bool TryReleaseCannonForReassignment(
        EntityUid ship,
        NpcShipComponent component,
        int preferredSide,
        TimeSpan curTime,
        int forPriority)
    {
        EntityUid bestStation = default;
        EntityUid bestCrew = default;
        var bestPriority = int.MaxValue;

        foreach (var (station, crew) in component.StationOperators)
        {
            if (!HasComp<CannonComponent>(station) ||
                !TryComp<NpcShipCrewComponent>(crew, out var crewComp))
            {
                continue;
            }

            // Never interrupt a shot that is already being prepared.
            if (crewComp.FireDoAfter != null)
                continue;

            // Keep operators that recently had a shot while the ship rotates.
            if (component.CannonAimValidUntil.TryGetValue(station, out var validUntil) &&
                curTime < validUntil)
            {
                continue;
            }


            var priority = GetCannonAssignmentPriority(
                ship,
                station,
                preferredSide,
                _shootableCannons.Contains(station));
            if (priority >= bestPriority)
                continue;

            bestPriority = priority;
            bestStation = station;
            bestCrew = crew;
        }

        if (bestStation == default || bestPriority >= forPriority)
            return false;

        ReleaseStation(ship, component, bestStation, bestCrew, retryLater: false);
        return true;
    }

    private bool HasValidCannonTarget(EntityUid ship, NpcShipComponent component)
    {
        return HasValidCannonTarget(ship, component, out _);
    }

    private bool HasValidCannonTarget(EntityUid ship, NpcShipComponent component, out EntityUid target)
    {
        target = default;
        if (component.Target is not { } current ||
            TerminatingOrDeleted(current) ||
            EntityManager.IsQueuedForDeletion(current))
        {
            return false;
        }

        if (_transform.GetMapId(current) != _transform.GetMapId(ship) ||
            !HasComp<MapGridComponent>(current))
        {
            return false;
        }

        target = current;
        return true;
    }

    private void UpdateCannons(EntityUid ship, NpcShipComponent component, MapGridComponent mapGrid, TimeSpan curTime)
    {
        if (curTime >= component.NextWeaponRefresh)
        {
            component.NextWeaponRefresh = curTime
                + TimeSpan.FromSeconds(MathF.Max(0.5f, component.WeaponRefreshInterval));
            RefreshCannons(ship, component, mapGrid);
        }

        if (!HasValidCannonTarget(ship, component) ||
            component.Target is not { } target ||
            !TryComp<MapGridComponent>(target, out var targetMapGrid))
        {
            return;
        }

        var mapId = _transform.GetMapId(ship);
        var targetVelocity = _physics.GetMapLinearVelocity(target);

        // Smooth the target velocity estimate by the configured leading accuracy, like the space ship targeting.
        var leadingAccuracy = Math.Clamp(component.LeadingAccuracy, 0f, 1f);
        var leadAlpha = 1f - MathF.Pow(1f - leadingAccuracy, SteeringIntervalSeconds);
        component.CurrentLeadingVelocity = Vector2.Lerp(component.CurrentLeadingVelocity, targetVelocity, leadAlpha);

        _cannonCache.Clear();
        _cannonCache.AddRange(component.Cannons);

        foreach (var cannonUid in _cannonCache)
        {
            if (TerminatingOrDeleted(cannonUid) ||
                !TryComp<CannonComponent>(cannonUid, out _) ||
                !TryComp<GunComponent>(cannonUid, out var gun))
            {
                continue;
            }

            if (component.CannonNextShot.TryGetValue(cannonUid, out var nextShot) && curTime < nextShot)
                continue;

            if (!component.StationOperators.TryGetValue(cannonUid, out var operatorUid) ||
                !_mobState.IsAlive(operatorUid) ||
                !TryComp<NpcShipCrewComponent>(operatorUid, out var operatorComp) ||
                operatorComp.Station != cannonUid ||
                !operatorComp.StationReady ||
                operatorComp.FireDoAfter != null)
            {
                continue;
            }

            if (!TryGetCannonAim(ship, target, cannonUid, component, gun, mapId, mapGrid, targetMapGrid, out _))
                continue;

            if (!TryStartCannonFireDoAfter(ship, component, cannonUid, operatorUid))
            {
                component.CannonNextShot[cannonUid] = curTime + TimeSpan.FromSeconds(0.5f);
            }
        }
    }

    private bool TryGetCannonAim(
        EntityUid ship,
        EntityUid target,
        EntityUid cannon,
        NpcShipComponent component,
        GunComponent gun,
        MapId mapId,
        MapGridComponent shipMapGrid,
        MapGridComponent targetMapGrid,
        out Vector2 aimPoint)
    {
        aimPoint = default;

        var shipPos = GetGridCenter(ship, shipMapGrid);
        var targetPos = GetNearestPointOnGrid(target, targetMapGrid,
            _transform.GetWorldPosition(cannon));
        var shipVelocity = _physics.GetMapLinearVelocity(ship);
        var shipAngularVelocity = TryComp<PhysicsComponent>(ship, out var shipBody)
            ? shipBody.AngularVelocity
            : 0f;

        var cannonPos = _transform.GetWorldPosition(cannon);
        var muzzleDirection = _transform.GetWorldRotation(cannon).RotateVec(gun.DefaultDirection);
        if (muzzleDirection.LengthSquared() < 0.0001f)
            return false;

        muzzleDirection = Vector2.Normalize(muzzleDirection);

        var projectileSpeed = gun.ProjectileSpeedModified > 0.01f
            ? gun.ProjectileSpeedModified
            : component.ProjectileSpeed;
        if (!float.IsFinite(projectileSpeed) || projectileSpeed <= 0.01f)
            return false;

        // The projectile inherits the ship's velocity and the cannon's velocity from the ship's rotation.
        var cannonOffset = cannonPos - shipPos;
        var gunAngularVelocity = new Vector2(-cannonOffset.Y, cannonOffset.X) * shipAngularVelocity;
        var leadVelocity = component.CurrentLeadingVelocity - shipVelocity - gunAngularVelocity;

        var toTarget = targetPos - cannonPos;
        var distance = toTarget.Length();
        if (distance < 0.5f || distance > component.FireRange)
            return false;

        var toTargetDir = toTarget / distance;
        var along = Vector2.Dot(leadVelocity, toTargetDir);
        var tangential = leadVelocity - toTargetDir * along;
        var tangentialSq = tangential.LengthSquared();
        if (tangentialSq >= projectileSpeed * projectileSpeed)
            return false;

        var forwardSpeed = MathF.Sqrt(projectileSpeed * projectileSpeed - tangentialSq);
        if (along > forwardSpeed)
            return false;

        var approachSpeed = forwardSpeed - along;
        if (approachSpeed <= 0.01f)
            return false;

        var hitTime = distance / approachSpeed;
        if (!float.IsFinite(hitTime) || hitTime > MathF.Max(0f, component.ProjectileLifetime))
            return false;

        var predicted = targetPos + leadVelocity * hitTime;
        var aim = predicted - cannonPos;
        if (aim.LengthSquared() < 0.25f)
            return false;

        var cosCone = MathF.Cos(component.FireConeDegrees * (MathF.PI / 180f));
        if (Vector2.Dot(muzzleDirection, Vector2.Normalize(aim)) < cosCone)
            return false;

        if (!HasLineOfFire(ship, target, mapId, cannonPos, predicted))
            return false;

        aimPoint = predicted;
        return true;
    }

    private bool TryPreemptCannonForHelm(
        EntityUid ship,
        NpcShipComponent component,
        MapGridComponent mapGrid,
        EntityUid helm,
        TimeSpan curTime)
    {
        if (!IsValidStation(ship, helm))
            return false;

        // Only pull a cannon operator if there is nobody else available for the helm.
        if (TryFindAvailableCrew(ship, component, out _, out _))
            return false;

        var mapId = _transform.GetMapId(ship);
        var preferredSide = GetPreferredBroadsideSide(ship, component, mapId, mapGrid);
        EntityUid bestStation = default;
        EntityUid bestCrew = default;
        var bestPriority = int.MaxValue;

        foreach (var (station, crew) in component.StationOperators)
        {
            if (station == helm ||
                !HasComp<CannonComponent>(station) ||
                !_mobState.IsAlive(crew) ||
                !TryComp<NpcShipCrewComponent>(crew, out var crewComp) ||
                crewComp.FireDoAfter != null ||
                _timing.CurTime < crewComp.IntruderAlertUntil)
            {
                continue;
            }

            var priority = GetCannonAssignmentPriority(ship, station, preferredSide, shootable: false);
            if (priority >= bestPriority)
                continue;

            bestPriority = priority;
            bestStation = station;
            bestCrew = crew;
        }

        if (bestStation == default)
            return false;

        ReleaseStation(ship, component, bestStation, bestCrew, retryLater: false);
        return true;
    }

    /// <summary>
    /// Builds a desired ground velocity direction that matches a moving target's current velocity as
    /// much as possible while still moving at full speed along <paramref name="relativeDirection"/>.
    /// </summary>
    private static Vector2 ResolveInterceptDirection(
        Vector2 targetVelocity,
        Vector2 relativeDirection,
        float maxSpeed)
    {
        if (relativeDirection.LengthSquared() < 0.0001f)
            return targetVelocity.LengthSquared() > 0.0001f ? targetVelocity : Vector2.UnitY;

        relativeDirection = Vector2.Normalize(relativeDirection);
        var targetSpeedSq = targetVelocity.LengthSquared();
        var maxSpeedSq = maxSpeed * maxSpeed;
        if (targetSpeedSq >= maxSpeedSq - 0.0001f)
            return relativeDirection;

        var dot = Vector2.Dot(targetVelocity, relativeDirection);
        var relativeSpeed = -dot + MathF.Sqrt(MathF.Max(0f, dot * dot + maxSpeedSq - targetSpeedSq));
        var desired = targetVelocity + relativeDirection * MathF.Max(0.1f, relativeSpeed);
        return desired.LengthSquared() > 0.0001f ? desired : relativeDirection;
    }

    /// <summary>
    /// Whether at least one forward-facing cannon has already fired, or the ship has no usable bow guns.
    /// </summary>
    private bool HasFiredBowCannon(EntityUid ship, NpcShipComponent component)
    {
        var hasBowCannon = false;
        foreach (var cannonUid in component.Cannons)
        {
            if (TerminatingOrDeleted(cannonUid) ||
                EntityManager.IsQueuedForDeletion(cannonUid) ||
                !HasComp<GunComponent>(cannonUid) ||
                GetBroadsideCannonSide(ship, cannonUid) != 0)
            {
                continue;
            }

            hasBowCannon = true;
            if (component.CannonNextShot.ContainsKey(cannonUid))
                return true;
        }

        return !hasBowCannon;
    }

    /// <summary>
    /// -1 = port/left broadside, +1 = starboard/right broadside, 0 = not a side-mounted gun.
    /// </summary>
    private int GetBroadsideCannonSide(EntityUid ship, EntityUid cannon)
    {
        if (!TryComp<GunComponent>(cannon, out var gun))
            return 0;

        var muzzle = _transform.GetWorldRotation(cannon).RotateVec(gun.DefaultDirection);
        var shipForward = _transform.GetWorldRotation(ship).RotateVec(Vector2.UnitY);
        var shipRight = _transform.GetWorldRotation(ship).RotateVec(Vector2.UnitX);
        if (muzzle.LengthSquared() < 0.0001f ||
            shipForward.LengthSquared() < 0.0001f ||
            shipRight.LengthSquared() < 0.0001f)
        {
            return 0;
        }

        var muzzleDir = Vector2.Normalize(muzzle);
        if (MathF.Abs(Vector2.Dot(muzzleDir, Vector2.Normalize(shipForward))) >= 0.5f)
            return 0;

        var sideDot = Vector2.Dot(muzzleDir, Vector2.Normalize(shipRight));
        if (MathF.Abs(sideDot) < 0.1f)
            return 0;

        return sideDot > 0f ? 1 : -1;
    }

    /// <summary>
    /// Broadside currently facing (or about to face) the target after the ship turns into its orbit.
    /// </summary>
    private int GetPreferredBroadsideSide(
        EntityUid ship,
        NpcShipComponent component,
        MapId mapId,
        MapGridComponent mapGrid)
    {
        if (component.Target is not { } target ||
            TerminatingOrDeleted(target) ||
            !TryComp<MapGridComponent>(target, out var targetMapGrid) ||
            _transform.GetMapId(target) != mapId)
        {
            return 0;
        }

        if (component.Orbiting)
        {
            var orbitSide = component.OrbitSign > 0f ? -1 : 1;
            component.PreferredBroadsideSide = orbitSide;
            return orbitSide;
        }

        var shipPos = GetGridCenter(ship, mapGrid);
        var targetPos = GetGridCenter(target, targetMapGrid);
        var toTarget = targetPos - shipPos;
        if (toTarget.LengthSquared() < 0.0001f)
            return component.PreferredBroadsideSide;

        var direction = Vector2.Normalize(toTarget);
        var fromTarget = -direction;
        var tangentCcw = new Vector2(-fromTarget.Y, fromTarget.X);
        var currentForward = _transform.GetWorldRotation(ship).RotateVec(Vector2.UnitY);
        var expectedOrbitSign = Vector2.Dot(tangentCcw, currentForward) < 0f ? -1f : 1f;
        var candidate = expectedOrbitSign > 0f ? -1 : 1;
        var current = component.PreferredBroadsideSide;
        if (current == 0 || current == candidate)
        {
            component.PreferredBroadsideSide = candidate;
            return candidate;
        }

        // Keep the previously chosen side through small bearing noise while approaching head-on.
        var shipRight = _transform.GetWorldRotation(ship).RotateVec(Vector2.UnitX);
        if (shipRight.LengthSquared() > 0.0001f)
        {
            var sideDot = Vector2.Dot(direction, Vector2.Normalize(shipRight));
            if (MathF.Abs(sideDot) > 0.25f && MathF.Sign(sideDot) == candidate)
                component.PreferredBroadsideSide = candidate;
        }

        return component.PreferredBroadsideSide != 0 ? component.PreferredBroadsideSide : candidate;
    }

    private int GetCannonAssignmentPriority(
        EntityUid ship,
        EntityUid cannon,
        int preferredSide,
        bool shootable)
    {
        var side = GetBroadsideCannonSide(ship, cannon);
        if (side == 0)
        {
            // Shootable bow/stern guns are high priority; non-shootable ones are still pre-manned
            // ahead of broadside guns that are not expected to fire soon.
            return shootable ? 7 : 5;
        }

        if (preferredSide != 0 && side == preferredSide)
            return shootable ? 9 : 4;

        return shootable ? 8 : 3;
    }

    private bool IsValidStationOperator(EntityUid ship, EntityUid station, EntityUid crew)
    {
        if (TerminatingOrDeleted(crew) ||
            EntityManager.IsQueuedForDeletion(crew) ||
            !_mobState.IsAlive(crew) ||
            !TryComp<NpcShipCrewComponent>(crew, out var crewComp) ||
            crewComp.Station != station ||
            _timing.CurTime < crewComp.IntruderAlertUntil)
        {
            return false;
        }

        if (!TryComp(crew, out TransformComponent? crewXform) || crewXform.GridUid != ship)
            return false;

        return IsValidStation(ship, station);
    }

    private bool IsValidStation(EntityUid ship, EntityUid station)
    {
        if (TerminatingOrDeleted(station) || EntityManager.IsQueuedForDeletion(station))
            return false;

        var stationXform = Transform(station);
        if (stationXform.GridUid != ship)
            return false;

        return TryComp<HelmComponent>(station, out _) || HasComp<CannonComponent>(station);
    }

    private bool TryAssignStation(
        EntityUid ship,
        NpcShipComponent component,
        MapGridComponent mapGrid,
        EntityUid station,
        TimeSpan curTime,
        EntityUid? preferredCrew = null)
    {
        if (component.StationOperators.ContainsKey(station))
            return false;

        if (component.StationRetryAfter.TryGetValue(station, out var retryUntil))
        {
            if (curTime < retryUntil)
                return false;

            component.StationRetryAfter.Remove(station);
        }

        if (!IsValidStation(ship, station))
            return false;

        if (!TryFindAvailableCrew(ship, component, out var crew, out var crewXform, preferredCrew))
            return false;

        if (!TryGetStationStandCoordinates(
                ship, component, mapGrid, station, out var standCoordinates, out var standOccupied))
        {
            component.StationRetryAfter[station] = curTime
                + TimeSpan.FromSeconds(MathF.Max(0.2f, component.StationRetrySeconds));
            return false;
        }

        if (!TryComp<NpcShipCrewComponent>(crew, out var crewComp))
            return false;

        crewComp.Station = station;
        crewComp.StationReady = false;
        crewComp.StationDoAfter = null;
        crewComp.FireDoAfter = null;
        crewComp.StationCooldownUntil = TimeSpan.Zero;
        crewComp.StationStandCoordinates = standCoordinates;
        crewComp.StationStandOccupied = standOccupied;
        crewComp.StationMoveDeadline = curTime
            + TimeSpan.FromSeconds(MathF.Max(1f, component.StationMoveTimeoutSeconds));

        component.StationOperators[station] = crew;

        if (TryComp<HTNComponent>(crew, out var htn))
        {
            _htn.SetHTNEnabled((crew, htn), false);
            _npc.WakeNPC(crew, htn);
        }

        _steering.Unregister(crew);

        var distance = Vector2.Distance(
            _transform.GetWorldPosition(crewXform),
            _transform.GetWorldPosition(station));

        var interactRange = component.StationInteractRange;
        if (standOccupied)
            interactRange += 1f;

        if (distance <= interactRange)
        {
            StartTakeStationDoAfter(ship, component, station, crew);
        }
        else
        {
            var steering = _steering.Register(crew, standCoordinates);
            steering.Range = 0.25f;
        }

        return true;
    }

    private bool TryFindAvailableCrew(
        EntityUid ship,
        NpcShipComponent component,
        out EntityUid crew,
        out TransformComponent crewXform,
        EntityUid? preferredCrew = null)
    {
        crew = default;
        crewXform = default!;

        if (preferredCrew is { } preferred &&
            TryGetAvailableCrewMember(ship, preferred, out crew, out crewXform))
        {
            return true;
        }

        foreach (var candidate in component.Crew)
        {
            if (TryGetAvailableCrewMember(ship, candidate, out crew, out crewXform))
                return true;
        }

        crew = default;
        crewXform = default!;
        return false;
    }

    private bool TryGetAvailableCrewMember(
        EntityUid ship,
        EntityUid candidate,
        out EntityUid crew,
        out TransformComponent crewXform)
    {
        crew = default;
        crewXform = default!;

        if (TerminatingOrDeleted(candidate) ||
            EntityManager.IsQueuedForDeletion(candidate) ||
            !_mobState.IsAlive(candidate) ||
            !TryComp<NpcShipCrewComponent>(candidate, out var crewComp) ||
            crewComp.Station != null ||
            _timing.CurTime < crewComp.IntruderAlertUntil ||
            _timing.CurTime < crewComp.StationCooldownUntil)
        {
            return false;
        }

        if (!TryComp(candidate, out TransformComponent? candidateXform) ||
            candidateXform.GridUid != ship)
        {
            return false;
        }

        crew = candidate;
        crewXform = candidateXform;
        return true;
    }

    private bool TryGetStationStandCoordinates(
        EntityUid ship,
        NpcShipComponent component,
        MapGridComponent mapGrid,
        EntityUid station,
        out EntityCoordinates coordinates,
        out bool standOccupied)
    {
        coordinates = default;
        standOccupied = false;

        if (TerminatingOrDeleted(station))
            return false;

        var stationXform = Transform(station);
        if (stationXform.GridUid != ship)
            return false;

        var stationWorld = _transform.GetWorldPosition(stationXform);
        var stationTile = _map.WorldToTile(ship, mapGrid, stationWorld);
        EntityCoordinates? bestCardinalCoordinates = null;
        var bestCardinalScore = -1;
        EntityCoordinates? bestDiagonalCoordinates = null;
        var bestDiagonalScore = -1;
        EntityCoordinates? occupiedFallback = null;
        var fallbackScore = -1;

        foreach (var offset in StationStandOffsets)
        {
            var tile = stationTile + offset;
            if (!_map.TryGetTileRef(ship, mapGrid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                continue;

            // Query the grid-local broadphase: world-space tile bounds are unreliable when the
            // ship grid is rotated, which can make every stand tile look blocked.
            _stationTileContents.Clear();
            var tileCenter = _map.GridTileToLocal(ship, mapGrid, tile).Position;
            var halfTile = mapGrid.TileSize * 0.45f;
            var tileBounds = new Box2(
                tileCenter - new Vector2(halfTile, halfTile),
                tileCenter + new Vector2(halfTile, halfTile));
            _lookup.GetLocalEntitiesIntersecting(ship, tileBounds, _stationTileContents, LookupFlags.Uncontained);

            var blocked = false;
            var occupiedByMob = false;
            foreach (var ent in _stationTileContents)
            {
                if (ent == station || HasComp<ShipHullProjectileColliderComponent>(ent))
                    continue;

                if (HasComp<MobStateComponent>(ent) || HasComp<BodyComponent>(ent))
                {
                    occupiedByMob = true;
                    continue;
                }

                if (TryComp<PhysicsComponent>(ent, out var body) &&
                    (body.BodyType == BodyType.Static || body.BodyType == BodyType.Kinematic))
                {
                    blocked = true;
                    break;
                }
            }

            if (blocked)
                continue;

            if (IsStationStandReserved(ship, component, mapGrid, station, tile))
                occupiedByMob = true;

            var candidate = _map.GridTileToLocal(ship, mapGrid, tile);
            var score = CountFloorNeighbors(ship, mapGrid, tile);
            if (occupiedByMob)
            {
                if (score > fallbackScore)
                {
                    fallbackScore = score;
                    occupiedFallback = candidate;
                }

                continue;
            }

            // Prefer tiles surrounded by other deck tiles so gunners do not stand on the outermost
            // hull edge next to open water. Cardinal neighbors are preferred over diagonals so the
            // gunner stands a full tile (or less) from the cannon instead of a diagonal step away.
            if (offset.X == 0 || offset.Y == 0)
            {
                if (score > bestCardinalScore)
                {
                    bestCardinalScore = score;
                    bestCardinalCoordinates = candidate;
                }
            }
            else if (score > bestDiagonalScore)
            {
                bestDiagonalScore = score;
                bestDiagonalCoordinates = candidate;
            }
        }

        if (bestCardinalCoordinates is { } cardinal)
        {
            coordinates = cardinal;
            return true;
        }

        if (bestDiagonalCoordinates is { } diagonal)
        {
            coordinates = diagonal;
            return true;
        }

        if (occupiedFallback is { } fallback)
        {
            coordinates = fallback;
            standOccupied = true;
            return true;
        }

        return false;
    }

    private int CountFloorNeighbors(EntityUid ship, MapGridComponent mapGrid, Vector2i tile)
    {
        var count = 0;
        foreach (var offset in CardinalTileOffsets)
        {
            if (_map.TryGetTileRef(ship, mapGrid, tile + offset, out var neighbor) &&
                !neighbor.Tile.IsEmpty)
            {
                count++;
            }
        }

        return count;
    }

    private bool IsStationStandReserved(
        EntityUid ship,
        NpcShipComponent component,
        MapGridComponent mapGrid,
        EntityUid station,
        Vector2i tile)
    {
        foreach (var (otherStation, otherCrew) in component.StationOperators)
        {
            if (otherStation == station ||
                TerminatingOrDeleted(otherCrew) ||
                !TryComp<NpcShipCrewComponent>(otherCrew, out var otherCrewComp))
            {
                continue;
            }

            var stand = otherCrewComp.StationStandCoordinates;
            if (stand.EntityId != ship)
                continue;

            var standWorld = _transform.ToMapCoordinates(stand).Position;
            if (_map.WorldToTile(ship, mapGrid, standWorld) == tile)
                return true;
        }

        return false;
    }

    private void StartTakeStationDoAfter(EntityUid ship, NpcShipComponent component, EntityUid station, EntityUid crew)
    {
        if (!TryComp<NpcShipCrewComponent>(crew, out var crewComp) || crewComp.Station != station)
            return;

        var args = new DoAfterArgs(
            EntityManager,
            crew,
            MathF.Max(0.1f, component.StationManSeconds),
            new NpcShipTakeStationDoAfterEvent(),
            ship,
            target: station)
        {
            BreakOnMove = false,
            BreakOnDamage = false,
            RequireCanInteract = false,
            DistanceThreshold = null,
            NeedHand = false,
            BlockDuplicate = true,
            CancelDuplicate = true,
        };

        if (!_doAfter.TryStartDoAfter(args, out var id))
        {
            ReleaseStation(ship, component, station, crew, retryLater: true);
            return;
        }

        crewComp.StationDoAfter = id;
    }

    private bool IsStationReady(NpcShipComponent component, EntityUid station)
    {
        if (!component.StationOperators.TryGetValue(station, out var crewUid))
            return false;

        return !TerminatingOrDeleted(crewUid) &&
               !EntityManager.IsQueuedForDeletion(crewUid) &&
               _mobState.IsAlive(crewUid) &&
               TryComp<NpcShipCrewComponent>(crewUid, out var crewComp) &&
               crewComp.Station == station &&
               crewComp.StationReady;
    }

    private bool TryStartCannonFireDoAfter(
        EntityUid ship,
        NpcShipComponent component,
        EntityUid cannon,
        EntityUid crew)
    {
        if (!TryComp<NpcShipCrewComponent>(crew, out var crewComp) ||
            crewComp.Station != cannon ||
            !crewComp.StationReady ||
            crewComp.FireDoAfter != null)
        {
            return false;
        }

        var args = new DoAfterArgs(
            EntityManager,
            crew,
            MathF.Max(0.1f, component.CannonFireDoAfterSeconds),
            new NpcShipCannonFireDoAfterEvent(),
            ship,
            target: cannon)
        {
            BreakOnMove = false,
            BreakOnDamage = false,
            RequireCanInteract = false,
            DistanceThreshold = null,
            NeedHand = false,
            BlockDuplicate = true,
            CancelDuplicate = true,
        };

        if (!_doAfter.TryStartDoAfter(args, out var id))
            return false;

        crewComp.FireDoAfter = id;
        return true;
    }

    private void OnTakeStationDoAfter(EntityUid ship, NpcShipComponent component, NpcShipTakeStationDoAfterEvent args)
    {
        if (!TryComp<NpcShipCrewComponent>(args.User, out var crewComp) ||
            crewComp.StationDoAfter != args.DoAfter.Id)
        {
            return;
        }

        crewComp.StationDoAfter = null;

        if (args.Cancelled ||
            component.Disabled ||
            args.Target is not { } station ||
            crewComp.Station != station ||
            !IsValidStation(ship, station))
        {
            if (crewComp.Station is { } assignedStation)
                ReleaseStation(ship, component, assignedStation, args.User, retryLater: false);

            args.Handled = true;
            return;
        }

        crewComp.StationReady = true;
        args.Handled = true;
    }

    private void OnCannonFireDoAfter(EntityUid ship, NpcShipComponent component, NpcShipCannonFireDoAfterEvent args)
    {
        if (!TryComp<NpcShipCrewComponent>(args.User, out var crewComp) ||
            crewComp.FireDoAfter != args.DoAfter.Id)
        {
            return;
        }

        crewComp.FireDoAfter = null;

        if (args.Cancelled ||
            component.Disabled ||
            args.Target is not { } cannon ||
            crewComp.Station != cannon ||
            !crewComp.StationReady ||
            !_mobState.IsAlive(args.User) ||
            !TryComp<CannonComponent>(cannon, out _) ||
            !HasValidCannonTarget(ship, component, out var target) ||
            !TryComp<MapGridComponent>(ship, out var shipMapGrid) ||
            !TryComp<MapGridComponent>(target, out var targetMapGrid) ||
            !TryComp<GunComponent>(cannon, out var gun) ||
            !TryGetCannonAim(
                ship,
                target,
                cannon,
                component,
                gun,
                _transform.GetMapId(ship),
                shipMapGrid,
                targetMapGrid,
                out _))
        {
            // The target moved out of the firing arc while the operator was preparing the shot.
            // Do not start the reload cooldown; the gun will try again once it bears on the target.
            args.Handled = true;
            return;
        }

        if (!_cannonSystem.TryNpcFire(cannon, component.AmmoPrototype))
        {
            args.Handled = true;
            return;
        }

        var cooldown = MathF.Max(0.5f, component.FireCooldown) * _random.NextFloat(0.8f, 1.2f);
        component.CannonNextShot[cannon] = _timing.CurTime + TimeSpan.FromSeconds(cooldown);
        args.Handled = true;
    }

    private void ReleaseStation(
        EntityUid ship,
        NpcShipComponent component,
        EntityUid station,
        EntityUid crew,
        bool retryLater,
        bool restoreHtn = true)
    {
        component.StationOperators.Remove(station);
        if (retryLater)
        {
            var retryDelay = TimeSpan.FromSeconds(MathF.Max(0.2f, component.StationRetrySeconds));
            component.StationRetryAfter[station] = _timing.CurTime + retryDelay;
        }
        else
        {
            component.StationRetryAfter.Remove(station);
        }

        if (TryComp<NpcShipCrewComponent>(crew, out var crewComp))
        {
            crewComp.StationCooldownUntil = retryLater
                ? _timing.CurTime + TimeSpan.FromSeconds(MathF.Max(1f, component.StationRetrySeconds))
                : TimeSpan.Zero;
            var stationDoAfter = crewComp.StationDoAfter;
            var fireDoAfter = crewComp.FireDoAfter;
            crewComp.Station = null;
            crewComp.StationReady = false;
            crewComp.StationDoAfter = null;
            crewComp.FireDoAfter = null;
            crewComp.StationStandCoordinates = default;
            crewComp.StationStandOccupied = false;

            if (stationDoAfter != null)
                _doAfter.Cancel(stationDoAfter);
            if (fireDoAfter != null)
                _doAfter.Cancel(fireDoAfter);
        }

        _steering.Unregister(crew);

        // A crew member waiting to retry a station must stay put; HTN would send it wandering off the station,
        // and then the ship would walk it back again.
        if (restoreHtn &&
            !retryLater &&
            !TerminatingOrDeleted(crew) &&
            !EntityManager.IsQueuedForDeletion(crew) &&
            _mobState.IsAlive(crew) &&
            TryComp<HTNComponent>(crew, out var htn))
        {
            _htn.SetHTNEnabled((crew, htn), true);
            _npc.WakeNPC(crew, htn);
        }
    }

    private void ReleaseAllStations(EntityUid ship, NpcShipComponent component)
    {
        _stationOperatorsCache.Clear();
        foreach (var station in component.StationOperators.Keys)
            _stationOperatorsCache.Add(station);

        foreach (var station in _stationOperatorsCache)
        {
            if (component.StationOperators.TryGetValue(station, out var crew))
                ReleaseStation(ship, component, station, crew, retryLater: false);
        }

        component.StationOperators.Clear();
        component.StationRetryAfter.Clear();
    }

    private bool IsHelmBroken(ShipGridComponent shipGrid)
    {
        if (shipGrid.Helm is not { } helmUid)
            return true;

        return TerminatingOrDeleted(helmUid) ||
               EntityManager.IsQueuedForDeletion(helmUid) ||
               !TryComp<HelmComponent>(helmUid, out _);
    }

    /// <summary>
    /// The helm was destroyed: disable the ship AI, drop anchor immediately and start flooding/damage breakdown.
    /// The crew is kept alive and continues to be checked against leaving the ship.
    /// </summary>
    private void HandleBrokenHelm(EntityUid ship, NpcShipComponent component, ShipGridComponent shipGrid)
    {
        ReleaseAllStations(ship, component);
        RemoveTargetFog(component);
        component.Disabled = true;
        component.Target = null;
        component.Orbiting = false;
        component.Recovering = false;
        component.SailsForward = true;

        RestoreHelmBoost(ship, component);
        LowerAllAnchors(ship, shipGrid);

        var breakdown = EnsureComp<NpcShipBreakdownComponent>(ship);
        breakdown.IntervalSeconds = component.BreakdownIntervalSeconds;
        breakdown.TilesPerTick = component.BreakdownTilesPerTick;
        breakdown.FloodPerDamagedTile = component.BreakdownFloodPerDamagedTile;
    }

    private void LowerAllAnchors(EntityUid ship, ShipGridComponent shipGrid)
    {
        foreach (var anchorUid in shipGrid.Anchors)
        {
            if (!TerminatingOrDeleted(anchorUid))
                _anchor.TryLowerAnchor(anchorUid);
        }

        if (shipGrid.Anchors.Count > 0)
            return;

        var query = EntityQueryEnumerator<MedievalAnchorComponent, TransformComponent>();
        while (query.MoveNext(out var anchorUid, out var anchor, out var xform))
        {
            if (xform.GridUid == ship)
                _anchor.TryLowerAnchor(anchorUid, anchor);
        }
    }

    /// <summary>
    /// Once every crew member is dead the helm breaks and the ship starts to break down and sink.
    /// </summary>
    private bool TryCapture(EntityUid ship, NpcShipComponent component, ShipGridComponent shipGrid)
    {
        if (component.Crew.Count == 0)
            return false;

        foreach (var crew in component.Crew)
        {
            if (!TerminatingOrDeleted(crew) &&
                !EntityManager.IsQueuedForDeletion(crew) &&
                _mobState.IsAlive(crew))
            {
                return false;
            }
        }

        if (shipGrid.Helm is { } helm)
        {
            if (!TerminatingOrDeleted(helm) && TryComp<HelmComponent>(helm, out var helmComp))
                helmComp.HelmRotation = 0f;
            if (!TerminatingOrDeleted(helm))
                QueueDel(helm);
        }

        var breakdown = EnsureComp<NpcShipBreakdownComponent>(ship);
        breakdown.IntervalSeconds = component.BreakdownIntervalSeconds;
        breakdown.TilesPerTick = component.BreakdownTilesPerTick;
        breakdown.FloodPerDamagedTile = component.BreakdownFloodPerDamagedTile;

        RemCompDeferred<NpcShipComponent>(ship);

        return true;
    }

    private void SetSailsFolded(ShipGridComponent shipGrid, bool folded)
    {
        foreach (var sailUid in shipGrid.Sails)
        {
            if (TerminatingOrDeleted(sailUid) || !TryComp<SailComponent>(sailUid, out var sail))
                continue;

            if (sail.Folded == folded)
                continue;

            sail.Folded = folded;
            Dirty(sailUid, sail);
            _appearance.SetData(sailUid, SailVisuals.Folded, folded);
        }
    }

    private void TrimSails(ShipGridComponent shipGrid, Angle windAngle)
    {
        foreach (var sailUid in shipGrid.Sails)
        {
            if (TerminatingOrDeleted(sailUid) || !TryComp<SailComponent>(sailUid, out var sail))
                continue;

            if (sail.Folded)
            {
                sail.Folded = false;
                Dirty(sailUid, sail);
                _appearance.SetData(sailUid, SailVisuals.Folded, false);
            }

            var currentRotation = _transform.GetWorldRotation(sailUid);
            var difference = MathF.Abs((float) Angle.ShortestDistance(currentRotation, windAngle).Degrees);
            if (difference > 20f)
                _transform.SetWorldRotation(sailUid, windAngle);
        }
    }

    private void UpdateTarget(EntityUid ship, NpcShipComponent component, MapGridComponent mapGrid)
    {
        var mapId = _transform.GetMapId(ship);
        var shipPos = GetGridCenter(ship, mapGrid);
        var currentDistance = float.PositiveInfinity;

        if (component.Target is { } current)
        {
            if (TerminatingOrDeleted(current) ||
                _transform.GetMapId(current) != mapId ||
                !HasComp<ShipGridComponent>(current))
            {
                component.Target = null;
            }
            else if (!TryComp<MapGridComponent>(current, out var currentMapGrid))
            {
                component.Target = null;
            }
            else
            {
                var targetPos = GetGridCenter(current, currentMapGrid);
                currentDistance = Vector2.Distance(targetPos, shipPos);
                if (currentDistance > component.LeashRange)
                    component.Target = null;
            }
        }

        var searchRange = component.Target != null
            ? MathF.Max(component.AggroRange, currentDistance)
            : component.AggroRange;
        var nearest = FindNearestTargetShip(ship, component, mapId, shipPos, searchRange);
        if (nearest is not { } candidate)
            return;

        if (component.Target == candidate)
            return;

        if (component.Target != null &&
            TryComp<MapGridComponent>(candidate, out var candidateGrid))
        {
            var candidateDistance = Vector2.Distance(GetGridCenter(candidate, candidateGrid), shipPos);
            if (candidateDistance >= currentDistance)
                return;
        }

        // Switch to the closest target immediately when another ship gets closer.
        component.Target = candidate;
        component.Orbiting = false;
        component.PreferredBroadsideSide = 0;
    }

    private void ProtectPirateSteeringOars(EntityUid ship)
    {
        var query = EntityQueryEnumerator<SteeringOarComponent, TransformComponent>();
        while (query.MoveNext(out var oarUid, out _, out var xform))
        {
            if (xform.GridUid == ship && !HasComp<GodmodeComponent>(oarUid))
                _godmode.EnableGodmode(oarUid);
        }
    }

    /// <summary>
    /// Finds the closest grid that has an entity marked with <see cref="NpcShipTargetComponent"/> nearby.
    /// </summary>
    private EntityUid? FindNearestTargetShip(
        EntityUid ship,
        NpcShipComponent component,
        MapId mapId,
        Vector2 position,
        float range)
    {
        EntityUid? best = null;
        var bestDistance = range * range;

        foreach (var (targetEnt, _) in _lookup.GetEntitiesInRange<NpcShipTargetComponent>(
                     new MapCoordinates(position, mapId),
                     range))
        {
            if (TerminatingOrDeleted(targetEnt))
                continue;

            var xform = Transform(targetEnt);
            if (xform.MapID != mapId || xform.GridUid is not { } grid)
                continue;

            if (grid == ship ||
                (!component.TargetNpcShips && HasComp<NpcShipComponent>(grid)) ||
                HasComp<IslandComponent>(grid) ||
                !HasComp<ShipGridComponent>(grid) ||
                !TryComp<MapGridComponent>(grid, out var gridComp))
            {
                continue;
            }

            var gridPos = GetGridCenter(grid, gridComp);
            var distance = Vector2.DistanceSquared(gridPos, position);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = grid;
        }

        return best;
    }

    private void SteerShip(
        EntityUid ship,
        NpcShipComponent component,
        ShipGridComponent shipGrid,
        MapGridComponent mapGrid,
        TimeSpan curTime,
        bool windEnabled,
        Angle windAngle)
    {
        if (shipGrid.Helm is not { } helmUid ||
            TerminatingOrDeleted(helmUid) ||
            !TryComp<HelmComponent>(helmUid, out var helm))
        {
            return;
        }

        if (!IsStationReady(component, helmUid))
        {
            helm.HelmRotation = 0f;
            if (windEnabled)
            {
                // Before the first helmsman reaches the wheel, keep the sails driving the ship forward
                // instead of leaving it stranded at spawn. Once the helm has been manned normally,
                // an empty wheel stops the ship as before.
                var sailAngle = component.HelmEverReady
                    ? windAngle + Angle.FromDegrees(90f)
                    : windAngle;
                TrimSails(shipGrid, sailAngle);
            }

            return;
        }

        component.HelmEverReady = true;

        var mapId = _transform.GetMapId(ship);
        var shipPos = GetGridCenter(ship, mapGrid);

        var currentForward = _transform.GetWorldRotation(ship).RotateVec(Vector2.UnitY);
        if (currentForward.LengthSquared() < 0.0001f)
            currentForward = Vector2.UnitY;

        // Helm impulses are applied periodically. Keep the body awake and reset its sleep timer so the
        // resulting angular velocity accumulates even when the ship is slow or turning in place.
        if (TryComp<PhysicsComponent>(ship, out var shipPhysics) &&
            _physics.WakeBody(ship, body: shipPhysics))
        {
            _physics.SetSleepTime(shipPhysics, 0f);
        }

        if (!component.Recovering &&
            TryFindTouchingObstacle(
                ship, mapId, shipPos, mapGrid, out var touchingObstacle))
        {
            BeginRecovery(ship, component, shipGrid, mapId, shipPos, mapGrid, currentForward, touchingObstacle, curTime);
        }

        if (!component.Recovering)
            UpdateStuckState(ship, component, shipGrid, mapId, shipPos, mapGrid, currentForward, curTime);

        var desiredForward = currentForward;

        if (component.Recovering)
        {
            var escapeDirection = component.RecoveryHeading;
            desiredForward = escapeDirection;
            var forwardDot = Vector2.Dot(currentForward, escapeDirection);
            var useReverse = component.RecoveryReverse
                ? forwardDot < 0.1f
                : forwardDot < -0.1f;
            component.RecoveryReverse = useReverse;

            if (windEnabled)
            {
                // Put the sails to work immediately: against the wind while the bow still points at the
                // obstacle, then forward once the turn has brought the bow towards the escape heading.
                SetSailsFolded(shipGrid, false);
                var sailAngle = useReverse
                    ? windAngle + Angle.FromDegrees(180f)
                    : windAngle;
                TrimSails(shipGrid, sailAngle);
            }

            var stillTouching = TryFindTouchingObstacle(
                ship, mapId, shipPos, mapGrid, out _);
            var movedAway = Vector2.Distance(shipPos, component.RecoveryStartPosition)
                >= MathF.Max(0f, component.RecoveryMinDistance);

            if (!stillTouching && movedAway)
            {
                // Backed off far enough while already turning away; let normal navigation continue.
                EndRecovery(component);
            }
            else if (curTime >= component.RecoveryUntil)
            {
                // Try a different escape heading straight away instead of waiting again.
                EndRecovery(component, resetAttempts: false);
                component.StuckCheckPosition = shipPos;
                component.StuckCheckRotation = (float) _transform.GetWorldRotation(ship).Degrees;
                component.NextStuckCheck = curTime + TimeSpan.FromSeconds(MathF.Max(1f, component.StuckSeconds));
            }
        }
        else if (component.Target is { } target &&
            !TerminatingOrDeleted(target) &&
            TryComp<MapGridComponent>(target, out var targetMapGrid) &&
            _transform.GetMapId(target) == mapId)
        {
            var targetPos = GetGridCenter(target, targetMapGrid);
            var toTarget = targetPos - shipPos;
            var distance = toTarget.Length();

            var targetRadius = targetMapGrid.LocalAABB.Size.Length() * 0.5f;
            var shipAabb = mapGrid.LocalAABB;
            var shipHalfLength = shipAabb.Height * 0.5f;
            var direction = distance > 0.01f ? toTarget / distance : currentForward;
            var targetHalfExtent = GetGridSupportRadius(target, targetMapGrid, -direction);
            var shipHalfExtent = GetGridSupportRadius(ship, mapGrid, direction);
            var defaultOrbit = MathF.Max(
                MathF.Max(1f, component.PreferredDistance),
                targetHalfExtent + shipHalfExtent + MathF.Max(0f, component.OrbitClearance));
            var orbitRadius = defaultOrbit;
            var shipVelocity = _physics.GetMapLinearVelocity(ship);
            var shipSpeed = shipVelocity.Length();
            var targetVelocity = _physics.GetMapLinearVelocity(target);
            var configuredMaxSpeed = _cfg.GetCVar(ShipsCCVars.ShipsMaxSpeed);
            var steeringSpeed = float.IsFinite(configuredMaxSpeed) && configuredMaxSpeed > 0.1f
                ? configuredMaxSpeed
                : 8f;
            var targetRadialSpeed = Vector2.Dot(targetVelocity, direction);
            var transitionLead = MathF.Max(0f, component.OrbitTransitionMinLead) +
                                 MathF.Max(0f, shipSpeed) * MathF.Max(0f, component.OrbitTransitionSeconds);
            var safetyDistance = targetRadius + shipHalfLength + MathF.Max(0f, component.ApproachClearance);
            var enterOrbitDistance = MathF.Max(
                MathF.Max(
                    orbitRadius + MathF.Max(MathF.Max(0f, component.RangeTolerance), transitionLead),
                    safetyDistance),
                MathF.Max(1f, component.FireRange) + MathF.Max(0f, component.RangeTolerance));

            // Do not swing broadside before getting close enough for the bow cannons to fire at a target ahead.
            var bowFireDistance = MathF.Max(1f, component.FireRange) * 0.85f;
            enterOrbitDistance = MathF.Min(
                enterOrbitDistance,
                MathF.Max(safetyDistance, bowFireDistance));

            if (component.Orbiting &&
                distance > component.OrbitTransitionDistance + MathF.Max(0f, component.OrbitExitHysteresis))
            {
                component.Orbiting = false;
            }

            if (distance > 0.01f)
            {
                var waitingForBowVolley = !component.Orbiting &&
                                          distance > safetyDistance &&
                                          !HasFiredBowCannon(ship, component);
                if (!component.Orbiting && (distance > enterOrbitDistance || waitingForBowVolley))
                {
                    // Close in on the target, leading its current velocity so a moving ship does not
                    // leave the pirate trailing behind. If the forward guns have not had a chance to
                    // fire yet, keep the bow on the target a little longer before swinging broadside,
                    // but never closer than the safety distance so the ships do not ram each other.
                    desiredForward = ResolveInterceptDirection(targetVelocity, direction, steeringSpeed);
                }
                else
                {
                    // Orbit the target with the side facing it so the broadside cannons bear on it.
                    // Add the target's own velocity to the desired velocity so the orbit keeps up with
                    // moving ships instead of drifting behind them.
                    var fromTarget = -direction; // target -> ship
                    var tangentCcw = new Vector2(-fromTarget.Y, fromTarget.X);

                    if (!component.Orbiting)
                    {
                        component.Orbiting = true;
                        component.OrbitTransitionDistance = enterOrbitDistance;
                        component.OrbitSign = Vector2.Dot(tangentCcw, currentForward) < 0f ? -1f : 1f;
                    }

                    var tangent = tangentCcw * component.OrbitSign;
                    var radialError = (distance - orbitRadius) / MathF.Max(1f, orbitRadius);
                    var openingRate = Vector2.Dot(targetVelocity - shipVelocity, direction);
                    var radialCorrection = Math.Clamp(radialError * 1.2f + openingRate * 0.3f, -0.6f, 0.9f);
                    if (targetRadialSpeed < 0f)
                    {
                        // The target is closing in on us: matching its velocity already closes the
                        // distance, so do not steer inward into a ram. Still push outward if too close.
                        radialCorrection = MathF.Min(radialCorrection, 0f);
                    }

                    var tangentWeight = 1f - Math.Clamp(targetRadialSpeed / MathF.Max(1f, steeringSpeed), 0f, 1f) * 0.6f;
                    var orbitDirection = tangent * tangentWeight - fromTarget * radialCorrection;
                    if (orbitDirection.LengthSquared() < 0.0001f)
                        orbitDirection = direction;

                    desiredForward = ResolveInterceptDirection(
                        targetVelocity,
                        Vector2.Normalize(orbitDirection),
                        steeringSpeed);
                }
            }
            else
            {
                component.Orbiting = false;
                desiredForward = currentForward;
            }

            if (desiredForward.LengthSquared() > 0.0001f)
                desiredForward = Vector2.Normalize(desiredForward);

            var obstacleAhead = AvoidObstacles(ship, component, target, mapId, shipPos, mapGrid, ref desiredForward, out var detourFound);
            var headingError = MathF.Abs(HeadingErrorDegrees(currentForward, desiredForward));
            var turningIntoOrbit = component.Orbiting &&
                                   headingError > MathF.Max(1f, OrbitAlignmentErrorDegrees);
            var avoidingClosingTarget = component.Orbiting &&
                                        targetRadialSpeed < -0.25f &&
                                        headingError > MathF.Max(1f, OrbitAlignmentErrorDegrees);
            if (avoidingClosingTarget)
            {
                // A ship charging straight at us needs room to turn broadside; keep backing off
                // instead of coasting into it while the helm comes around.
                TrimSailsForClosingTargetAvoidance(ship, shipGrid, component, currentForward, windEnabled, windAngle);
            }
            else if ((obstacleAhead &&
                 (!detourFound || headingError > MathF.Max(1f, AvoidanceAlignmentDegrees))) ||
                turningIntoOrbit)
            {
                TrimSailsForObstacleAvoidance(ship, shipGrid, component, currentForward, windEnabled, windAngle);
            }
            else
            {
                TrimSailsForCombatTravel(ship, shipGrid, component, currentForward, desiredForward, windEnabled, windAngle);
            }
        }
        else if (component.HomeSet)
        {
            if (component.HomeMap != mapId)
            {
                component.HomeMap = mapId;
                component.HomePosition = shipPos;
                component.PatrolHeading = Vector2.Zero;
            }

            var patrolRadius = MathF.Max(50f, component.PatrolRadius);
            var toHome = component.HomePosition - shipPos;
            var homeDistance = toHome.Length();
            var toHomeDirection = homeDistance > 0.01f ? toHome / homeDistance : currentForward;

            // Once the ship has wandered away from the spawn area, bring it straight back and only let it
            // pick a fresh patrol heading again after it has actually reached the vicinity of home.
            if (component.PatrolReturning)
            {
                if (homeDistance <= patrolRadius * 0.2f)
                {
                    component.PatrolReturning = false;
                    component.PatrolHeading = Vector2.Zero;
                    component.NextPatrolTurn = curTime;
                }
            }
            else if (homeDistance >= patrolRadius * 0.5f)
            {
                component.PatrolReturning = true;
                component.PatrolHeading = toHomeDirection;
            }

            // Pick a new heading. When the ship has drifted from the spawn point, bias the random turn back toward it.
            if (!component.PatrolReturning &&
                (component.PatrolHeading.LengthSquared() < 0.0001f || curTime >= component.NextPatrolTurn))
            {
                var changeMin = MathF.Max(1f, component.PatrolTurnMinSeconds);
                var changeMax = MathF.Max(changeMin, component.PatrolTurnMaxSeconds);
                component.NextPatrolTurn = curTime + TimeSpan.FromSeconds(_random.NextFloat(changeMin, changeMax));

                if (homeDistance > patrolRadius * 0.25f)
                {
                    var relativeTurn = _random.NextFloat(-45f, 45f);
                    component.PatrolHeading = Angle.FromDegrees(relativeTurn).RotateVec(toHomeDirection);
                }
                else
                {
                    var relativeTurn = _random.NextFloat(-75f, 75f);
                    component.PatrolHeading = Angle.FromDegrees(relativeTurn).RotateVec(currentForward);
                }
            }

            if (component.PatrolReturning)
            {
                desiredForward = toHomeDirection;
            }
            else
            {
                desiredForward = component.PatrolHeading.LengthSquared() > 0.0001f
                    ? Vector2.Normalize(component.PatrolHeading)
                    : currentForward;

                if (homeDistance > patrolRadius * 0.25f)
                {
                    var weight = (homeDistance - patrolRadius * 0.25f) / (patrolRadius * 0.25f) * 1.5f;
                    weight = MathF.Min(weight, 2.5f);
                    desiredForward = Vector2.Normalize(desiredForward + toHomeDirection * weight);
                    component.PatrolHeading = desiredForward;
                }
            }

            var obstacleAheadPatrol = AvoidObstacles(ship, component, null, mapId, shipPos, mapGrid, ref desiredForward, out var patrolDetourFound);
            var patrolHeadingError = MathF.Abs(HeadingErrorDegrees(currentForward, desiredForward));
            if (obstacleAheadPatrol &&
                (!patrolDetourFound || patrolHeadingError > MathF.Max(1f, AvoidanceAlignmentDegrees)))
            {
                TrimSailsForObstacleAvoidance(ship, shipGrid, component, currentForward, windEnabled, windAngle);
            }
            else
            {
                TrimSailsForPatrol(ship, shipGrid, component, currentForward, desiredForward, windEnabled, windAngle);
            }
        }

        if (desiredForward.LengthSquared() < 0.0001f)
            desiredForward = currentForward;

        desiredForward = Vector2.Normalize(desiredForward);

        var error = (float) Angle.ShortestDistance(currentForward.ToAngle(), desiredForward.ToAngle()).Degrees;

        // Damp the steering by the ship's current angular velocity so it does not overshoot
        // the desired heading and swing back and forth.
        var angularVelocityDegrees = TryComp<PhysicsComponent>(ship, out var shipBody)
            ? shipBody.AngularVelocity * (180f / MathF.PI)
            : 0f;
        var steeringError = error - angularVelocityDegrees * MathF.Max(0f, component.TurnDamping);

        var maxTurn = float.IsFinite(helm.SteeringAngleForMaxTurn)
            ? MathF.Max(1f, MathF.Abs(helm.SteeringAngleForMaxTurn))
            : 45f;

        var helmRotation = -steeringError * component.TurnGain;
        if (MathF.Abs(error) > 4f)
        {
            var minActive = MathF.Min(2f, maxTurn);
            if (MathF.Abs(helmRotation) < minActive)
            {
                var direction = MathF.Abs(steeringError) > 0.001f
                    ? MathF.Sign(steeringError)
                    : MathF.Sign(error);
                helmRotation = -direction * minActive;
            }
        }

        var saturated = MathF.Abs(helmRotation) >= maxTurn ||
                        MathF.Abs(error) > MathF.Max(0f, component.SailNeutralErrorDegrees);
        if (saturated)
        {
            var direction = MathF.Abs(helmRotation) > 0.001f
                ? MathF.Sign(helmRotation)
                : -MathF.Sign(error);
            // Put the wheel all the way over for sharp turns; HelmSystem still sees a full input.
            helm.HelmRotation = MathF.CopySign(FullHelmWheelAngle, direction);
        }
        else
        {
            helm.HelmRotation = Math.Clamp(helmRotation, -maxTurn, maxTurn);
        }
    }

    /// <summary>
    /// Detects a ship that is supposed to be sailing but is not making progress (wedged on an island or another ship)
    /// and starts backing off along a clear heading.
    /// </summary>
    private void UpdateStuckState(
        EntityUid ship,
        NpcShipComponent component,
        ShipGridComponent shipGrid,
        MapId mapId,
        Vector2 shipPos,
        MapGridComponent mapGrid,
        Vector2 currentForward,
        TimeSpan curTime)
    {
        var rotation = (float) _transform.GetWorldRotation(ship).Degrees;

        var wantsToMove = component.Target != null || component.HomeSet;

        if (!wantsToMove)
        {
            component.StuckCheckPosition = shipPos;
            component.StuckCheckRotation = rotation;
            component.NextStuckCheck = curTime + TimeSpan.FromSeconds(MathF.Max(1f, component.StuckSeconds));
            return;
        }

        if (component.NextStuckCheck == TimeSpan.Zero)
        {
            component.NextStuckCheck = curTime + TimeSpan.FromSeconds(MathF.Max(1f, component.StuckSeconds));
            component.StuckCheckPosition = shipPos;
            component.StuckCheckRotation = rotation;
            return;
        }

        if (curTime < component.NextStuckCheck)
            return;

        var moved = Vector2.Distance(shipPos, component.StuckCheckPosition);
        var speed = _physics.GetMapLinearVelocity(ship).Length();
        var turned = MathF.Abs((float) Angle.ShortestDistance(
            Angle.FromDegrees(component.StuckCheckRotation),
            Angle.FromDegrees(rotation)).Degrees);
        component.StuckCheckPosition = shipPos;
        component.StuckCheckRotation = rotation;
        component.NextStuckCheck = curTime + TimeSpan.FromSeconds(MathF.Max(1f, component.StuckSeconds));

        if (moved >= component.StuckDistance ||
            (component.SailsForward && speed > 0.35f) ||
            (!component.SailsForward && turned >= MathF.Max(1f, component.StuckRotationDegrees)))
        {
            component.StuckAttempts = 0;
            return;
        }
        BeginRecovery(ship, component, shipGrid, mapId, shipPos, mapGrid, currentForward, null, curTime);
    }

    /// <summary>
    /// Starts backing off after a collision or getting stuck: the sails stay open, the ship turns to a free heading
    /// away from the obstacle and then uses the wind (or reverses) to leave. If it still cannot move, it rocks itself
    /// free by alternating forward and reverse thrust.
    /// </summary>
    private void BeginRecovery(
        EntityUid ship,
        NpcShipComponent component,
        ShipGridComponent shipGrid,
        MapId mapId,
        Vector2 shipPos,
        MapGridComponent mapGrid,
        Vector2 currentForward,
        EntityUid? obstacle,
        TimeSpan curTime)
    {
        component.Recovering = true;
        component.Orbiting = false;
        component.RecoveryObstacle = obstacle;
        component.RecoveryStartPosition = shipPos;
        component.RecoveryStarted = curTime;
        component.RecoveryUntil = curTime + TimeSpan.FromSeconds(MathF.Max(1f, component.RecoveryMaxSeconds));
        component.RecoveryJostling = false;
        component.NextRecoveryJostleSwitch = TimeSpan.Zero;
        component.StuckAttempts++;
        component.StuckCheckPosition = shipPos;
        component.StuckCheckRotation = (float) _transform.GetWorldRotation(ship).Degrees;
        component.NextStuckCheck = curTime + TimeSpan.FromSeconds(MathF.Max(1f, component.StuckSeconds));

        var escape = -currentForward;
        if (obstacle is { } obstacleUid &&
            !TerminatingOrDeleted(obstacleUid) &&
            TryComp<MapGridComponent>(obstacleUid, out var obstacleGrid))
        {
            escape = shipPos - GetGridCenter(obstacleUid, obstacleGrid);
        }

        if (escape.LengthSquared() < 0.0001f)
            escape = -currentForward;
        if (escape.LengthSquared() < 0.0001f)
            escape = Vector2.UnitY;

        var baseEscape = Vector2.Normalize(escape);
        if (component.StuckAttempts > 1)
        {
            // On repeated attempts rotate the escape direction so the ship does not keep pushing into the same spot.
            var degrees = MathF.Min(180f, (component.StuckAttempts - 1) * 45f);
            var sign = component.StuckAttempts % 2 == 0 ? 1f : -1f;
            baseEscape = Angle.FromDegrees(sign * degrees).RotateVec(baseEscape);
        }

        // Direction the ship should move to get away from the obstacle.
        var escapeDirection = FindEscapeHeading(
            ship, obstacle, component.Target, mapId, shipPos, mapGrid, baseEscape);
        var forwardDot = Vector2.Dot(currentForward, escapeDirection);

        // The bow turns towards the escape direction; sails are set against the wind while it still
        // points at the obstacle and trimmed forward once the ship starts coming around.
        component.RecoveryReverse = forwardDot < 0f;
        component.RecoveryHeading = escapeDirection;

        // Keep the sails open so the ship can actually move while it turns away.
        SetSailsFolded(shipGrid, false);
    }

    /// <summary>
    /// Keeps the sails open while travelling or circling a target. During sharp turns the sails
    /// are turned sideways to the wind (neutral thrust) and trimmed back once the ship is aligned.
    /// </summary>
    private void TrimSailsForTravel(
        ShipGridComponent shipGrid,
        NpcShipComponent component,
        Vector2 currentForward,
        Vector2 desiredForward,
        bool windEnabled,
        Angle windAngle)
    {
        if (!windEnabled)
            return;

        var errorDegrees = MathF.Abs(HeadingErrorDegrees(currentForward, desiredForward));
        if (errorDegrees > MathF.Max(1f, component.SailNeutralErrorDegrees))
            component.SailsForward = false;
        else if (errorDegrees <= MathF.Max(0.5f, component.SailForwardErrorDegrees))
            component.SailsForward = true;

        var sailAngle = component.SailsForward
            ? windAngle
            : windAngle + Angle.FromDegrees(90f);
        TrimSails(shipGrid, sailAngle);
    }

    /// <summary>
    /// Keeps ships from accelerating out of control while fighting a target: above the combat cruise speed
    /// the sails are turned neutral, and above the brake threshold they are trimmed backwards to slow the ship down.
    /// </summary>
    private void TrimSailsForCombatTravel(
        EntityUid ship,
        ShipGridComponent shipGrid,
        NpcShipComponent component,
        Vector2 currentForward,
        Vector2 desiredForward,
        bool windEnabled,
        Angle windAngle)
    {
        if (TrimSailsForSpeedLimit(
                ship,
                shipGrid,
                component,
                windEnabled,
                windAngle,
                component.CombatSpeedFactor,
                10f,
                component.CombatBrakeMargin,
                component.CombatResumeMargin,
                ref component.CombatBraking))
        {
            return;
        }

        TrimSailsForTravel(shipGrid, component, currentForward, desiredForward, windEnabled, windAngle);
    }

    /// <summary>
    /// Keeps the ship from accelerating out of control while patrolling without enemies: above the cruise speed
    /// the sails are turned neutral, and above the brake threshold they are trimmed backwards to slow the ship down.
    /// </summary>
    private void TrimSailsForPatrol(
        EntityUid ship,
        ShipGridComponent shipGrid,
        NpcShipComponent component,
        Vector2 currentForward,
        Vector2 desiredForward,
        bool windEnabled,
        Angle windAngle)
    {
        if (TrimSailsForSpeedLimit(
                ship,
                shipGrid,
                component,
                windEnabled,
                windAngle,
                component.PatrolSpeedFactor,
                8f,
                component.PatrolBrakeMargin,
                component.PatrolResumeMargin,
                ref component.PatrolBraking))
        {
            return;
        }

        TrimSailsForTravel(shipGrid, component, currentForward, desiredForward, windEnabled, windAngle);
    }

    private bool TrimSailsForSpeedLimit(
        EntityUid ship,
        ShipGridComponent shipGrid,
        NpcShipComponent component,
        bool windEnabled,
        Angle windAngle,
        float speedFactor,
        float fallbackSpeed,
        float brakeMargin,
        float resumeMargin,
        ref bool braking)
    {
        if (!windEnabled)
            return false;

        var configuredMaxSpeed = _cfg.GetCVar(ShipsCCVars.ShipsMaxSpeed);
        var maxSpeed = float.IsFinite(configuredMaxSpeed) ? MathF.Max(0f, configuredMaxSpeed) : 0f;
        var speedLimit = maxSpeed > 0.01f
            ? maxSpeed * Math.Clamp(speedFactor, 0f, 1f)
            : fallbackSpeed;
        var speed = _physics.GetMapLinearVelocity(ship).Length();

        if (speed > speedLimit + MathF.Max(0f, brakeMargin))
            braking = true;
        else if (speed <= speedLimit - MathF.Max(0f, resumeMargin))
            braking = false;

        if (braking)
        {
            component.SailsForward = false;
            TrimSails(shipGrid, windAngle + Angle.FromDegrees(180f));
            return true;
        }

        if (speed > speedLimit)
        {
            component.SailsForward = false;
            TrimSails(shipGrid, windAngle + Angle.FromDegrees(90f));
            return true;
        }

        return false;
    }

    private void TrimSailsForObstacleAvoidance(
        EntityUid ship,
        ShipGridComponent shipGrid,
        NpcShipComponent component,
        Vector2 currentForward,
        bool windEnabled,
        Angle windAngle)
    {
        if (!windEnabled)
            return;

        var velocity = _physics.GetMapLinearVelocity(ship);
        var forwardSpeed = Vector2.Dot(velocity, currentForward);

        // Stop accelerating towards the obstacle and actively brake any remaining forward speed.
        // Keep a small deadband so the reverse thrust does not push the ship backwards while turning.
        component.SailsForward = false;
        var sailAngle = forwardSpeed > 1.5f
            ? windAngle + Angle.FromDegrees(180f)
            : windAngle + Angle.FromDegrees(90f);
        TrimSails(shipGrid, sailAngle);
    }

    /// <summary>
    /// Backs the ship away while it turns away from a target that is sailing straight at it.
    /// </summary>
    private void TrimSailsForClosingTargetAvoidance(
        EntityUid ship,
        ShipGridComponent shipGrid,
        NpcShipComponent component,
        Vector2 currentForward,
        bool windEnabled,
        Angle windAngle)
    {
        if (!windEnabled)
            return;

        var forwardSpeed = Vector2.Dot(_physics.GetMapLinearVelocity(ship), currentForward);
        component.SailsForward = false;
        var sailAngle = forwardSpeed > -2.5f
            ? windAngle + Angle.FromDegrees(180f)
            : windAngle + Angle.FromDegrees(90f);
        TrimSails(shipGrid, sailAngle);
    }

    private static void EndRecovery(NpcShipComponent component, bool resetAttempts = true)
    {
        component.Recovering = false;
        component.RecoveryObstacle = null;
        component.RecoveryReverse = false;
        component.Orbiting = false;
        component.SailsForward = true;
        component.RecoveryJostling = false;
        component.NextRecoveryJostleSwitch = TimeSpan.Zero;
        if (resetAttempts)
            component.StuckAttempts = 0;
        component.NextStuckCheck = TimeSpan.Zero;
        component.PatrolHeading = Vector2.Zero;
        component.PatrolReturning = false;
        component.NextPatrolTurn = TimeSpan.Zero;
    }

    private Vector2 FindEscapeHeading(
        EntityUid ship,
        EntityUid? obstacle,
        EntityUid? target,
        MapId mapId,
        Vector2 origin,
        MapGridComponent shipMapGrid,
        Vector2 baseHeading)
    {
        if (IsHeadingClear(ship, target, mapId, origin, shipMapGrid, baseHeading, obstacle))
            return baseHeading;

        for (var step = 1; step <= RecoverySectorCount; step++)
        {
            var degrees = step * RecoverySectorStepDegrees;
            for (var side = 0; side < 2; side++)
            {
                var candidate = Angle.FromDegrees(side == 0 ? degrees : -degrees).RotateVec(baseHeading);
                if (IsHeadingClear(ship, target, mapId, origin, shipMapGrid, candidate, obstacle))
                    return candidate;
            }
        }

        return baseHeading;
    }

    /// <summary>
    /// Checks whether the ship's hull currently overlaps another grid.
    /// </summary>
    private bool TryFindTouchingObstacle(
        EntityUid ship,
        MapId mapId,
        Vector2 shipPos,
        MapGridComponent mapGrid,
        out EntityUid obstacle)
    {
        obstacle = default;

        // LocalAABB is not necessarily centered on the grid origin: keep its offset before rotating
        // the box around the grid origin, otherwise the bow/stern contact checks are shifted.
        var localBox = mapGrid.LocalAABB.Enlarged(ContactMargin);
        var worldBox = new Box2(
            localBox.BottomLeft + shipPos,
            localBox.TopRight + shipPos);
        var rotatedBox = new Box2Rotated(worldBox, _transform.GetWorldRotation(ship), shipPos);

        _obstacleGrids.Clear();
        _mapManager.FindGridsIntersecting(mapId, rotatedBox, ref _obstacleGrids, approx: false, includeMap: false);

        foreach (var grid in _obstacleGrids)
        {
            if (grid.Owner == ship)
                continue;

            obstacle = grid.Owner;
            return true;
        }

        return false;
    }

    private static float HeadingErrorDegrees(Vector2 from, Vector2 to)
    {
        if (from.LengthSquared() < 0.0001f || to.LengthSquared() < 0.0001f)
            return 0f;

        return (float) Angle.ShortestDistance(from.ToAngle(), to.ToAngle()).Degrees;
    }

    /// <summary>
    /// Rotates the desired heading away from grids in front of the ship. The current target is not avoided,
    /// so the ship can still close in to fire. The preferred side is kept until the path is clear,
    /// which prevents the ship from oscillating left and right in front of an obstacle.
    /// </summary>
    private bool AvoidObstacles(
        EntityUid ship,
        NpcShipComponent component,
        EntityUid? target,
        MapId mapId,
        Vector2 origin,
        MapGridComponent shipMapGrid,
        ref Vector2 desiredForward,
        out bool detourFound)
    {
        detourFound = true;
        if (IsHeadingClear(ship, target, mapId, origin, shipMapGrid, desiredForward))
            return false;

        var preferredSign = component.AvoidSign >= 0f ? 1f : -1f;
        // A combat detour needs enough angle for a large hull to clear the obstruction while the helm swings around.
        var firstStep = target == null ? 1 : 2;
        for (var step = firstStep; step <= AvoidanceSectorCount; step++)
        {
            var degrees = step * AvoidanceSectorStepDegrees;
            for (var side = 0; side < 2; side++)
            {
                var sign = side == 0 ? preferredSign : -preferredSign;
                var candidate = Angle.FromDegrees(sign * degrees).RotateVec(desiredForward);
                if (!IsHeadingClear(ship, target, mapId, origin, shipMapGrid, candidate))
                    continue;

                desiredForward = candidate;
                component.AvoidSign = sign;
                return true;
            }
        }

        detourFound = false;
        return true;
    }

    /// <summary>
    /// Casts a few parallel rays covering the ship's width along the given heading. The probe length
    /// includes the ship's bow so large ships notice obstacles before their hull touches them.
    /// </summary>
    private bool IsHeadingClear(
        EntityUid ship,
        EntityUid? target,
        MapId mapId,
        Vector2 origin,
        MapGridComponent shipMapGrid,
        Vector2 direction,
        EntityUid? extraIgnore = null)
    {
        if (direction.LengthSquared() < 0.0001f)
            return true;

        var normalized = Vector2.Normalize(direction);
        var aabb = shipMapGrid.LocalAABB;
        var shipSpeed = _physics.GetMapLinearVelocity(ship).Length();
        var lookAhead = MathF.Max(LookAheadDistance, aabb.Height * 0.5f + ExtraLookAheadDistance);
        if (float.IsFinite(shipSpeed))
            lookAhead += MathF.Max(0f, shipSpeed) * LookAheadSpeedFactor;
        if (target != null)
            lookAhead += CombatLookAheadBonus;

        var halfWidth = MathF.Max(0.5f, aabb.Width * 0.5f);
        var perpendicular = new Vector2(-normalized.Y, normalized.X);
        var mask = (int) (CollisionGroup.Impassable | CollisionGroup.BulletImpassable | CollisionGroup.MapGrid);

        for (var i = 0; i < 3; i++)
        {
            var offset = i == 0 ? 0f : i == 1 ? halfWidth * 0.8f : -halfWidth * 0.8f;
            var start = origin + perpendicular * offset;
            var ray = new CollisionRay(start, normalized, mask);

            foreach (var hit in _physics.IntersectRay(mapId, ray, lookAhead, ship, false))
            {
                if (IsIgnoredObstacleHit(hit.HitEntity, ship, target, extraIgnore))
                    continue;

                return false;
            }
        }

        return true;
    }

    private bool IsIgnoredObstacleHit(EntityUid hit, EntityUid ship, EntityUid? target, EntityUid? extraIgnore = null)
    {
        if (hit == ship || hit == target || (extraIgnore is { } ignore && hit == ignore))
            return true;

        if (!TryComp(hit, out TransformComponent? xform))
            return false;

        var grid = xform.GridUid;
        return grid == ship || grid == target || (extraIgnore is { } ignoredGrid && grid == ignoredGrid);
    }

    /// <summary>
    /// Checks that no island or other solid grid blocks the shot between the cannon and the aimed point.
    /// </summary>
    private bool HasLineOfFire(EntityUid ship, EntityUid target, MapId mapId, Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var distance = delta.Length();
        if (distance < 0.05f)
            return true;

        var mask = (int) (CollisionGroup.Impassable | CollisionGroup.BulletImpassable | CollisionGroup.MapGrid);
        var ray = new CollisionRay(from, delta / distance, mask);
        foreach (var hit in _physics.IntersectRay(mapId, ray, distance, ship, false))
        {
            if (IsIgnoredObstacleHit(hit.HitEntity, ship, target))
                continue;

            return false;
        }

        return true;
    }

    /// <summary>
    /// Refreshes the ship's cannon list, picking up destroyed or newly installed cannons.
    /// </summary>
    private void RefreshCannons(EntityUid ship, NpcShipComponent component, MapGridComponent mapGrid)
    {
        _cannonLookup.Clear();
        _lookup.GetLocalEntitiesIntersecting(ship, mapGrid.LocalAABB, _cannonLookup);
        component.Cannons.Clear();
        foreach (var (cannonUid, _) in _cannonLookup)
            component.Cannons.Add(cannonUid);

        _staleCooldownKeys.Clear();
        foreach (var cannonUid in component.CannonNextShot.Keys)
        {
            if (!component.Cannons.Contains(cannonUid))
                _staleCooldownKeys.Add(cannonUid);
        }

        foreach (var cannonUid in _staleCooldownKeys)
            component.CannonNextShot.Remove(cannonUid);

        _staleCooldownKeys.Clear();
        foreach (var cannonUid in component.CannonAimValidUntil.Keys)
        {
            if (!component.Cannons.Contains(cannonUid))
                _staleCooldownKeys.Add(cannonUid);
        }

        foreach (var cannonUid in _staleCooldownKeys)
            component.CannonAimValidUntil.Remove(cannonUid);

        ProtectPirateSteeringOars(ship);
    }

    private Vector2 GetGridCenter(EntityUid grid, MapGridComponent mapGrid)
    {
        return _transform.ToMapCoordinates(new EntityCoordinates(grid, mapGrid.LocalAABB.Center)).Position;
    }

    private Vector2 GetNearestPointOnGrid(EntityUid grid, MapGridComponent mapGrid, Vector2 worldPoint)
    {
        var localPoint = Vector2.Transform(worldPoint, _transform.GetInvWorldMatrix(grid));
        var nearest = Vector2.Clamp(localPoint, mapGrid.LocalAABB.BottomLeft, mapGrid.LocalAABB.TopRight);
        return _transform.ToMapCoordinates(new EntityCoordinates(grid, nearest)).Position;
    }

    private float GetGridSupportRadius(EntityUid grid, MapGridComponent mapGrid, Vector2 worldDirection)
    {
        if (worldDirection.LengthSquared() < 0.0001f)
            return 0f;

        var localDirection = Vector2.TransformNormal(
            Vector2.Normalize(worldDirection),
            _transform.GetInvWorldMatrix(grid));
        var half = mapGrid.LocalAABB.Size * 0.5f;
        return half.X * MathF.Abs(localDirection.X) + half.Y * MathF.Abs(localDirection.Y);
    }

    public bool TrySpawnNpcShip(
        MapId mapId,
        Vector2 position,
        Angle rotation,
        out EntityUid ship)
    {
        ship = default;

        if (HasActiveNpcShip())
            return false;

        if (!IsSpawnAreaClear(mapId, position, BossShipClearance))
            return false;

        return TrySpawnNpcShipAt(mapId, position, rotation, out ship);
    }

    private bool TrySpawnNpcShipAt(
        MapId mapId,
        Vector2 position,
        Angle rotation,
        out EntityUid ship)
    {
        ship = default;

        var options = DeserializationOptions.Default with { InitializeMaps = true };
        if (!_mapLoader.TryLoadGrid(mapId, new ResPath(BossShipPath), out var grid, options, position, rotation))
            return false;

        var shipUid = grid.Value.Owner;
        EnsureComp<ShipDrowningComponent>(shipUid);
        EnsureComp<ShipGridComponent>(shipUid);

        var component = EnsureComp<NpcShipComponent>(shipUid);
        component.HomeSet = true;
        component.HomeMap = mapId;
        component.HomePosition = position;
        component.AiInitialized = false;

        ship = shipUid;
        return true;
    }

    /// <summary>
    /// Spawns two NPC ships broadside to each other on open water, already targeting one another.
    /// </summary>
    public bool TrySpawnDuelShips(
        MapId mapId,
        Vector2 center,
        float distance,
        out EntityUid first,
        out EntityUid second)
    {
        first = default;
        second = default;

        if (!IsSeaMap(mapId))
            return false;

        var duelDistance = Math.Clamp(distance, 48f, 180f);
        const float clearance = 24f;

        for (var i = 0; i < 8; i++)
        {
            var lineAngle = Angle.FromDegrees(i * 45f);
            var direction = lineAngle.ToVec();
            var firstPos = center - direction * (duelDistance * 0.5f);
            var secondPos = center + direction * (duelDistance * 0.5f);

            if (MathF.Abs(firstPos.X) > 120f || MathF.Abs(firstPos.Y) > 120f ||
                MathF.Abs(secondPos.X) > 120f || MathF.Abs(secondPos.Y) > 120f)
            {
                continue;
            }

            if (!IsSpawnAreaClear(mapId, firstPos, clearance) ||
                !IsSpawnAreaClear(mapId, secondPos, clearance))
            {
                continue;
            }

            // The line angle is also the grid rotation: the local +Y axis points perpendicular
            // to the line between the ships, so they start broadside to each other.
            if (!TrySpawnNpcShipAt(mapId, firstPos, lineAngle, out first))
                continue;

            if (!TrySpawnNpcShipAt(mapId, secondPos, lineAngle, out second))
            {
                QueueDel(first);
                first = default;
                return false;
            }

            var firstComp = EnsureComp<NpcShipComponent>(first);
            var secondComp = EnsureComp<NpcShipComponent>(second);
            firstComp.TargetNpcShips = true;
            secondComp.TargetNpcShips = true;
            firstComp.Target = second;
            secondComp.Target = first;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Picks a random player ship on a sea map and finds open water at the requested distance from its center.
    /// </summary>
    public bool TryFindSpawnNearPlayerShip(
        out MapId mapId,
        out Vector2 position,
        out Angle rotation,
        float distance = 100f)
    {
        mapId = MapId.Nullspace;
        position = default;
        rotation = default;

        var candidates = new List<(MapId MapId, Vector2 Center)>();
        var seenGrids = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<NpcShipTargetComponent, TransformComponent>();
        while (query.MoveNext(out var target, out _, out var xform))
        {
            if (TerminatingOrDeleted(target))
                continue;

            var targetMapId = xform.MapID;
            if (targetMapId == MapId.Nullspace || !IsSeaMap(targetMapId))
                continue;

            if (xform.GridUid is not { } grid || !seenGrids.Add(grid))
                continue;

            if (HasComp<IslandComponent>(grid) ||
                HasComp<NpcShipComponent>(grid) ||
                !HasComp<ShipGridComponent>(grid) ||
                !TryComp<MapGridComponent>(grid, out var gridComp))
            {
                continue;
            }

            candidates.Add((targetMapId, GetGridCenter(grid, gridComp)));
        }

        if (candidates.Count == 0)
            return false;

        _random.Shuffle(candidates);
        foreach (var candidate in candidates)
        {
            if (!TryFindOpenWater(
                    candidate.MapId,
                    candidate.Center,
                    distance,
                    distance,
                    out var candidatePosition,
                    out var candidateRotation,
                    BossShipClearance))
            {
                continue;
            }

            mapId = candidate.MapId;
            position = candidatePosition;
            rotation = candidateRotation;
            return true;
        }

        return false;
    }

    public bool TryFindOpenWater(
        MapId mapId,
        Vector2 origin,
        float minDistance,
        float maxDistance,
        out Vector2 position,
        out Angle rotation,
        float clearance = 5f)
    {
        for (var attempt = 0; attempt < 32; attempt++)
        {
            var angle = _random.NextFloat(0f, MathF.PI * 2f);
            var distance = _random.NextFloat(minDistance, maxDistance);
            var candidate = origin + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;

            if (MathF.Abs(candidate.X) > 130f || MathF.Abs(candidate.Y) > 130f)
                continue;

            if (!IsSpawnAreaClear(mapId, candidate, clearance))
                continue;

            position = candidate;
            rotation = GetRotationToward(origin, candidate) + Angle.FromDegrees(180f);
            return true;
        }

        position = default;
        rotation = default;
        return false;
    }

    private bool IsSpawnAreaClear(MapId mapId, Vector2 position, float radius)
    {
        var bounds = new Box2(position - new Vector2(radius), position + new Vector2(radius));
        var grids = new List<Entity<MapGridComponent>>();
        _mapManager.FindGridsIntersecting(mapId, bounds, ref grids);
        return grids.Count == 0;
    }

    public static Angle GetRotationToward(Vector2 from, Vector2 to)
    {
        var direction = to - from;
        if (direction.LengthSquared() < 0.0001f)
            return Angle.Zero;

        return Angle.FromDegrees(direction.ToAngle().Degrees - 90f);
    }
}
