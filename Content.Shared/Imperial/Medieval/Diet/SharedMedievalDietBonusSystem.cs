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
        if (!Resolve(uid, ref diet, false) || !IsActive(uid, diet))
            return 0f;

        var result = 0f;
        foreach (var (groupId, fill) in diet.Fill)
        {
            if (fill >= diet.MinFill && _proto.TryIndex(groupId, out var group))
                result += group.GetBonus(bonus, diet.Level);
        }

        return result;
    }

    public float GetHealthBonus(EntityUid uid, MedievalDietHealthBonus bonus, MedievalDietComponent? diet = null)
    {
        if (!Resolve(uid, ref diet, false) || !IsActive(uid, diet))
            return 0f;

        return diet.GetHealthBonus(bonus);
    }

    public void ApplyPoisonResistance(EntityUid uid, DamageSpecifier damage)
    {
        if (!TryComp<MedievalDietComponent>(uid, out var diet) ||
            !damage.DamageDict.TryGetValue(diet.PoisonDamageType, out var poison) ||
            poison <= 0)
            return;

        var bonus = GetHealthBonus(uid, MedievalDietHealthBonus.PoisonResistance, diet);
        if (bonus > 0f)
            damage.DamageDict[diet.PoisonDamageType] = poison * (1f - bonus);
    }

    private bool IsActive(EntityUid uid, MedievalDietComponent diet)
    {
        return diet.Level > 0 &&
            (!TryComp<HungerComponent>(uid, out var hunger) || _hunger.GetHungerThreshold(hunger) > diet.HungryThreshold);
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
