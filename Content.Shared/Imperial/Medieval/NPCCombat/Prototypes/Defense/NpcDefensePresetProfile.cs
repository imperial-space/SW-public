using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;

/// <summary>NPC active block resistance fractions; independent from player block profiles.</summary>
[Prototype("npcActiveBlockProfile")]
public sealed partial class NpcActiveBlockProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float PhysicalResistance;

    [DataField(required: true)]
    public float PoiseResistance;

    /// <summary>Optional active-block-specific turning slowdown; only Medium is assigned in the design.</summary>
    [DataField]
    public float? TurningPenalty;
}

/// <summary>Biological resistance fractions; no tier scaling or poise modifier.</summary>
[Prototype("npcBiologicalResistanceProfile")]
public sealed partial class NpcBiologicalResistanceProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Poison;

    [DataField(required: true)]
    public float Bloodloss;

    [DataField(required: true)]
    public float Asphyxiation;

    [DataField(required: true)]
    public float Cellular;
}

/// <summary>Shared adaptive active block and parry activation chances.</summary>
[Prototype("npcDefensiveChancePreset")]
public sealed partial class NpcDefensiveChancePresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float BaseChance;

    [DataField(required: true)]
    public float MaximumChance;

    [DataField(required: true)]
    public float ChanceIncreasePerHit;

    [DataField]
    public TimeSpan ChanceDecayDelay = TimeSpan.FromSeconds(3);

    [DataField]
    public float ChanceDecayPerSecond = 0.05f;
}

/// <summary>Independent explosion resistance fractions before and during poise break.</summary>
[Prototype("npcExplosionResistanceProfile")]
public sealed partial class NpcExplosionResistanceProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Resistance;

    [DataField(required: true)]
    public float BrokenResistance;
}

/// <summary>Base magical resistance fractions and designated optional immunity.</summary>
[Prototype("npcMagicalResistanceProfile")]
public sealed partial class NpcMagicalResistanceProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Heat;

    [DataField(required: true)]
    public float Cold;

    [DataField(required: true)]
    public float Shock;

    [DataField(required: true)]
    public float Caustic;

    [DataField(required: true)]
    public float Radiation;

    /// <summary>Designated type only becomes immune if the NPC enables magical immunity.</summary>
    [DataField]
    public NpcMagicalImmunityStat ImmunityStat = NpcMagicalImmunityStat.None;
}

public enum NpcMagicalImmunityStat
{
    None,
    All,
    Heat,
    Cold,
    Shock,
    Caustic,
    Radiation,
}

/// <summary>Base physical resistance fractions and optional static stat.</summary>
[Prototype("npcPhysicalResistanceProfile")]
public sealed partial class NpcPhysicalResistanceProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float Blunt;

    [DataField(required: true)]
    public float Slash;

    [DataField(required: true)]
    public float Piercing;

    /// <summary>Does not scale with tiers; disabling the weak stat sets this stat to zero.</summary>
    [DataField]
    public NpcPhysicalResistanceStat StaticStat = NpcPhysicalResistanceStat.None;
}

public enum NpcPhysicalResistanceStat
{
    None,
    Blunt,
    Slash,
    Piercing,
}

/// <summary>Shared tier table; physical and magical consumers select a tier independently.</summary>
[Prototype("npcResistanceTier")]
public sealed partial class NpcResistanceTierPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float PhysicalMultiplier;

    [DataField(required: true)]
    public float MagicalMultiplier;

    [DataField]
    public float WeaknessMultiplier = 1f;

    [DataField(required: true)]
    public float IntactPoiseResistance;

    [DataField(required: true)]
    public float BrokenPoiseResistance;
}

/// <summary>NPC sustained shield stance resistance and movement/turning slowdown fractions.</summary>
[Prototype("npcShieldStanceProfile")]
public sealed partial class NpcShieldStanceProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public float PhysicalResistance;

    [DataField(required: true)]
    public float PoiseResistance;

    [DataField(required: true)]
    public float MagicalResistance;

    [DataField(required: true)]
    public float ExplosionResistance;

    [DataField(required: true)]
    public float MovementPenalty;

    [DataField(required: true)]
    public float TurningPenalty;
}
