namespace Content.Shared.Imperial.Medieval.SmithingSystem.Behaviours;

[RegisterComponent]
public sealed partial class UpgradeWeaponOnSmithCompleteComponent : Component
{
    [DataField]
    public Dictionary<int, SmithQualityModifiers> ItemQualityTable { get; set; } = new()
    {
        { -12, new SmithQualityModifiers(ItemQuality.Terrible, 0.85f) },
        { -8, new SmithQualityModifiers(ItemQuality.Poor, 0.9f) },
        { -2, new SmithQualityModifiers(ItemQuality.Good, 0.95f) },
        { 2, new SmithQualityModifiers(ItemQuality.Superior, 1.05f) },
        { 12, new SmithQualityModifiers(ItemQuality.Excellent, 1.1f) },
        { 20, new SmithQualityModifiers(ItemQuality.Masterpiece, 1.2f) },
    };
}
