using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Sprint;
using Content.Shared.Imperial.Medieval.Stamina;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Diet;

public sealed class SharedMedievalDietBonusSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalDietComponent, GetMeleeDamageEvent>(OnMeleeDamage);
        SubscribeLocalEvent<MedievalDietComponent, GetSprintStaminaDamageModifiersEvent>(OnSprintStaminaCost);
        SubscribeLocalEvent<MedievalDietComponent, GetStaminaRegenModifiersEvent>(OnStaminaRegen);
    }

    public float GetBonus(EntityUid uid, MedievalDietBonus bonus, MedievalDietComponent? diet = null)
    {
        if (!Resolve(uid, ref diet, false) || diet.Level <= 0)
            return 0f;

        if (TryComp<HungerComponent>(uid, out var hunger) && _hunger.GetHungerThreshold(hunger) <= diet.HungryThreshold)
            return 0f;

        var result = 0f;
        foreach (var (groupId, fill) in diet.Fill)
        {
            if (fill >= diet.MinFill && _proto.TryIndex(groupId, out var group))
                result += group.GetBonus(bonus, diet.Level);
        }

        return result;
    }

    private void OnMeleeDamage(EntityUid uid, MedievalDietComponent component, ref GetMeleeDamageEvent args)
    {
        if (!args.RaisedOnUser)
            return;

        var bonus = GetBonus(uid, MedievalDietBonus.MeleeDamage, component);
        if (bonus != 0f)
            args.Damage += DamageSpecifier.GetPositive(args.Damage) * bonus;
    }

    private void OnSprintStaminaCost(EntityUid uid, MedievalDietComponent component, ref GetSprintStaminaDamageModifiersEvent args)
    {
        var bonus = GetBonus(uid, MedievalDietBonus.SprintStaminaCost, component);
        if (bonus != 0f)
            args.Modifier = Math.Max(0f, args.Modifier + bonus);
    }

    private void OnStaminaRegen(EntityUid uid, MedievalDietComponent component, ref GetStaminaRegenModifiersEvent args)
    {
        args.Modifier += GetBonus(uid, MedievalDietBonus.StaminaRegen, component);
    }
}
