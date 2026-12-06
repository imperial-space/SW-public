using System.IO;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;

[Prototype("npcDamageBudgetPreset")]
public sealed partial class NpcDamageBudgetPresetPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public double DamageBudget;
    [DataField] public float? PlayerStaminaCost;
}

/// <summary>Full sweep angle, in degrees, not half-angle.</summary>
[Prototype("npcAttackArcPreset")]
public sealed partial class NpcAttackArcPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float ArcDegrees;
}

/// <summary>Attack reach in tiles.</summary>
[Prototype("npcAttackRangePreset")]
public sealed partial class NpcAttackRangePresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Range;
}

/// <summary>Visible normal windup and recovery durations; network preparation is independent.</summary>
[Prototype("npcAttackSpeedPreset")]
public sealed partial class NpcAttackSpeedPresetPrototype : IPrototype, ISerializationHooks
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Seconds.</summary>
    [DataField(required: true)]
    public float Windup;

    /// <summary>Seconds.</summary>
    [DataField(required: true)]
    public float Recovery;

    /// <summary>Default heavy speed preset; capped at ExtremelySlow.</summary>
    [DataField(required: true)]
    public ProtoId<NpcAttackSpeedPresetPrototype> NextHeavySpeed;

    void ISerializationHooks.AfterDeserialization()
    {
        const float maxDuration = 30f;
        const float minRecovery = 0.25f;

        Windup = Windup >= 0f ? Math.Min(Windup, maxDuration) : 0f;
        Recovery = Recovery >= minRecovery ? Math.Min(Recovery, maxDuration) : minRecovery;
    }
}

/// <summary>Distribution of health damage across physical damage types and share of the weighted budget assigned to poise.</summary>
[Prototype("npcDamageProfile")]
public sealed partial class NpcDamageProfilePrototype : IPrototype, ISerializationHooks
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Grants ordinary weapon defenses while a player controls the NPC.</summary>
    [DataField] public bool WeaponProfile;

    /// <summary>Fraction of health damage.</summary>
    [DataField(required: true)]
    public float Blunt;

    /// <summary>Fraction of health damage.</summary>
    [DataField(required: true)]
    public float Slash;

    /// <summary>Fraction of health damage.</summary>
    [DataField(required: true)]
    public float Piercing;

    /// <summary>Fraction of the budget converted to poise damage using the attack's poise damage multiplier.</summary>
    [DataField(required: true)]
    public float PoiseShare;

    void ISerializationHooks.AfterDeserialization()
    {
        const float shareTolerance = 0.000001f;
        var physicalShare = Blunt + Slash + Piercing;
        if (!IsValidShare(Blunt) || !IsValidShare(Slash) || !IsValidShare(Piercing) ||
            MathF.Abs(physicalShare - 1f) > shareTolerance)
        {
            throw new InvalidDataException(
                $"NPC damage profile '{ID}' requires physical shares from 0 to 1 totaling 1. Blunt: {Blunt}, Slash: {Slash}, Piercing: {Piercing}, total: {physicalShare}.");
        }

        if (!IsValidShare(PoiseShare))
        {
            throw new InvalidDataException(
                $"NPC damage profile '{ID}' requires a poiseShare from 0 to 1. Received {PoiseShare}.");
        }
    }

    private static bool IsValidShare(float share) => share is >= 0f and <= 1f;
}

/// <summary>Base heavy attack chance and optional guaranteed attack number.</summary>
[Prototype("npcHeavyChancePreset")]
public sealed partial class NpcHeavyChancePresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float BaseChance;

    /// <summary>Guarantee a heavy after this number minus one executed normal attacks; null disables guarantee.</summary>
    [DataField]
    public int? GuaranteedOn;
}

/// <summary>Multiplier applied to the entire weighted heavy attack budget.</summary>
[Prototype("npcHeavyDamagePreset")]
public sealed partial class NpcHeavyDamagePresetPrototype : IPrototype, ISerializationHooks
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Multiplier;

    void ISerializationHooks.AfterDeserialization()
    {
        const float maxMultiplier = 100f;
        Multiplier = Multiplier >= 0f ? Math.Min(Multiplier, maxMultiplier) : 0f;
    }
}
