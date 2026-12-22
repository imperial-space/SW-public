using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Diet;

[Prototype("medievalDietProfile")]
public sealed partial class MedievalDietProfilePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public List<ProtoId<MedievalFoodGroupPrototype>> AllowedGroups = new();

    [DataField]
    public List<float> LevelFillThresholds = new();

    [DataField]
    public List<ProtoId<MedievalFoodGroupPrototype>> NativeGroups = new();

    [DataField]
    public List<EntProtoId> NativeFoods = new();

    [DataField]
    public float NativeFillScale = 1.5f;

    [DataField]
    public float DrainScale = 1f;

    [DataField]
    public Dictionary<ProtoId<MedievalFoodGroupPrototype>, float> GroupDrainScales = new();

    [DataField]
    public Dictionary<ProtoId<MedievalFoodGroupPrototype>, List<ProtoId<ReagentPrototype>>> ExtraReagents = new();

    [DataField]
    public Dictionary<ProtoId<MedievalFoodGroupPrototype>, Dictionary<MedievalDietBonus, List<float>>> ExtraBonuses = new();

    public bool Allows(ProtoId<MedievalFoodGroupPrototype> group)
        => AllowedGroups.Count == 0 || AllowedGroups.Contains(group);

    public float GetMinFill(int level, float fallback)
        => LevelFillThresholds.Count == 0 ? fallback :
            LevelFillThresholds[Math.Clamp(level - 1, 0, LevelFillThresholds.Count - 1)];

    public float GetExtraBonus(ProtoId<MedievalFoodGroupPrototype> group, MedievalDietBonus bonus, int level)
    {
        if (level <= 0 || !ExtraBonuses.TryGetValue(group, out var bonuses) ||
            !bonuses.TryGetValue(bonus, out var values) || values.Count == 0)
            return 0f;

        return values[Math.Min(level, values.Count) - 1];
    }
}
