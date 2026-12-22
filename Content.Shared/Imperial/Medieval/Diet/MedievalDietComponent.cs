using Content.Shared.Alert;
using Content.Shared.Body.Prototypes;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Nutrition.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.Imperial.Medieval.Diet;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class MedievalDietComponent : Component
{
    public override bool SendOnlyToOwner => true;

    // 0..1 per group, empty groups are removed
    [DataField, AutoNetworkedField]
    public Dictionary<ProtoId<MedievalFoodGroupPrototype>, float> Fill = new();

    [DataField, AutoNetworkedField]
    public int Level;

    [DataField, AutoNetworkedField]
    public ProtoId<MedievalDietProfilePrototype>? Profile;

    [DataField]
    public ProtoId<MetabolizerTypePrototype> RawMetabolizer = "Animal";

    [DataField]
    public ProtoId<ReagentPrototype> RawProtein = "UncookedAnimalProteins";

    [DataField]
    public float RawProteinNutrition = 1.5f;

    [DataField, AutoNetworkedField]
    public bool BloodDiet;

    [DataField, AutoNetworkedField]
    public float BloodReserve;

    [DataField]
    public float BloodReserveMax = 30f;

    [DataField, AutoNetworkedField]
    public Dictionary<MedievalDietBonus, float> BloodBonuses = new();

    [DataField, AutoNetworkedField]
    public Dictionary<MedievalDietHealthBonus, float> BloodHealthBonuses = new();

    // hunger points to fill a bar, spent hunger drains it the same way
    [DataField]
    public float UnitsPerBar = 100f;

    // raw harvest fills weaker than cooked food
    [DataField]
    public float ProduceScale = 0.5f;

    [DataField]
    public string ProduceSolution = "food";

    // per unit of a group reagent, for drinks like milk
    [DataField]
    public float ReagentSatiety = 1.5f;

    // time until each food is fresh again
    [ViewVariables]
    public Dictionary<EntProtoId, TimeSpan> Fatigue = new();

    // fill share for the first, second, third... repeat
    [DataField]
    public List<float> FatigueSteps = new() { 1f, 0.6f, 0.3f, 0.1f };

    [DataField]
    public float MinSatiety = 0.5f;

    [DataField]
    public TimeSpan FatigueDecayTime = TimeSpan.FromMinutes(3);

    [AutoPausedField]
    public TimeSpan LastFatigueUpdate;

    [ViewVariables]
    public EntityUid? LastFood;

    [ViewVariables]
    public float LastFoodScale = 1f;

    [DataField]
    public float MaxFillPerFood = 0.5f;

    [ViewVariables]
    public Dictionary<ProtoId<MedievalFoodGroupPrototype>, float> LastFoodGain = new();

    [DataField]
    public float MinFill = 0.25f;

    [DataField]
    public List<int> LevelThresholds = new() { 3, 5 };

    [DataField]
    public Dictionary<MedievalDietHealthBonus, List<float>> HealthBonuses = new()
    {
        { MedievalDietHealthBonus.PlagueResistance, new() { 0.1f, 0.15f } },
        { MedievalDietHealthBonus.PoisonResistance, new() { 0.05f, 0.08f } },
        { MedievalDietHealthBonus.SleepinessReduction, new() { 0f, 0.08f } },
    };

    [DataField]
    public ProtoId<DamageTypePrototype> PoisonDamageType = "Poison";

    [DataField]
    public HungerThreshold HungryThreshold = HungerThreshold.Peckish;

    [DataField]
    public ProtoId<AlertPrototype> Alert = "MedievalDiet";

    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(2);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextUpdate;

    [DataField]
    public float LastHunger = -1f;

    public float GetHealthBonus(MedievalDietHealthBonus bonus)
    {
        if (BloodDiet)
            return Level > 0 && BloodReserve > 0f ? BloodHealthBonuses.GetValueOrDefault(bonus) : 0f;

        if (Level <= 0 || !HealthBonuses.TryGetValue(bonus, out var values) || values.Count == 0)
            return 0f;

        return Math.Clamp(values[Math.Min(Level, values.Count) - 1], 0f, 1f);
    }
}

public enum MedievalDietHealthBonus
{
    PlagueResistance,
    PoisonResistance,
    SleepinessReduction,
}
