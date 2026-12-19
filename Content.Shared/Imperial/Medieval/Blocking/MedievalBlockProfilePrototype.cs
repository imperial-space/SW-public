using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>Resistances and movement settings for a weapon block or shield guard.</summary>
[Prototype("medievalBlockProfile")]
public sealed partial class MedievalBlockProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField] public int SelectionPriority;

    [DataField] public float BruteResistance;
    [DataField] public float ElementalResistance;
    [DataField] public float ExplosionResistance;
    [DataField] public float PoiseResistance;

    /// <summary>Maximum character Guard Power with this blocking preset.</summary>
    [DataField] public float GuardPower;
    [DataField] public float GuardPowerRecoveryPerSecond = 1f;
    [DataField] public float GuardPowerWeaponDrain = 2f;
    [DataField] public float GuardPowerBreakRecoveryFraction = 1f;

    // Shield guard settings. Passive drain is per second outside stance.
    [DataField] public float GuardPowerPassiveDrain = 0.5f;
    [DataField] public float GuardPowerActiveHitCostMultiplier = 0.5f;
    [DataField] public float GuardPowerPassiveHitCostMultiplier = 1f;
    [DataField] public float GuardPowerBreakPoisePenalty = 0.25f;
    [DataField] public float OutsideStanceMovementPenaltyMultiplier = 0.5f;

    [DataField] public float MovementMultiplier = 1f;
    [DataField] public float TurningMultiplier = 1f;
    // Player timing in seconds. Reuse is measured from the start of the block.
    [DataField] public float RegularDuration = 0.6f;
    [DataField] public float ReuseInterval = 1.8f;
    [DataField] public float HastyDurationMultiplier = 0.75f;
    [DataField] public float HastyEffectMultiplier = 0.5f;

    // NPC timing.
    [DataField] public float Window = 0.8f;

    /// <summary>Seconds after the active window before the next active block can start.</summary>
    [DataField] public float Cooldown = 1f;

    [DataField] public float ArcDegrees = 180f;

    [DataField] public bool StanceBlocksMovement;
    [DataField] public float ActiveResistanceMultiplier = 1f;
    [DataField] public float ResistanceCap = 1f;
}
