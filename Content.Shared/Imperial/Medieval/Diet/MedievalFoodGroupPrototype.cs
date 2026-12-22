using Content.Shared.Chemistry.Reagent;
using Content.Shared.Tag;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.Imperial.Medieval.Diet;

[Prototype("medievalFoodGroup")]
public sealed partial class MedievalFoodGroupPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public SpriteSpecifier Icon = default!;

    // whole multiple, the middle of the sprite is enlarged
    [DataField]
    public int IconScale = 1;

    // raises a sprite drawn low on its canvas, in art pixels
    [DataField]
    public int IconLift;

    [DataField]
    public int Order;

    [DataField]
    public List<ProtoId<TagPrototype>> Tags = new();

    // matched against the food prototype and all its parents
    [DataField]
    public List<EntProtoId> Entities = new();

    [DataField]
    public List<EntProtoId> ExcludeEntities = new();

    [DataField]
    public List<EntProtoId> RawEntities = new();

    [DataField]
    public Dictionary<EntProtoId, float> ProduceUnits = new();

    [DataField]
    public List<ProtoId<ReagentPrototype>> Reagents = new();

    [DataField]
    public List<ProtoId<TagPrototype>> ExcludeTags = new();

    [DataField]
    public float DrainRate = 1f;

    // dense staples like bread fill the bar slower
    [DataField]
    public float FillScale = 1f;

    [DataField]
    public Dictionary<MedievalDietBonus, List<float>> Bonuses = new();

    [DataField]
    public Color BarLight = Color.White;

    [DataField]
    public Color Bar = Color.Gray;

    [DataField]
    public Color BarDark = Color.Black;

    public float GetBonus(MedievalDietBonus bonus, int level)
    {
        if (level <= 0 || !Bonuses.TryGetValue(bonus, out var values) || values.Count == 0)
            return 0f;

        return values[Math.Min(level, values.Count) - 1];
    }
}

public enum MedievalDietBonus
{
    MeleeDamage,
    SprintStaminaCost,
    StaminaRegen,
    ManaRegen,
    SleepHealing,
}
