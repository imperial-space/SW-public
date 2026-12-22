using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;

/// <summary>Maximum restricted turning speed in degrees per second.</summary>
[Prototype("npcCombatTurningPreset")]
public sealed partial class NpcCombatTurningPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float MaxTurnSpeed;
}

/// <summary>Preferred minimum and maximum engagement distance as fractions of attack reach.</summary>
[Prototype("npcEngagementPreset")]
public sealed partial class NpcEngagementPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float MinimumRangeMultiplier;

    [DataField(required: true)]
    public float MaximumRangeMultiplier;
}

/// <summary>Chance of individual flanking at an eligible approach decision.</summary>
[Prototype("npcFlankingPreset")]
public sealed partial class NpcFlankingPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Whether this preset allows flanking, including shield bonuses.</summary>
    [DataField]
    public bool Enabled = true;

    [DataField(required: true)]
    public float Chance;
}
/// <summary>Maximum additional distance beyond preferred maximum engagement range, in tiles.</summary>
[Prototype("npcRetreatDistancePreset")]
public sealed partial class NpcRetreatDistancePresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Distance;
}
/// <summary>Recovery retreat probability and fraction of recovery available for retreat.</summary>
[Prototype("npcRetreatPreset")]
public sealed partial class NpcRetreatPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Chance;

    [DataField(required: true)]
    public float RecoveryFraction;
}

/// <summary>Normal and heavy movement slowdown fractions during windup.</summary>
[Prototype("npcWindupMovementPreset")]
public sealed partial class NpcWindupMovementPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float NormalPenalty;

    [DataField(required: true)]
    public float HeavyPenalty;
}
