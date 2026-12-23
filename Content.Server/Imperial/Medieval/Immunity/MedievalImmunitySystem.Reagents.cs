using System.Linq;
using Content.Shared.EntityEffects;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Immunity;

namespace Content.Server.Imperial.Medieval.Immunity;

public sealed partial class MedievalImmunitySystem
{
    private void InitializeReagents()
    {
        SubscribeLocalEvent<ExecuteEntityEffectEvent<GrantTemporaryImmunity>>(OnGrantTemporaryImmunity);
    }

    private void OnGrantTemporaryImmunity(ref ExecuteEntityEffectEvent<GrantTemporaryImmunity> args)
    {
        if (args.Args is not EntityEffectReagentArgs reagent || reagent.Reagent == null ||
            reagent.Method != null || reagent.Quantity <= FixedPoint2.Zero || args.Effect.Bonus <= 0 ||
            args.Effect.DurationPerUnit <= 0 || !TryComp<MedievalImmunityComponent>(reagent.TargetEntity, out var immunity))
            return;
        if (_mobs.IsDead(reagent.TargetEntity)) return;
        Refresh(reagent.TargetEntity, immunity);
        var boosts = EnsureComp<MedievalImmunityBoostComponent>(reagent.TargetEntity);
        if (!boosts.Bonuses.TryGetValue(args.Effect.Group, out var bonus))
        {
            bonus = new MedievalImmunityBonus();
            boosts.Bonuses.Add(args.Effect.Group, bonus);
        }
        bonus.Bonus = Math.Max(bonus.Bonus, Math.Min(args.Effect.Bonus, immunity.MaximumFoodBonus));
        bonus.Remaining = TimeSpan.FromSeconds(Math.Min(immunity.MaximumFoodDuration.TotalSeconds,
            bonus.Remaining.TotalSeconds + args.Effect.DurationPerUnit * reagent.Quantity.Float()));
        Refresh(reagent.TargetEntity, immunity);
    }

    private float GetFoodBonus(EntityUid uid, MedievalImmunityComponent immunity, TimeSpan elapsed)
    {
        if (!TryComp<MedievalImmunityBoostComponent>(uid, out var comp)) return 0f;
        var maximum = 0f;
        foreach (var (group, bonus) in comp.Bonuses.ToArray())
        {
            bonus.Remaining -= elapsed;
            if (bonus.Remaining <= TimeSpan.Zero)
            {
                comp.Bonuses.Remove(group);
                continue;
            }
            maximum = Math.Max(maximum, bonus.Bonus);
        }
        return Math.Min(maximum, immunity.MaximumFoodBonus);
    }
}
