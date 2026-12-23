using Content.Shared.Imperial.Medieval.Plague;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class MedievalPlagueStateComponent : Component
{
    public Dictionary<ProtoId<MedievalPlagueSymptomPrototype>, MedievalPlagueSymptomData> Symptoms = new();
    public Dictionary<ProtoId<MedievalPlagueSymptomPrototype>, MedievalPlagueSymptomPrototype> UnlockedSymptoms = new();
    public Dictionary<string, float> Spreaders = new();
    [DataField]
    public float PathogenPressure = 90f;
    [DataField]
    public float ImmunityScale = 10f;
    [DataField]
    public float MaximumRecoveryRate = 6f;
    [DataField]
    public float MaximumGrowthRate = 4f;
    [DataField]
    public float DefaultImmunity = 100f;
    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);
    [DataField]
    public TimeSpan MaximumUpdateStep = TimeSpan.FromSeconds(2);
    [DataField]
    public float PointsUpdateInterval = 600f;
    [DataField]
    public float CleanlinessEfficiency = 1f;
    [DataField]
    public float RestEfficiency = 1f;
    [DataField]
    public float HealItemModifier = 1f;
    [DataField]
    public float ContactSpreadChance;
    [DataField]
    public float BlockersEfficiency = 1f;
    [DataField]
    public int CureResistance;
    [DataField]
    public float CureEfficiency = 1f;
    [DataField]
    public float MaximumTreatmentRate = 8f;
    [DataField]
    public TimeSpan TreatmentDuration = TimeSpan.FromSeconds(2);
    [DataField]
    public float TreatmentReferenceDose = 1f;
    [DataField]
    public float MaximumItemDecay = 1f;
    [DataField]
    public TimeSpan ItemTreatmentCooldown = TimeSpan.FromMinutes(1);
    [DataField]
    public float VomitNutritionLoss = 10f;
    [DataField]
    public float MaximumNutritionLoss = 20f;
    [DataField]
    public float MaximumPlagueBleeding = 1f;
    [DataField]
    public TimeSpan BudgetWindow = TimeSpan.FromMinutes(1);
    [DataField]
    public TimeSpan BreathingBudget = TimeSpan.FromSeconds(8);
    [DataField]
    public TimeSpan BreathingCooldown = TimeSpan.FromSeconds(30);
    [DataField]
    public TimeSpan SpeechBudget = TimeSpan.FromSeconds(5);
    [DataField]
    public TimeSpan AsthmaActionDuration = TimeSpan.FromSeconds(5);
    [DataField]
    public EntProtoId SleepEffect = "MedievalPlagueForcedSleeping";
    [DataField]
    public TimeSpan SleepActionDuration = TimeSpan.FromSeconds(4);
    [DataField]
    public TimeSpan SleepActionCooldown = TimeSpan.FromMinutes(1);
    [DataField]
    public TimeSpan InjuryActionCooldown = TimeSpan.FromMinutes(1);
    [DataField]
    public TimeSpan DizzinessDuration = TimeSpan.FromSeconds(8);
    [DataField]
    public TimeSpan CataractDuration = TimeSpan.FromSeconds(10);
    [DataField]
    public float DizzinessSpeedModifier = 0.7f;
    [DataField]
    public float LegacyCurePowerScale = 10f;
    [DataField]
    public Dictionary<int, float> TreatmentRates = new() { { 1, 2f }, { 2, 4f }, { 3, 8f }, { 4, 8f } };
    [DataField]
    public float BloodVomitAmount = 20f;
    [DataField]
    public float VomitAmount = 10f;
    [DataField]
    public float VomitSlowdownDuration = 3f;
    [DataField]
    public float VomitSpeedModifier = 0.9f;
    [DataField]
    public float StrongSlowdownThreshold = 0.75f;
    [DataField]
    public float DizzinessVision = 0.3f;
    [DataField]
    public float CataractVision = 0.7f;
    public TimeSpan NextPointsUpdate;
}
