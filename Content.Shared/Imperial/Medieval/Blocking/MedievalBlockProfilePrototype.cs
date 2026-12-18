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

    [DataField] public float MovementMultiplier = 1f;
    [DataField] public float TurningMultiplier = 1f;
    [DataField] public float Window = 0.8f;

    /// <summary>Seconds after the active window before the next active block can start.</summary>
    [DataField] public float Cooldown = 1f;

    [DataField] public float ArcDegrees = 180f;

    [DataField] public bool StanceBlocksMovement;
    [DataField] public float ActiveResistanceMultiplier = 1f;
    [DataField] public float ResistanceCap = 1f;
}
