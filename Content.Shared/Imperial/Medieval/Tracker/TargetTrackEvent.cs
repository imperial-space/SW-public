using System;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Tracker;

[Serializable, NetSerializable]
public sealed class TargetTrackEvent : EntityEventArgs
{
    public string TrackId;
    public MapCoordinates TargetMapCoordinates;
    public NetEntity? TargetEntity;
    public Color ArrowColor;
    public TimeSpan Duration;
    public bool ResetTimer;
    public bool Remove;

    public TargetTrackEvent(
        MapCoordinates targetMapCoordinates,
        Color arrowColor,
        TimeSpan duration,
        NetEntity? targetEntity = null,
        bool resetTimer = true,
        string trackId = "default",
        bool remove = false)
    {
        TrackId = trackId;
        TargetMapCoordinates = targetMapCoordinates;
        ArrowColor = arrowColor;
        Duration = duration;
        TargetEntity = targetEntity;
        ResetTimer = resetTimer;
        Remove = remove;
    }
}
