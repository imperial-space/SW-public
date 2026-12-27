using Content.Shared.Construction;

namespace Content.Shared.Imperial.Medieval.Construction;

[DataDefinition]
public sealed partial class VillageStockadeBuiltTransform : IGraphTransform
{
    public void Transform(EntityUid oldUid, EntityUid newUid, EntityUid? userUid, GraphTransformArgs args)
    {
        if (userUid is not { } builder)
            return;

        var built = new VillageStockadeBuiltEvent();
        args.EntityManager.EventBus.RaiseLocalEvent(builder, ref built);
    }
}

[ByRefEvent]
public readonly record struct VillageStockadeBuiltEvent;
