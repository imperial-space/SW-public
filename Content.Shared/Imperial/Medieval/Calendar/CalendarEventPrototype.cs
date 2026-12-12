using System.Collections.Generic;
using Robust.Shared.Audio;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Calendar;

[Prototype("calendarEvent")]
public sealed partial class CalendarEventPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField("texture")]
    public string Texture { get; set; } = string.Empty;

    [DataField("name")]
    public string Name { get; set; } = string.Empty;

    [DataField("text")]
    public string Text { get; set; } = string.Empty;

    [DataField("predictionText")]
    public LocId? PredictionText { get; private set; }

    /// <summary>
    /// Component names (e.g. "Lycantropy", "Werewolf"). Empty means visible to everyone.
    /// Note: client-side filtering requires listed components to be networked.
    /// </summary>
    [DataField("predictionViewerComponents")]
    public List<string> PredictionViewerComponents { get; private set; } = new();

    [DataField("sound")]
    public SoundSpecifier? Sound { get; set; }

    [DataField("backgroundColor")]
    public Color? BackgroundColor { get; private set; }

    [DataField("tags")]
    public HashSet<string> Tags { get; private set; } = new();

    [DataField("excludedTags")]
    public HashSet<string> ExcludedTags { get; private set; } = new();

    [DataField("weight")]
    public float Weight { get; private set; } = 1.0f;

    [DataField("weightCurve")]
    public CalendarWeightCurve? WeightCurve { get; private set; }

    public float GetWeight(int day)
    {
        return WeightCurve != null ? WeightCurve.Evaluate(day) : Weight;
    }

    [DataField("maxOccurrences")]
    public int MaxOccurrences { get; private set; } = 1;

    [DataField]
    public int MinOccurrences = 0;

    [DataField("minDay")]
    public int MinDay { get; private set; } = 1;

    [DataField("minOffset")]
    public int MinOffset { get; private set; } = 1;

    [DataField("minPlayers")]
    public int MinPlayers { get; private set; } = 0;

    [DataField("maxPlayers")]
    public int MaxPlayers { get; private set; } = int.MaxValue;

    /// <summary>
    /// Optional condition ID checked before spawning entities for this event.
    /// When rejected by a condition handler, the calendar event still triggers without spawning entities.
    /// </summary>
    [DataField("spawnConditionId")]
    public string? SpawnConditionId { get; private set; }

    [DataField("spawns")]
    public Dictionary<EntProtoId, List<CalendarSpawnEntry>>? Spawns { get; private set; }

    [DataDefinition]
    public readonly partial record struct CalendarSpawnEntry
    {
        [DataField("marker", required: true)]
        public string Marker { get; init; } = string.Empty;

        [DataField("amount")]
        public int Amount { get; init; } = 1;

        /// <summary>
        /// 0 or less: spawn at all matching markers. Greater than 0: pick up to N random markers.
        /// </summary>
        [DataField("maxMarkers")]
        public int MaxMarkers { get; init; } = 0;

        /// <summary>
        /// Entries sharing the same group key in one event try to pick markers from different sectors.
        /// </summary>
        [DataField("uniqueSectorGroup")]
        public string? UniqueSectorGroup { get; init; }

        /// <summary>
        /// Key used in predictionText localization: {$key}, {$keySector}, {$keyDesc}.
        /// </summary>
        [DataField("predictionKey")]
        public string? PredictionKey { get; init; }
    }
}

public enum CalendarDayType : byte
{
    Day,
    Night
}
