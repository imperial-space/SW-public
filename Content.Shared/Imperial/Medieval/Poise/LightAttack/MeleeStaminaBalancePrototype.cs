using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

[Prototype("meleeStaminaBalance")]
public sealed partial class MeleeStaminaBalancePrototype : IPrototype, ISerializationHooks
{
    public static readonly ProtoId<MeleeStaminaBalancePrototype> Default = "Default";

    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)] public float BaseCost;
    [DataField(required: true)] public float LowerExponent;
    [DataField(required: true)] public float UpperExponent;
    [DataField(required: true)] public float RoundingIncrement;

    [DataField(required: true)] public float HealthDamageWeight;
    [DataField(required: true)] public float PoiseDamageWeight;
    [DataField(required: true)] public float AttackCycleWeight;
    [DataField(required: true)] public float ReachWeight;
    [DataField(required: true)] public float ArmorPiercingWeight;
    [DataField(required: true)] public float LightMobilityWeight;
    [DataField(required: true)] public float ChargeMobilityWeight;

    [DataField(required: true)] public float ReferenceHealthDamage;
    [DataField(required: true)] public float ReferencePoiseDamage;
    [DataField(required: true)] public float ReferenceAttackCycle;
    [DataField(required: true)] public float ReferenceReach;
    [DataField(required: true)] public float ReferenceArmorPiercing;
    [DataField(required: true)] public float ReferenceChargeMobility;

    [DataField(required: true)] public float ChargedScoreMultiplier;
    [DataField(required: true)] public float TierDiscount;
    [DataField(required: true)] public float UpperTierDiscount;
    [DataField(required: true)] public int TierDiscountBreakpoint;
    [DataField(required: true)] public int MinMaterialTier;
    [DataField(required: true)] public int MaxMaterialTier;
    [DataField(required: true)] public int MaxTier;

    void ISerializationHooks.AfterDeserialization()
    {
        ValidatePositive(BaseCost, nameof(BaseCost));
        ValidatePositive(LowerExponent, nameof(LowerExponent));
        ValidatePositive(UpperExponent, nameof(UpperExponent));
        ValidatePositive(RoundingIncrement, nameof(RoundingIncrement));
        ValidatePositive(ReferenceHealthDamage, nameof(ReferenceHealthDamage));
        ValidatePositive(ReferencePoiseDamage, nameof(ReferencePoiseDamage));
        ValidatePositive(ReferenceAttackCycle, nameof(ReferenceAttackCycle));
        ValidatePositive(ReferenceReach, nameof(ReferenceReach));
        ValidatePositive(ReferenceArmorPiercing, nameof(ReferenceArmorPiercing));
        ValidatePositive(ReferenceChargeMobility, nameof(ReferenceChargeMobility));
        ValidatePositive(ChargedScoreMultiplier, nameof(ChargedScoreMultiplier));

        ValidateFraction(HealthDamageWeight, nameof(HealthDamageWeight));
        ValidateFraction(PoiseDamageWeight, nameof(PoiseDamageWeight));
        ValidateFraction(AttackCycleWeight, nameof(AttackCycleWeight));
        ValidateFraction(ReachWeight, nameof(ReachWeight));
        ValidateFraction(ArmorPiercingWeight, nameof(ArmorPiercingWeight));
        ValidateFraction(LightMobilityWeight, nameof(LightMobilityWeight));
        ValidateFraction(ChargeMobilityWeight, nameof(ChargeMobilityWeight));
        ValidateFraction(TierDiscount, nameof(TierDiscount), allowOne: false);
        ValidateFraction(UpperTierDiscount, nameof(UpperTierDiscount), allowOne: false);

        if (HealthDamageWeight + PoiseDamageWeight + AttackCycleWeight <= 0f)
            throw new InvalidOperationException($"meleeStaminaBalance '{ID}' requires a positive primary weight.");
        if (MinMaterialTier < 1 || MaxMaterialTier < MinMaterialTier || MaxTier < MaxMaterialTier)
            throw new InvalidOperationException($"meleeStaminaBalance '{ID}' has invalid material tier bounds.");
        if (TierDiscountBreakpoint < MinMaterialTier || TierDiscountBreakpoint > MaxTier)
            throw new InvalidOperationException($"meleeStaminaBalance '{ID}' has a breakpoint outside its tier bounds.");
    }

    private void ValidatePositive(float value, string field)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new InvalidOperationException($"meleeStaminaBalance '{ID}' requires positive, finite {field}.");
    }

    private void ValidateFraction(float value, string field, bool allowOne = true)
    {
        if (!(value is >= 0f and <= 1f) || (!allowOne && value == 1f))
            throw new InvalidOperationException($"meleeStaminaBalance '{ID}' has an out-of-range {field}: {value}.");
    }
}
