using Content.Shared.EntityEffects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.EntityEffects;

/// <summary>
/// Spawns an entity attached to the target, so it follows the target around.
/// </summary>
public sealed partial class SpawnAttachedEntity : EntityEffectBase<SpawnAttachedEntity>
{
    [DataField(required: true)]
    public EntProtoId Entity;

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys) => "";
}

public sealed partial class SpawnAttachedEntitySystem : EntityEffectSystem<MetaDataComponent, SpawnAttachedEntity>
{
    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<SpawnAttachedEntity> args)
    {
        EntityManager.SpawnAttachedTo(args.Effect.Entity, new EntityCoordinates(entity, System.Numerics.Vector2.Zero));
    }
}
