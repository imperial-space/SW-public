using Content.Shared.Imperial.Medieval.Cooking;
using Robust.Client.GameObjects;

namespace Content.Client.Imperial.Medieval.Cooking;

// water turns the colour of the dish when it is ready
public sealed class MedievalPotTintSystem : VisualizerSystem<MedievalCookingPotComponent>
{
    protected override void OnAppearanceChange(EntityUid uid, MedievalCookingPotComponent pot, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null || pot.TintLayers.Count == 0
            || !AppearanceSystem.TryGetData<Color>(uid, MedievalPotVisuals.Tint, out var tint, args.Component))
            return;

        foreach (var key in pot.TintLayers)
        {
            if (SpriteSystem.LayerMapTryGet((uid, args.Sprite), key, out var layer, false))
                SpriteSystem.LayerSetColor((uid, args.Sprite), layer, tint);
        }
    }
}
