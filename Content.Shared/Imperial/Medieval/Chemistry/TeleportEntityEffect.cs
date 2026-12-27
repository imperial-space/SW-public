using System.Numerics;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.EntityEffects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Shared.Chemistry.ReactionEffects;

/// <summary>
///     Teleports a entity within a certain radius from the epicenter to X coordinates.
/// </summary>

[DataDefinition]
public sealed partial class TeleportEntityEffect : EntityEffectBase<TeleportEntityEffect>
{
    [DataField("radiusPerUnit")]
    public float RadiusPerUnit = 0;

    [DataField("energyPerUnit")]
    public float EnergyPerUnit = 1;

    [DataField("minEnergy")]
    public float MinEnergy = 1;

    [DataField("maxEnergy")]
    public float MaxEnergy = float.MaxValue;

    [DataField("minRange")]
    public float MinRange = 1;

    [DataField("maxRange")]
    public float MaxRange = float.MaxValue;

    /// <summary>
    ///     Random or FaceRotation.
    ///     FaceRotation - teleportation along the direct sector of the view of the entity
    /// </summary>

    [DataField("teleportType")]
    public TeleportTypes? TeleportType;

    [DataField("coordinates")]
    public Vector2? Coordinates;

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys) =>
        Loc.GetString("reagent-effect-guidebook-teleport",
            ("chance", Probability)
        );
}

public sealed partial class MedievalTeleportEffectSystem : EntityEffectSystem<MetaDataComponent, TeleportEntityEffect>
{
    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<TeleportEntityEffect> args)
    {
        var xformSystem = EntityManager.System<SharedTransformSystem>();
        var energy = MathF.Max(
            MathF.Min((float) (args.Scale * args.Effect.EnergyPerUnit), args.Effect.MaxEnergy),
            args.Effect.MinEnergy
        );
        var range = MathF.Max(
            MathF.Min((float) (args.Scale * args.Effect.RadiusPerUnit), args.Effect.MaxRange),
            args.Effect.MinRange
        );

        var mapPosition = xformSystem.GetWorldPosition(entity.Owner);
        var reactionBounds = new Box2(mapPosition - new Vector2(energy, energy), mapPosition + new Vector2(energy, energy));


        var newPosition = args.Effect.Coordinates;

        if (args.Effect.TeleportType == TeleportTypes.Random)
            newPosition = GetRandomCoords(reactionBounds);
        else if (args.Effect.TeleportType == TeleportTypes.FaceRotation)
            newPosition = GetPositionFromRotation(xformSystem, reactionBounds, energy, entity);

        if (newPosition != null)
            xformSystem.SetWorldPosition(
                entity,
                (Vector2) newPosition
            );
    }

    private static Vector2 GetRandomCoords(Box2 reactionBounds)
    {
        var random = IoCManager.Resolve<IRobustRandom>();

        var randomX = random.NextFloat(reactionBounds.Left, reactionBounds.Right);
        var randomY = random.NextFloat(reactionBounds.Bottom, reactionBounds.Top);

        return new Vector2(randomX, randomY);
    }

    private static Vector2 GetPositionFromRotation(SharedTransformSystem xformSystem, Box2 reactionBounds, float energy, EntityUid uid)
    {

        var resultVector = Angle.FromDegrees(45).RotateVec(
            xformSystem.GetWorldRotation(uid).RotateVec(new Vector2(energy, energy))
        );

        return reactionBounds.Center - resultVector;
    }
}
