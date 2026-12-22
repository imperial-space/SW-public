using Content.Shared.Imperial.Medieval.Cooking;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Diet;

[RegisterComponent]
public sealed partial class MedievalFavoriteDishComponent : Component
{
    [DataField(required: true)]
    public ProtoId<MedievalCookRecipePrototype> Recipe;

    [DataField]
    public float FillScale = 1.15f;

    [DataField]
    public float NoticeFill = 0.05f;
}
