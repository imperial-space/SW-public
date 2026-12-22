using System;
using System.Collections.Generic;
using Content.Server.Administration;
using Content.Server.Imperial.Medieval.Sectors;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.Tracker;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Tracker;

public sealed class TargetTrackerSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MedievalSectorSystem _sectors = default!;

    private const string DefaultTrackId = "default";
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(0.2);

    private readonly Dictionary<EntityUid, Dictionary<string, TrackData>> _activeTracks = new();
    private readonly List<EntityUid> _emptyFollowers = new();
    private readonly List<string> _tracksToRemove = new();

    private TimeSpan _nextSyncTime = TimeSpan.Zero;

    private sealed class TrackData
    {
        public EntityUid Target;
        public TimeSpan EndTime;
        public Color Color;
        public bool CrossSector;
        public EntityUid? LastDisplayTarget;
        public MapId LastFollowerMapId;
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _activeTracks.Clear();
    }

    public void StartTrackingEntity(EntityUid follower, EntityUid target, TimeSpan duration, Color color)
    {
        StartTrackingEntity(follower, target, duration, color, DefaultTrackId, crossSector: false);
    }

    public void StartTrackingEntity(
        EntityUid follower,
        EntityUid target,
        TimeSpan duration,
        Color color,
        string trackId,
        bool crossSector = false)
    {
        if (Deleted(follower) || Deleted(target) || duration <= TimeSpan.Zero)
            return;

        if (!_activeTracks.TryGetValue(follower, out var tracks))
        {
            tracks = new Dictionary<string, TrackData>();
            _activeTracks[follower] = tracks;
        }

        var endTime = _timing.CurTime + duration;
        var followerXform = Transform(follower);
        var targetXform = Transform(target);
        var displayTarget = ResolveDisplayTarget(follower, followerXform, target, targetXform, crossSector);

        var track = new TrackData
        {
            Target = target,
            EndTime = endTime,
            Color = color,
            CrossSector = crossSector,
            LastDisplayTarget = displayTarget,
            LastFollowerMapId = followerXform.MapID
        };

        tracks[trackId] = track;

        if (displayTarget is { } resolved)
        {
            var mapCoords = _transform.GetMapCoordinates(resolved);
            RaiseNetworkEvent(
                new TargetTrackEvent(mapCoords, color, duration, GetNetEntity(resolved), resetTimer: true, trackId: trackId),
                follower);
        }
        else if (!crossSector)
        {
            tracks.Remove(trackId);
            if (tracks.Count == 0)
                _activeTracks.Remove(follower);
        }
        else
        {
            RaiseNetworkEvent(
                new TargetTrackEvent(MapCoordinates.Nullspace, color, TimeSpan.Zero, null, resetTimer: true, trackId: trackId, remove: true),
                follower);
        }
    }

    public void StartTrackingPosition(
        EntityUid follower,
        MapCoordinates mapCoords,
        TimeSpan duration,
        Color color,
        string trackId = DefaultTrackId)
    {
        if (Deleted(follower))
            return;

        if (_activeTracks.TryGetValue(follower, out var tracks))
        {
            tracks.Remove(trackId);
            if (tracks.Count == 0)
                _activeTracks.Remove(follower);
        }

        RaiseNetworkEvent(
            new TargetTrackEvent(mapCoords, color, duration, null, resetTimer: true, trackId: trackId),
            follower);
    }

    public void StopTracking(EntityUid follower, string? trackId = null)
    {
        if (trackId == null)
        {
            _activeTracks.Remove(follower);
            if (!Deleted(follower))
            {
                RaiseNetworkEvent(
                    new TargetTrackEvent(MapCoordinates.Nullspace, Color.White, TimeSpan.Zero, null, resetTimer: true, trackId: string.Empty, remove: true),
                    follower);
            }

            return;
        }

        if (_activeTracks.TryGetValue(follower, out var tracks))
        {
            tracks.Remove(trackId);
            if (tracks.Count == 0)
                _activeTracks.Remove(follower);
        }

        if (!Deleted(follower))
        {
            RaiseNetworkEvent(
                new TargetTrackEvent(MapCoordinates.Nullspace, Color.White, TimeSpan.Zero, null, resetTimer: true, trackId: trackId, remove: true),
                follower);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_activeTracks.Count == 0)
            return;

        var curTime = _timing.CurTime;
        if (curTime < _nextSyncTime)
            return;

        _nextSyncTime = curTime + SyncInterval;
        _emptyFollowers.Clear();

        foreach (var (follower, tracks) in _activeTracks)
        {
            if (Deleted(follower))
            {
                _emptyFollowers.Add(follower);
                continue;
            }

            var followerXform = Transform(follower);
            _tracksToRemove.Clear();

            foreach (var (trackId, track) in tracks)
            {
                var remaining = track.EndTime - curTime;
                if (remaining <= TimeSpan.Zero || Deleted(track.Target))
                {
                    _tracksToRemove.Add(trackId);
                    RaiseNetworkEvent(
                        new TargetTrackEvent(MapCoordinates.Nullspace, track.Color, TimeSpan.Zero, null, resetTimer: true, trackId: trackId, remove: true),
                        follower);
                    continue;
                }

                var targetXform = Transform(track.Target);
                var displayTarget = ResolveDisplayTarget(follower, followerXform, track.Target, targetXform, track.CrossSector);

                if (displayTarget == null)
                {
                    if (!track.CrossSector)
                    {
                        _tracksToRemove.Add(trackId);
                        RaiseNetworkEvent(
                            new TargetTrackEvent(MapCoordinates.Nullspace, track.Color, TimeSpan.Zero, null, resetTimer: true, trackId: trackId, remove: true),
                            follower);
                        continue;
                    }

                    if (track.LastDisplayTarget != null)
                    {
                        track.LastDisplayTarget = null;
                        track.LastFollowerMapId = followerXform.MapID;
                        RaiseNetworkEvent(
                            new TargetTrackEvent(MapCoordinates.Nullspace, track.Color, TimeSpan.Zero, null, resetTimer: true, trackId: trackId, remove: true),
                            follower);
                    }

                    continue;
                }

                var resolved = displayTarget.Value;
                var switched = track.LastDisplayTarget != resolved || track.LastFollowerMapId != followerXform.MapID;

                track.LastDisplayTarget = resolved;
                track.LastFollowerMapId = followerXform.MapID;

                var mapCoords = _transform.GetMapCoordinates(resolved);
                RaiseNetworkEvent(
                    new TargetTrackEvent(mapCoords, track.Color, remaining, GetNetEntity(resolved), resetTimer: switched, trackId: trackId),
                    follower);
            }

            foreach (var trackId in _tracksToRemove)
            {
                tracks.Remove(trackId);
            }

            if (tracks.Count == 0)
                _emptyFollowers.Add(follower);
        }

        foreach (var follower in _emptyFollowers)
        {
            _activeTracks.Remove(follower);
        }
    }

    private EntityUid? ResolveDisplayTarget(
        EntityUid follower,
        TransformComponent followerXform,
        EntityUid target,
        TransformComponent targetXform,
        bool crossSector)
    {
        if (followerXform.MapID == MapId.Nullspace || targetXform.MapID == MapId.Nullspace)
            return null;

        if (followerXform.MapID == targetXform.MapID)
            return target;

        if (!crossSector)
            return null;

        if (!_sectors.TryGetEntitySector(target, out var targetSectorId, out _))
            return null;

        return _sectors.TryGetNextPortalTowardsSector(follower, targetSectorId, out var portalUid)
            ? portalUid
            : null;
    }
}

[AdminCommand(AdminFlags.Debug)]
public sealed class TargetTrackTestCommand : IConsoleCommand
{
    public string Command => "tracktest";
    public string Description => Loc.GetString("cmd-tracktest-desc");
    public string Help => Loc.GetString("cmd-tracktest-help", ("command", Command));

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } follower)
        {
            shell.WriteError(Loc.GetString("cmd-tracktest-no-entity"));
            return;
        }

        if (args.Length < 1)
        {
            shell.WriteError(Help);
            return;
        }

        var entMan = IoCManager.Resolve<IEntityManager>();
        var sysMan = IoCManager.Resolve<IEntitySystemManager>();
        var tracker = sysMan.GetEntitySystem<TargetTrackerSystem>();

        if (args[0].Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            var stopId = args.Length >= 2 ? args[1] : null;
            tracker.StopTracking(follower, stopId);
            shell.WriteLine(Loc.GetString("cmd-tracktest-stopped"));
            return;
        }

        EntityUid target;
        if (EntityUid.TryParse(args[0], out var parsedUid) && entMan.EntityExists(parsedUid))
        {
            target = parsedUid;
        }
        else if (NetEntity.TryParse(args[0], out var netTarget) &&
                 entMan.TryGetEntity(netTarget, out var parsedFromNet) &&
                 entMan.EntityExists(parsedFromNet.Value))
        {
            target = parsedFromNet.Value;
        }
        else
        {
            shell.WriteError(Loc.GetString("cmd-tracktest-invalid-target", ("target", args[0])));
            return;
        }

        var durationSec = 30f;
        if (args.Length >= 2 && (!float.TryParse(args[1], out durationSec) || durationSec <= 0f))
        {
            shell.WriteError(Loc.GetString("cmd-tracktest-invalid-duration"));
            return;
        }

        var trackId = args.Length >= 3 ? args[2] : "test";

        var crossSector = true;
        if (args.Length >= 4 && !bool.TryParse(args[3], out crossSector))
        {
            shell.WriteError(Loc.GetString("cmd-tracktest-invalid-bool"));
            return;
        }

        var color = Color.Crimson;
        if (args.Length >= 5)
        {
            if (Color.TryFromHex(args[4]) is { } hexColor)
                color = hexColor;
            else if (Color.TryFromName(args[4], out var namedColor))
                color = namedColor;
        }

        tracker.StartTrackingEntity(
            follower,
            target,
            TimeSpan.FromSeconds(durationSec),
            color,
            trackId,
            crossSector);

        shell.WriteLine(Loc.GetString("cmd-tracktest-started",
            ("target", target),
            ("trackId", trackId),
            ("duration", durationSec)));
    }
}
