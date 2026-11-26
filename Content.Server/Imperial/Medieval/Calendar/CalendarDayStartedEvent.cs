using System;
using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Calendar;

public readonly record struct CalendarSpawnedEntityInfo(
    EntityUid Entity,
    EntProtoId Prototype,
    string MarkerId,
    string? PredictionKey,
    int? SectorId,
    string? MarkerDisplayName);

public sealed class CalendarEventStartedEvent : EntityEventArgs
{
    public int DayNumber { get; }
    public ProtoId<CalendarEventPrototype> EventId { get; }
    public CalendarEventPrototype Prototype { get; }
    public IReadOnlyList<CalendarSpawnedEntityInfo> SpawnedEntities { get; }

    public CalendarEventStartedEvent(
        int dayNumber,
        ProtoId<CalendarEventPrototype> eventId,
        CalendarEventPrototype prototype,
        IReadOnlyList<CalendarSpawnedEntityInfo>? spawnedEntities = null)
    {
        DayNumber = dayNumber;
        EventId = eventId;
        Prototype = prototype;
        SpawnedEntities = spawnedEntities ?? Array.Empty<CalendarSpawnedEntityInfo>();
    }
}

public sealed class CollectCalendarModeTagsEvent : EntityEventArgs
{
    public HashSet<string> Tags { get; }

    public CollectCalendarModeTagsEvent(HashSet<string> tags)
    {
        Tags = tags;
    }
}

public sealed class CalendarDecksGeneratedEvent : EntityEventArgs
{
}
