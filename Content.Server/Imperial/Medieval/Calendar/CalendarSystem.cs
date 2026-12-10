using System;
using System.Collections.Generic;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.Imperial.DayTime;
using Content.Server.Imperial.Medieval.Sectors;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Shared.Imperial.Medieval.Calendar;

[ByRefEvent]
public record struct CalendarEventAttemptEvent(
    int Cycle,
    ProtoId<CalendarEventPrototype> EventId,
    CalendarEventPrototype Prototype,
    bool? IsNight,
    bool Cancelled = false,
    bool CancelSpawns = false);

[ByRefEvent]
public record struct CalendarSpawnAttemptEvent(
    int Cycle,
    ProtoId<CalendarEventPrototype> EventId,
    CalendarEventPrototype Prototype,
    string ConditionId,
    bool? IsNight,
    bool Cancelled = false);

public sealed class CalendarSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ISharedPlayerManager _playerManager = default!;
    [Dependency] private readonly GameTicker _gameTicker = default!;
    [Dependency] private readonly MedievalSectorSystem _sectors = default!;

    public const int DayStageNumber = 1;
    public const int NightStageNumber = 6;

    public const string DayTag = "Day";
    public const string NightTag = "Night";

    public const int TargetDaysCount = 12;

    private const int MandatoryPlacementAttempts = 16;

    private int _curCycle;
    private bool _decksInitialized;

    private readonly List<ProtoId<CalendarEventPrototype>> _dayDeck = new();
    private readonly List<ProtoId<CalendarEventPrototype>> _nightDeck = new();

    private readonly Dictionary<int, PlannedCalendarSlot> _dayPlans = new();
    private readonly Dictionary<int, PlannedCalendarSlot> _nightPlans = new();

    private readonly HashSet<string> _knownModeTags = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeModeTags = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ProtoId<CalendarEventPrototype>> DayDeck => _dayDeck;
    public IReadOnlyList<ProtoId<CalendarEventPrototype>> NightDeck => _nightDeck;
    public IReadOnlySet<string> ActiveModeTags => _activeModeTags;
    public int CurrentCycle => _curCycle;

    private sealed class PlannedCalendarSlot
    {
        public ProtoId<CalendarEventPrototype> EventId;
        public List<PlannedSpawnGroup> Groups = new();
    }

    private sealed class PlannedSpawnGroup
    {
        public EntProtoId Prototype;
        public string MarkerId = string.Empty;
        public int Amount;
        public bool IsGlobal;
        public string? PredictionKey;
        public List<PlannedMarkerPoint> Points = new();
    }

    private readonly record struct PlannedMarkerPoint(
        EntityUid MarkerUid,
        EntityCoordinates FallbackCoordinates,
        int? SectorId,
        string DisplayName,
        string SectorName,
        string Description);

    public override void Initialize()
    {
        base.Initialize();

        RebuildKnownModeTags();

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
        SubscribeLocalEvent<DayCycleStageChangedEvent>(OnDayCycleChanged);
        SubscribeLocalEvent<RoundStartedEvent>(OnRoundStart);
        SubscribeLocalEvent<DayCycleFinishedEvent>(OnNewDayCycle);
        SubscribeLocalEvent<CalendarRuleTagsComponent, GameRuleStartedEvent>(OnCalendarRuleStarted);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            RebuildKnownModeTags();
    }

    private void RebuildKnownModeTags()
    {
        _knownModeTags.Clear();

        foreach (var entProto in _prototype.EnumeratePrototypes<EntityPrototype>())
        {
            if (!entProto.TryGetComponent<CalendarRuleTagsComponent>(out var ruleTags, EntityManager.ComponentFactory))
                continue;

            foreach (var tag in ruleTags.Tags)
            {
                _knownModeTags.Add(tag);
            }
        }
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _curCycle = 0;
        _decksInitialized = false;
        _activeModeTags.Clear();
        _dayDeck.Clear();
        _nightDeck.Clear();
        _dayPlans.Clear();
        _nightPlans.Clear();
    }

    private void OnCalendarRuleStarted(EntityUid uid, CalendarRuleTagsComponent comp, ref GameRuleStartedEvent args)
    {
        if (comp.Tags.Count == 0)
            return;

        var addedAny = false;
        foreach (var tag in comp.Tags)
        {
            _knownModeTags.Add(tag);
            if (_activeModeTags.Add(tag))
                addedAny = true;
        }

        if (addedAny && _decksInitialized)
            RegenerateRemainingDecks();
    }

    public bool HasActiveModeTag(string tag)
    {
        return _activeModeTags.Contains(tag);
    }

    public void AddModeTag(string tag, bool regenerateDecks = true)
    {
        _knownModeTags.Add(tag);
        if (_activeModeTags.Add(tag) && regenerateDecks && _decksInitialized)
            RegenerateRemainingDecks();
    }

    public void RemoveModeTag(string tag, bool regenerateDecks = true)
    {
        if (_activeModeTags.Remove(tag) && regenerateDecks && _decksInitialized)
            RegenerateRemainingDecks();
    }

    private void OnRoundStart(RoundStartedEvent args)
    {
        _curCycle = 0;
        InitializeCalendarDecks();

        if (_dayDeck.Count > 0)
            TriggerDayStageNotification(_dayDeck[0], isNight: false, slotIndex: 0);
        else
            TriggerDayStageNotification("DefaultCalendarEvent");
    }

    private void CollectActiveModeTags()
    {
        _activeModeTags.Clear();

        var ruleQuery = EntityQueryEnumerator<CalendarRuleTagsComponent, GameRuleComponent>();
        while (ruleQuery.MoveNext(out var uid, out var ruleTags, out var gameRule))
        {
            if (!_gameTicker.IsGameRuleActive(uid, gameRule))
                continue;

            foreach (var tag in ruleTags.Tags)
            {
                _knownModeTags.Add(tag);
                _activeModeTags.Add(tag);
            }
        }

        var collectEv = new CollectCalendarModeTagsEvent(_activeModeTags);
        RaiseLocalEvent(collectEv);

        foreach (var tag in collectEv.Tags)
        {
            _knownModeTags.Add(tag);
        }
    }

    private void InitializeCalendarDecks()
    {
        CollectActiveModeTags();

        GenerateDeck(_dayDeck, 0, DayTag, "DefaultCalendarEvent");
        GenerateDeck(_nightDeck, 0, NightTag, "DefaultCalendarNightEvent");
        RebuildPredictionsFrom(_dayDeck, _dayPlans, 0);
        RebuildPredictionsFrom(_nightDeck, _nightPlans, 0);
        _decksInitialized = true;

        RaiseLocalEvent(new CalendarDecksGeneratedEvent());
    }

    private void RegenerateRemainingDecks()
    {
        var dayStartIndex = Math.Clamp(_curCycle + 1, 0, TargetDaysCount);
        var nightStartIndex = Math.Clamp(_curCycle, 0, TargetDaysCount);

        GenerateDeck(_dayDeck, dayStartIndex, DayTag, "DefaultCalendarEvent");
        GenerateDeck(_nightDeck, nightStartIndex, NightTag, "DefaultCalendarNightEvent");
        RebuildPredictionsFrom(_dayDeck, _dayPlans, dayStartIndex);
        RebuildPredictionsFrom(_nightDeck, _nightPlans, nightStartIndex);

        RaiseLocalEvent(new CalendarDecksGeneratedEvent());
    }

    public void RebuildDecksAndPredictions(bool remainingOnly = false)
    {
        CollectActiveModeTags();

        var dayStartIndex = remainingOnly ? Math.Clamp(_curCycle + 1, 0, TargetDaysCount) : 0;
        var nightStartIndex = remainingOnly ? Math.Clamp(_curCycle, 0, TargetDaysCount) : 0;

        GenerateDeck(_dayDeck, dayStartIndex, DayTag, "DefaultCalendarEvent");
        GenerateDeck(_nightDeck, nightStartIndex, NightTag, "DefaultCalendarNightEvent");

        RebuildPredictionsFrom(_dayDeck, _dayPlans, dayStartIndex);
        RebuildPredictionsFrom(_nightDeck, _nightPlans, nightStartIndex);

        _decksInitialized = true;

        RaiseLocalEvent(new CalendarDecksGeneratedEvent());
    }

    public void SetOverrideEvent(int dayNumber, ProtoId<CalendarEventPrototype> eventId, bool isNight = false)
    {
        var index = dayNumber - 1;

        if (isNight)
        {
            if (index >= 0 && index < _nightDeck.Count)
            {
                _nightDeck[index] = eventId;
                RebuildSingleSlotPrediction(_nightPlans, index, eventId);
            }
        }
        else
        {
            if (index >= 0 && index < _dayDeck.Count)
            {
                _dayDeck[index] = eventId;
                RebuildSingleSlotPrediction(_dayPlans, index, eventId);
            }
        }
    }

    public Dictionary<int, CalendarSlotPredictionData> BuildDeckPredictions(bool isNight)
    {
        var result = new Dictionary<int, CalendarSlotPredictionData>();
        var plans = isNight ? _nightPlans : _dayPlans;

        foreach (var (index, plan) in plans)
        {
            if (!_prototype.TryIndex(plan.EventId, out var proto) ||
                string.IsNullOrWhiteSpace(proto.PredictionText))
            {
                continue;
            }

            var text = FormatPredictionText(proto, plan);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var viewers = proto.PredictionViewerComponents.Count > 0
                ? new List<string>(proto.PredictionViewerComponents)
                : new List<string>();

            result[index] = new CalendarSlotPredictionData(text, viewers);
        }

        return result;
    }

    private void RebuildPredictionsFrom(
        List<ProtoId<CalendarEventPrototype>> deck,
        Dictionary<int, PlannedCalendarSlot> plans,
        int startIndex)
    {
        for (var i = startIndex; i < TargetDaysCount + 16; i++)
        {
            plans.Remove(i);
        }

        for (var i = startIndex; i < deck.Count; i++)
        {
            RebuildSingleSlotPrediction(plans, i, deck[i]);
        }
    }

    private void RebuildSingleSlotPrediction(
        Dictionary<int, PlannedCalendarSlot> plans,
        int index,
        ProtoId<CalendarEventPrototype> eventId)
    {
        plans.Remove(index);

        if (!_prototype.TryIndex(eventId, out var proto) || proto.Spawns == null || proto.Spawns.Count == 0)
            return;

        plans[index] = BuildPlanForPrototype(proto);
    }

    private PlannedCalendarSlot BuildPlanForPrototype(CalendarEventPrototype proto)
    {
        var plan = new PlannedCalendarSlot { EventId = proto.ID };
        if (proto.Spawns == null || proto.Spawns.Count == 0)
            return plan;

        var markersById = CollectMarkersById();
        var usedSectorsByGroup = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (entProto, entries) in proto.Spawns)
        {
            foreach (var entry in entries)
            {
                if (entry.Amount <= 0)
                    continue;

                if (string.IsNullOrWhiteSpace(entry.Marker) ||
                    entry.Marker.Equals("Global", StringComparison.OrdinalIgnoreCase))
                {
                    plan.Groups.Add(new PlannedSpawnGroup
                    {
                        Prototype = entProto,
                        MarkerId = entry.Marker,
                        Amount = entry.Amount,
                        IsGlobal = true,
                        PredictionKey = entry.PredictionKey
                    });
                    continue;
                }

                var group = new PlannedSpawnGroup
                {
                    Prototype = entProto,
                    MarkerId = entry.Marker,
                    Amount = entry.Amount,
                    IsGlobal = false,
                    PredictionKey = entry.PredictionKey
                };

                if (markersById.TryGetValue(entry.Marker, out var allCandidates) && allCandidates.Count > 0)
                {
                    HashSet<int>? usedSectors = null;
                    if (!string.IsNullOrWhiteSpace(entry.UniqueSectorGroup) &&
                        !usedSectorsByGroup.TryGetValue(entry.UniqueSectorGroup, out usedSectors))
                    {
                        usedSectors = new HashSet<int>();
                        usedSectorsByGroup[entry.UniqueSectorGroup] = usedSectors;
                    }

                    var filtered = new List<PlannedMarkerPoint>(allCandidates.Count);
                    foreach (var candidate in allCandidates)
                    {
                        if (usedSectors != null && candidate.SectorId.HasValue && usedSectors.Contains(candidate.SectorId.Value))
                            continue;

                        filtered.Add(candidate);
                    }

                    var sourcePool = filtered.Count > 0 ? filtered : allCandidates;

                    if (entry.MaxMarkers > 0 && sourcePool.Count > entry.MaxMarkers)
                    {
                        var shuffled = new List<PlannedMarkerPoint>(sourcePool);
                        _random.Shuffle(shuffled);

                        for (var i = 0; i < entry.MaxMarkers; i++)
                        {
                            var picked = shuffled[i];
                            group.Points.Add(picked);
                            if (usedSectors != null && picked.SectorId.HasValue)
                                usedSectors.Add(picked.SectorId.Value);
                        }
                    }
                    else
                    {
                        foreach (var picked in sourcePool)
                        {
                            group.Points.Add(picked);
                            if (usedSectors != null && picked.SectorId.HasValue)
                                usedSectors.Add(picked.SectorId.Value);
                        }
                    }
                }

                plan.Groups.Add(group);
            }
        }

        return plan;
    }

    private Dictionary<string, List<PlannedMarkerPoint>> CollectMarkersById()
    {
        var result = new Dictionary<string, List<PlannedMarkerPoint>>(StringComparer.OrdinalIgnoreCase);

        var query = EntityQueryEnumerator<CalendarSpawnMarkerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var marker, out var xform))
        {
            if (TerminatingOrDeleted(uid) || string.IsNullOrWhiteSpace(marker.MarkerId))
                continue;

            int? sectorId = null;
            var sectorName = Loc.GetString("medieval-sector-unknown");
            if (_sectors.TryGetEntitySector(uid, out var foundSectorId, out var foundSectorLoc))
            {
                sectorId = foundSectorId;
                if (!string.IsNullOrEmpty(foundSectorLoc))
                    sectorName = Loc.GetString(foundSectorLoc);
            }

            var displayName = !string.IsNullOrWhiteSpace(marker.DisplayName)
                ? Loc.GetString(marker.DisplayName)
                : sectorName;

            var description = !string.IsNullOrWhiteSpace(marker.Description)
                ? Loc.GetString(marker.Description)
                : string.Empty;

            if (!result.TryGetValue(marker.MarkerId, out var list))
            {
                list = new List<PlannedMarkerPoint>();
                result[marker.MarkerId] = list;
            }

            list.Add(new PlannedMarkerPoint(uid, xform.Coordinates, sectorId, displayName, sectorName, description));
        }

        return result;
    }

    private string FormatPredictionText(CalendarEventPrototype proto, PlannedCalendarSlot plan)
    {
        if (string.IsNullOrWhiteSpace(proto.PredictionText))
            return string.Empty;

        var unknown = Loc.GetString("medieval-sector-unknown");
        var locationsByKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var namesByKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var sectorsByKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var descsByKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in plan.Groups)
        {
            if (string.IsNullOrWhiteSpace(group.PredictionKey))
                continue;

            var key = group.PredictionKey;
            if (!locationsByKey.TryGetValue(key, out var locations))
            {
                locations = new List<string>();
                locationsByKey[key] = locations;
                namesByKey[key] = new List<string>();
                sectorsByKey[key] = new List<string>();
                descsByKey[key] = new List<string>();
            }

            foreach (var point in group.Points)
            {
                var location = point.SectorId.HasValue &&
                               !string.Equals(point.DisplayName, point.SectorName, StringComparison.OrdinalIgnoreCase)
                    ? $"{point.DisplayName} ({point.SectorName})"
                    : point.DisplayName;

                locations.Add(location);
                namesByKey[key].Add(point.DisplayName);
                sectorsByKey[key].Add(point.SectorName);
                if (!string.IsNullOrWhiteSpace(point.Description))
                    descsByKey[key].Add(point.Description);
            }
        }

        var args = new List<(string, object)>(locationsByKey.Count * 4);
        foreach (var (key, locations) in locationsByKey)
        {
            var joinedLocations = locations.Count > 0 ? string.Join(", ", locations) : unknown;
            var names = namesByKey[key];
            var joinedNames = names.Count > 0 ? string.Join(", ", names) : unknown;
            var sectors = sectorsByKey[key];
            var joinedSectors = sectors.Count > 0 ? string.Join(", ", sectors) : unknown;
            var descs = descsByKey[key];
            var joinedDescs = descs.Count > 0 ? string.Join("; ", descs) : string.Empty;

            args.Add((key, joinedLocations));
            args.Add(($"{key}Name", joinedNames));
            args.Add(($"{key}Sector", joinedSectors));
            args.Add(($"{key}Desc", joinedDescs));
        }

        return Loc.GetString(proto.PredictionText, args.ToArray());
    }

    private List<CalendarSpawnedEntityInfo> SpawnFromPlan(CalendarEventPrototype proto, PlannedCalendarSlot? plan)
    {
        var spawned = new List<CalendarSpawnedEntityInfo>();
        if (proto.Spawns == null || proto.Spawns.Count == 0)
            return spawned;

        plan ??= BuildPlanForPrototype(proto);

        foreach (var group in plan.Groups)
        {
            if (group.Amount <= 0)
                continue;

            if (group.IsGlobal)
            {
                for (var i = 0; i < group.Amount; i++)
                {
                    var ent = Spawn(group.Prototype, MapCoordinates.Nullspace);
                    spawned.Add(new CalendarSpawnedEntityInfo(ent, group.Prototype, group.MarkerId, group.PredictionKey, null, null));
                }

                continue;
            }

            foreach (var point in group.Points)
            {
                var coords = !TerminatingOrDeleted(point.MarkerUid)
                    ? Transform(point.MarkerUid).Coordinates
                    : point.FallbackCoordinates;

                for (var i = 0; i < group.Amount; i++)
                {
                    var ent = Spawn(group.Prototype, coords);
                    spawned.Add(new CalendarSpawnedEntityInfo(
                        ent,
                        group.Prototype,
                        group.MarkerId,
                        group.PredictionKey,
                        point.SectorId,
                        point.DisplayName));
                }
            }
        }

        return spawned;
    }

    private bool IsEventAllowedForCurrentModes(CalendarEventPrototype proto)
    {
        if (proto.ExcludedTags.Count > 0 && _activeModeTags.Overlaps(proto.ExcludedTags))
            return false;

        var hasModeTag = false;
        var matchesActiveMode = false;

        foreach (var tag in proto.Tags)
        {
            if (!_knownModeTags.Contains(tag))
                continue;

            hasModeTag = true;
            if (_activeModeTags.Contains(tag))
            {
                matchesActiveMode = true;
                break;
            }
        }

        return !hasModeTag || matchesActiveMode;
    }

    private void GenerateDeck(List<ProtoId<CalendarEventPrototype>> deck, int startIndex, string filterTag, string fallbackEventId)
    {
        if (startIndex <= 0)
        {
            deck.Clear();
            startIndex = 0;
        }
        else if (deck.Count > startIndex)
        {
            deck.RemoveRange(startIndex, deck.Count - startIndex);
        }

        startIndex = Math.Min(startIndex, deck.Count);
        if (startIndex >= TargetDaysCount)
            return;

        var pool = new List<CalendarEventPrototype>();
        var playerCount = _playerManager.PlayerCount;

        foreach (var proto in _prototype.EnumeratePrototypes<CalendarEventPrototype>())
        {
            if (proto.Tags.Contains(filterTag) &&
                proto.Weight > 0f &&
                playerCount >= proto.MinPlayers &&
                playerCount <= proto.MaxPlayers &&
                IsEventAllowedForCurrentModes(proto))
            {
                pool.Add(proto);
            }
        }

        if (pool.Count == 0)
        {
            for (var day = startIndex + 1; day <= TargetDaysCount; day++)
            {
                deck.Add(fallbackEventId);
            }

            return;
        }

        var planned = new ProtoId<CalendarEventPrototype>?[TargetDaysCount];
        var counts = new Dictionary<string, int>(pool.Count);

        for (var i = 0; i < startIndex; i++)
        {
            planned[i] = deck[i];
            var existingId = deck[i].Id;
            counts[existingId] = counts.GetValueOrDefault(existingId) + 1;
        }

        PlaceMandatoryEvents(planned, counts, pool, startIndex);

        for (var day = startIndex + 1; day <= TargetDaysCount; day++)
        {
            if (planned[day - 1] != null)
                continue;

            var candidates = pool.FindAll(p =>
                p.MinDay <= day &&
                p.GetWeight(day) > 0f &&
                counts.GetValueOrDefault(p.ID) < p.MaxOccurrences &&
                CanPlaceAtDay(planned, p.ID, day, p.MinOffset));

            if (candidates.Count == 0)
            {
                candidates = pool.FindAll(p =>
                    p.MaxOccurrences >= TargetDaysCount &&
                    p.GetWeight(day) > 0f &&
                    CanPlaceAtDay(planned, p.ID, day, p.MinOffset));
            }

            if (candidates.Count == 0)
            {
                planned[day - 1] = fallbackEventId;
                continue;
            }

            var selected = PickWeightedEvent(candidates, day);
            planned[day - 1] = selected.ID;
            counts[selected.ID] = counts.GetValueOrDefault(selected.ID) + 1;
        }

        for (var i = startIndex; i < TargetDaysCount; i++)
        {
            deck.Add(planned[i] ?? fallbackEventId);
        }
    }

    private void PlaceMandatoryEvents(
        ProtoId<CalendarEventPrototype>?[] planned,
        Dictionary<string, int> counts,
        List<CalendarEventPrototype> pool,
        int startIndex)
    {
        var mandatory = new List<(CalendarEventPrototype Proto, int Needed)>();

        foreach (var proto in pool)
        {
            if (proto.MinOccurrences <= 0)
                continue;

            var targetCount = Math.Min(proto.MinOccurrences, proto.MaxOccurrences);
            var needed = targetCount - counts.GetValueOrDefault(proto.ID);
            if (needed > 0)
                mandatory.Add((proto, needed));
        }

        if (mandatory.Count == 0)
            return;

        _random.Shuffle(mandatory);
        mandatory.Sort((a, b) =>
        {
            var minDayCmp = b.Proto.MinDay.CompareTo(a.Proto.MinDay);
            if (minDayCmp != 0)
                return minDayCmp;

            var offsetCmp = b.Proto.MinOffset.CompareTo(a.Proto.MinOffset);
            if (offsetCmp != 0)
                return offsetCmp;

            return b.Needed.CompareTo(a.Needed);
        });

        var validDays = new List<int>(TargetDaysCount);
        var bestPlacement = new List<int>(TargetDaysCount);
        var currentPlacement = new List<int>(TargetDaysCount);

        foreach (var (proto, needed) in mandatory)
        {
            bestPlacement.Clear();
            var attempts = needed > 1 ? MandatoryPlacementAttempts : 1;

            for (var attempt = 0; attempt < attempts; attempt++)
            {
                currentPlacement.Clear();

                for (var n = 0; n < needed; n++)
                {
                    validDays.Clear();
                    var totalWeight = 0f;

                    for (var day = startIndex + 1; day <= TargetDaysCount; day++)
                    {
                        if (day < proto.MinDay || planned[day - 1] != null)
                            continue;

                        var weight = proto.GetWeight(day);
                        if (weight <= 0f)
                            continue;

                        if (!CanPlaceAtDay(planned, proto.ID, day, proto.MinOffset))
                            continue;

                        validDays.Add(day);
                        totalWeight += weight;
                    }

                    if (validDays.Count == 0 || totalWeight <= 0f)
                        break;

                    var chosenDay = PickWeightedDay(proto, validDays, totalWeight);
                    planned[chosenDay - 1] = proto.ID;
                    currentPlacement.Add(chosenDay);
                }

                if (currentPlacement.Count > bestPlacement.Count)
                {
                    bestPlacement.Clear();
                    bestPlacement.AddRange(currentPlacement);
                }

                foreach (var day in currentPlacement)
                {
                    planned[day - 1] = null;
                }

                if (bestPlacement.Count == needed)
                    break;
            }

            foreach (var day in bestPlacement)
            {
                planned[day - 1] = proto.ID;
            }

            if (bestPlacement.Count > 0)
                counts[proto.ID] = counts.GetValueOrDefault(proto.ID) + bestPlacement.Count;
        }
    }

    private static bool CanPlaceAtDay(
        ProtoId<CalendarEventPrototype>?[] planned,
        string eventId,
        int day,
        int minOffset)
    {
        if (minOffset <= 1)
            return true;

        for (var i = 0; i < planned.Length; i++)
        {
            if (planned[i] is not { } existing || existing.Id != eventId)
                continue;

            var existingDay = i + 1;
            if (Math.Abs(day - existingDay) < minOffset)
                return false;
        }

        return true;
    }

    private int PickWeightedDay(CalendarEventPrototype proto, List<int> days, float totalWeight)
    {
        var roll = _random.NextFloat() * totalWeight;
        var acc = 0f;

        for (var i = 0; i < days.Count; i++)
        {
            acc += proto.GetWeight(days[i]);
            if (roll <= acc)
                return days[i];
        }

        return days[^1];
    }

    private CalendarEventPrototype PickWeightedEvent(List<CalendarEventPrototype> candidates, int day)
    {
        var totalWeight = 0f;
        for (var i = 0; i < candidates.Count; i++)
        {
            totalWeight += candidates[i].GetWeight(day);
        }

        var roll = _random.NextFloat() * totalWeight;
        var acc = 0f;

        for (var i = 0; i < candidates.Count; i++)
        {
            acc += candidates[i].GetWeight(day);
            if (roll <= acc)
                return candidates[i];
        }

        return candidates[^1];
    }

    private void OnDayCycleChanged(ref DayCycleStageChangedEvent args)
    {
        TriggerNextDayStageNotification(args.NextStage);
    }

    private void OnNewDayCycle(ref DayCycleFinishedEvent args)
    {
        _curCycle++;
    }

    public void TriggerNextDayStageNotification(int stageNumber)
    {
        switch (stageNumber)
        {
            case DayStageNumber:
                {
                    if (_dayDeck.Count == 0)
                    {
                        TriggerDayStageNotification("DefaultCalendarEvent");
                        return;
                    }

                    var index = _curCycle % _dayDeck.Count;
                    TriggerDayStageNotification(_dayDeck[index], isNight: false, slotIndex: index);
                    break;
                }

            case NightStageNumber:
                {
                    if (_nightDeck.Count == 0)
                    {
                        TriggerDayStageNotification("DefaultCalendarNightEvent");
                        return;
                    }

                    var index = _curCycle % _nightDeck.Count;
                    TriggerDayStageNotification(_nightDeck[index], isNight: true, slotIndex: index);
                    break;
                }
        }
    }

    public void TriggerDayStageNotification(
        ProtoId<CalendarEventPrototype>? protoId = null,
        bool? isNight = null,
        int? slotIndex = null)
    {
        var id = protoId ?? "DefaultCalendarEvent";

        if (!_prototype.TryIndex(id, out var proto))
            return;

        var attemptEv = new CalendarEventAttemptEvent(_curCycle, id, proto, isNight);
        RaiseLocalEvent(ref attemptEv);
        if (attemptEv.Cancelled)
            return;

        PlannedCalendarSlot? plan = null;
        if (isNight.HasValue && slotIndex.HasValue)
        {
            var plans = isNight.Value ? _nightPlans : _dayPlans;
            if (plans.TryGetValue(slotIndex.Value, out var planned) && planned.EventId == id)
                plan = planned;
        }

        var cancelSpawns = attemptEv.CancelSpawns;
        if (!cancelSpawns && !string.IsNullOrWhiteSpace(proto.SpawnConditionId))
        {
            var spawnAttemptEv = new CalendarSpawnAttemptEvent(
                _curCycle,
                id,
                proto,
                proto.SpawnConditionId,
                isNight);
            RaiseLocalEvent(ref spawnAttemptEv);
            cancelSpawns = spawnAttemptEv.Cancelled;
        }

        var spawned = cancelSpawns
            ? new List<CalendarSpawnedEntityInfo>()
            : SpawnFromPlan(proto, plan);

        RaiseNetworkEvent(new CalendarBroadcastNotificationEvent(id), Filter.Broadcast());
        RaiseLocalEvent(new CalendarEventStartedEvent(_curCycle, id, proto, spawned));
    }
}

[AdminCommand(AdminFlags.VarEdit)]
public sealed class TriggerNextDayCycleCommand : IConsoleCommand
{
    public string Command => "triggernextdaycycle";
    public string Description => Loc.GetString("cmd-trigger-next-day-cycle-desc");
    public string Help => Loc.GetString("cmd-trigger-next-day-cycle-help", ("command", Command));

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("shell-need-exactly-one-argument"));
            shell.WriteLine(Help);
            return;
        }

        if (!int.TryParse(args[0], out var dayCount))
        {
            shell.WriteError(Loc.GetString("shell-argument-must-be-number"));
            return;
        }

        var entSys = IoCManager.Resolve<IEntitySystemManager>();
        var daySystem = entSys.GetEntitySystem<CalendarSystem>();

        daySystem.TriggerNextDayStageNotification(dayCount);
        shell.WriteLine(Loc.GetString("cmd-trigger-next-day-cycle-success", ("days", dayCount)));
    }
}

[AdminCommand(AdminFlags.VarEdit)]
public sealed class RebuildCalendarDeckCommand : IConsoleCommand
{
    public string Command => "rebuildcalendardeck";
    public string Description => Loc.GetString("cmd-rebuild-calendar-deck-desc");
    public string Help => Loc.GetString("cmd-rebuild-calendar-deck-help", ("command", Command));

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var remainingOnly = false;

        if (args.Length > 1)
        {
            shell.WriteError(Loc.GetString("shell-need-between-arguments", ("lower", 0), ("upper", 1)));
            shell.WriteLine(Help);
            return;
        }

        if (args.Length == 1 && !bool.TryParse(args[0], out remainingOnly))
        {
            shell.WriteError(Loc.GetString("shell-argument-must-be-bool"));
            return;
        }

        var entSys = IoCManager.Resolve<IEntitySystemManager>();
        var calendarSystem = entSys.GetEntitySystem<CalendarSystem>();

        calendarSystem.RebuildDecksAndPredictions(remainingOnly);
        shell.WriteLine(Loc.GetString("cmd-rebuild-calendar-deck-success", ("remainingOnly", remainingOnly)));
    }
}
