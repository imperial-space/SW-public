namespace Content.Server.Imperial.Medieval.Immunity;

[RegisterComponent]
public sealed partial class MedievalImmunityComponent : Component
{
    [DataField]
    public float MinimumHunger = 150f;
    [DataField]
    public float MinimumHydration = 450f;
    [DataField]
    public float MaximumSleepiness = 25f;
    [DataField]
    public float MaximumSmell = 25f;
    [DataField]
    public float Contribution = 25f;
    [DataField]
    public float MaximumImmunity = 200f;
    [DataField]
    public float BedBonus = 25f;
    [DataField]
    public float UpgradedBedBonus = 50f;
    [DataField]
    public float SleepingBedBonusMultiplier = 2f;
    [DataField]
    public float RestedBonus = 20f;
    [DataField]
    public float UpgradedRestedBonus = 30f;
    [DataField]
    public TimeSpan MinimumSleepDuration = TimeSpan.FromMinutes(1);
    [DataField]
    public TimeSpan RestedDuration = TimeSpan.FromMinutes(5);
    [DataField]
    public float MaximumFoodBonus = 25f;
    [DataField]
    public TimeSpan MaximumFoodDuration = TimeSpan.FromMinutes(5);
    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);
    public float Immunity = 100f;
    public float BaseImmunity = 100f;
    public float CleanlinessImmunity = 25f;
    public float RestImmunity;
    public float FoodImmunity;
    public float HungerFactor = 1f;
    public float HydrationFactor = 1f;
    public float RestFactor = 1f;
    public float CleanlinessFactor = 1f;
    public TimeSpan SleepDuration;
    public TimeSpan RestedRemaining;
    public float CurrentRestedBonus;
    public TimeSpan NextUpdate;
    public TimeSpan LastUpdate;
}
