using Content.Shared.Imperial.Medieval.Diet;
using Content.Shared.Chemistry.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Diet;

[RegisterComponent]
public sealed partial class MedievalDietPortionComponent : Component
{
    // Keep each eater's portion budget with the actual food item.
    public Dictionary<EntityUid, MedievalDietPortionProgress> Eaters = new();
    public Solution? RefillableSource;
    public bool WasEmpty;
}

public sealed class MedievalDietPortionProgress
{
    public float? FatigueScale;
    public Dictionary<ProtoId<MedievalFoodGroupPrototype>, float> Given = new();
    public float FavoriteGain;
    public bool FavoriteNotified;
}
