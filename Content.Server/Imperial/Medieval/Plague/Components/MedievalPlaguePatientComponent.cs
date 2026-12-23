using Content.Shared.Imperial.Medieval.Plague;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Plague;

[RegisterComponent]
public sealed partial class MedievalPlaguePatientComponent : Component
{
    public TimeSpan Elapsed;
    public Dictionary<ProtoId<MedievalPlagueSymptomPrototype>, MedievalPlagueSymptomRuntime> Symptoms = new();
    public ProtoId<MedievalPlagueSymptomPrototype>? ApplyingSymptom;
    public bool ApplyingDamage;
    public List<MedievalPlagueTreatment> Treatments = new();
    public List<MedievalPlagueBudgetUse> BreathingUses = new();
    public List<MedievalPlagueBudgetUse> SpeechUses = new();
    public List<MedievalPlagueNutritionUse> NutritionUses = new();
    public List<MedievalPlagueTemporaryEffect> TemporaryEffects = new();
    public List<MedievalPlaguePendingAbility> PendingAbilities = new();
    public TimeSpan NextBreathing;
    public TimeSpan NextSleep;
    public TimeSpan SleepUntil;
    public TimeSpan NextInjury;
    public TimeSpan NextItemTreatment;
    public float EffectiveImmunity;
    public float BurdenRate;
}

public sealed class MedievalPlagueSymptomRuntime
{
    public TimeSpan StartsAt;
    public bool Applied;
    public List<IComponent> Components = new();
    public Dictionary<string, BasePlagueEffect> Effects = new();
}

public sealed class MedievalPlagueTreatment
{
    public int Power;
    public float Rate;
    public TimeSpan StartedAt;
    public TimeSpan ExpiresAt;
    public string Reagent = string.Empty;
}

public sealed class MedievalPlagueBudgetUse
{
    public TimeSpan StartsAt;
    public TimeSpan EndsAt;
}

public sealed class MedievalPlagueNutritionUse
{
    public TimeSpan ExpiresAt;
    public float HungerLoss;
    public float ThirstLoss;
}

public sealed class MedievalPlagueTemporaryEffect
{
    public ProtoId<MedievalPlagueSymptomPrototype> Source;
    public TimeSpan EndsAt;
    public float Speed = 1f;
    public float Vision;
    public bool VisionIsImpairment;
}

public sealed class MedievalPlaguePendingAbility
{
    public EntityUid User;
    public EntityUid Action;
    public int Cost;
    public ProtoId<MedievalPlagueSymptomPrototype> Symptom;
    public TimeSpan StartsAt;
}
