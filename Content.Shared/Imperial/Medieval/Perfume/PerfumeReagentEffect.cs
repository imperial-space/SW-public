using Content.Shared.EntityEffects;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Perfume;

public sealed partial class PerfumeReagentEffect : EntityEffectBase<PerfumeReagentEffect>
{
    /// <summary>
    /// Уникальный ID запаха для предотвращения дублирования (например, "lavender")
    /// </summary>
    [DataField(required: true)]
    public string ScentId = default!;

    /// <summary>
    /// Ключ локализации запаха
    /// </summary>
    [DataField(required: true)]
    public LocId LocKey = default!;

    [DataField]
    public float DurationPerUnit = 300f;

    [DataField]
    public float MaxDuration = 3600f;

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys) => null;
}

public sealed partial class PerfumeReagentEffectSystem : EntityEffectSystem<MetaDataComponent, PerfumeReagentEffect>
{
    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<PerfumeReagentEffect> args)
    {
        var addedSeconds = args.Effect.DurationPerUnit * args.Scale;
        if (addedSeconds <= 0f)
            return;

        var comp = EntityManager.EnsureComponent<PerfumeTargetComponent>(entity.Owner);

        var currentSeconds = 0f;
        if (comp.Scents.TryGetValue(args.Effect.ScentId, out var existing))
        {
            currentSeconds = (float)existing.Duration.TotalSeconds;
        }

        var newSeconds = MathF.Min(currentSeconds + addedSeconds, args.Effect.MaxDuration);

        comp.Scents[args.Effect.ScentId] = new PerfumeScentInstance
        {
            LocKey = args.Effect.LocKey,
            Duration = TimeSpan.FromSeconds(newSeconds)
        };

        EntityManager.Dirty(entity.Owner, comp);
    }
}
