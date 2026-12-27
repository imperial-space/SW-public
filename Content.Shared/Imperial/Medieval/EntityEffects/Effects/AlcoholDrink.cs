using Content.Shared.Imperial.Medieval.GameTicking.Rules;
using Robust.Shared.Prototypes;

namespace Content.Shared.EntityEffects;

public sealed partial class AlcoholDrink : EntityEffectBase<AlcoholDrink>
{
    public override string EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => "In round end greentext";
}

public sealed partial class AlcoholDrinkEffectSystem : EntityEffectSystem<MetaDataComponent, AlcoholDrink>
{
    protected override void Effect(Entity<MetaDataComponent> entity, ref EntityEffectEvent<AlcoholDrink> args)
    {
        if (TryComp<AffectRoundStatsComponent>(entity, out var player))
            player.Alcohol++;

        foreach (var counter in EntityManager.EntityQuery<RoundStatCounterRuleComponent>())
            counter.AlcoholDrink++;
    }
}
