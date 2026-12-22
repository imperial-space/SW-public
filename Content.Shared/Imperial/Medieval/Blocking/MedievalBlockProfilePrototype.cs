using Robust.Shared.Prototypes;
using Robust.Shared.ViewVariables;

namespace Content.Shared.Imperial.Medieval.Blocking;

/// <summary>Resistances and movement settings for a weapon block or shield guard.</summary>
[Prototype("medievalBlockProfile")]
public sealed partial class MedievalBlockProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField, ViewVariables(VVAccess.ReadWrite)] public int SelectionPriority;

    [DataField, ViewVariables(VVAccess.ReadWrite)] public float BruteResistance;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float ElementalResistance;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float ExplosionResistance;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float PoiseResistance;

    /// <summary>Maximum character Guard Power with this blocking preset.</summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPower;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerRecoveryPerSecond = 1f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerWeaponDrain = 2f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerBreakRecoveryFraction = 1f;

    // Shield guard settings. Passive drain is per second outside stance.
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerPassiveDrain = 0.5f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerActiveHitCostMultiplier = 0.5f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerPassiveHitCostMultiplier = 1f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float GuardPowerBreakPoisePenalty = 0.25f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float OutsideStanceMovementPenaltyMultiplier = 0.5f;

    [DataField, ViewVariables(VVAccess.ReadWrite)] public float MovementMultiplier = 1f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float TurningMultiplier = 1f;
    // Player timing in seconds. Reuse is measured from the start of the block.
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float RegularDuration = 0.6f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float ReuseInterval = 1.8f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float HastyDurationMultiplier = 0.75f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float HastyEffectMultiplier = 0.5f;

    // NPC timing.
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float Window = 0.8f;

    /// <summary>Seconds after the active window before the next active block can start.</summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float Cooldown = 1f;

    [DataField, ViewVariables(VVAccess.ReadWrite)] public float ArcDegrees = 180f;

    [DataField, ViewVariables(VVAccess.ReadWrite)] public bool StanceBlocksMovement;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float ActiveResistanceMultiplier = 1f;
    [DataField, ViewVariables(VVAccess.ReadWrite)] public float ResistanceCap = 1f;
}
