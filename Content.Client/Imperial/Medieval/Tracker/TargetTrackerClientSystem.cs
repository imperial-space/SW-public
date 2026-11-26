using System;
using System.Collections.Generic;
using Content.Shared.Imperial.Medieval.Tracker;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Tracker;

public sealed class TargetTrackerClientSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    [Dependency] private readonly IPlayerManager _playerMan = default!;
    [Dependency] private readonly IResourceCache _resCache = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private TargetTrackerOverlay _overlay = default!;

    private readonly Dictionary<string, TrackEntry> _tracks = new();
    private readonly List<string> _expiredTracks = new();

    private sealed class TrackEntry
    {
        public MapCoordinates LastMapCoordinates;
        public NetEntity? TargetEntity;
        public Color ArrowColor;
        public TimeSpan EndTime;
    }

    public readonly record struct ResolvedTrack(MapCoordinates Target, Color Color, float Alpha);

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new TargetTrackerOverlay(this, EntityManager, _playerMan, _resCache);
        _overlayMan.AddOverlay(_overlay);

        SubscribeNetworkEvent<TargetTrackEvent>(OnTrackTarget);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnLocalPlayerDetached);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _tracks.Clear();
        _overlayMan.RemoveOverlay(_overlay);
    }

    private void OnLocalPlayerDetached(LocalPlayerDetachedEvent args)
    {
        _tracks.Clear();
    }

    private void OnTrackTarget(TargetTrackEvent ev)
    {
        if (ev.Remove || ev.Duration <= TimeSpan.Zero)
        {
            if (string.IsNullOrEmpty(ev.TrackId))
                _tracks.Clear();
            else
                _tracks.Remove(ev.TrackId);

            return;
        }

        var trackId = string.IsNullOrEmpty(ev.TrackId) ? "default" : ev.TrackId;
        if (!_tracks.TryGetValue(trackId, out var entry))
        {
            entry = new TrackEntry
            {
                EndTime = _timing.CurTime + ev.Duration
            };
            _tracks[trackId] = entry;
        }
        else if (ev.ResetTimer || _timing.CurTime >= entry.EndTime)
        {
            entry.EndTime = _timing.CurTime + ev.Duration;
        }

        entry.LastMapCoordinates = ev.TargetMapCoordinates;
        entry.TargetEntity = ev.TargetEntity;
        entry.ArrowColor = ev.ArrowColor;
    }

    public void GetActiveTracks(List<ResolvedTrack> results)
    {
        results.Clear();
        if (_tracks.Count == 0)
            return;

        _expiredTracks.Clear();
        var curTime = _timing.CurTime;

        foreach (var (trackId, entry) in _tracks)
        {
            if (curTime >= entry.EndTime)
            {
                _expiredTracks.Add(trackId);
                continue;
            }

            MapCoordinates target;
            if (entry.TargetEntity != null &&
                TryGetEntity(entry.TargetEntity.Value, out var localUid) &&
                TryComp<TransformComponent>(localUid, out var targetXform) &&
                targetXform.MapID != MapId.Nullspace)
            {
                target = _transform.GetMapCoordinates(localUid.Value, targetXform);
            }
            else if (entry.LastMapCoordinates.MapId != MapId.Nullspace)
            {
                target = entry.LastMapCoordinates;
            }
            else
            {
                continue;
            }

            var timeLeft = (entry.EndTime - curTime).TotalSeconds;
            var alpha = Math.Clamp((float)(timeLeft / 1.5), 0f, 1f);
            results.Add(new ResolvedTrack(target, entry.ArrowColor, alpha));
        }

        foreach (var trackId in _expiredTracks)
        {
            _tracks.Remove(trackId);
        }
    }
}
