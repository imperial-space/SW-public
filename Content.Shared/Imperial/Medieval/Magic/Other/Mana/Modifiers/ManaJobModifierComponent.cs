namespace Content.Shared.Imperial.Medieval.Magic.Mana;

[RegisterComponent]
public sealed partial class ManaJobModifierComponent : Component
{
    [DataField] public float RegenJobModifier = 1f;
    [DataField] public float MaxManaJobModifier = 1f;
    [DataField] public float EquipmentRegenModifier = 1f;
    [DataField] public float EquipmentMaxManaModifier = 1f;
    [DataField] public float OverallRegenMultiplier = 1f;
}
