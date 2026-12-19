using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Inventory;

namespace Content.Shared.Imperial.Medieval.ArmorIntegrity;

public sealed partial class MedievalArmorIntegritySystem
{
    private readonly List<Entity<MedievalArmorIntegrityComponent>> _focusArmor = new();

    private static float GetArmorDamage(float damage)
    {
        foreach (var (threshold, armorDamage) in MedievalArmorIntegrityComponent.DamageCurve)
        {
            if (damage <= threshold)
                return armorDamage;
        }

        return damage * MedievalArmorIntegrityComponent.HighDamageMultiplier;
    }

    private static float GetArmorRelevantDamage(DamageSpecifier damage, DamageableComponent damageable)
    {
        var totalDamage = 0f;
        foreach (var (damageType, amount) in damage.DamageDict)
        {
            if (amount <= 0f || damageType is "Structural" or "Bloodloss" or "Asphyxiation" ||
                !damageable.Damage.DamageDict.ContainsKey(damageType))
            {
                continue;
            }
            totalDamage += amount.Float();
        }

        return totalDamage;
    }

    private static float GetArmorSpreadWeight(SlotFlags slot)
    {
        if ((slot & SlotFlags.OUTERCLOTHING) != 0)
            return MedievalArmorIntegrityComponent.OuterWeight;

        if ((slot & SlotFlags.HEAD) != 0)
            return MedievalArmorIntegrityComponent.HeadWeight;

        if ((slot & SlotFlags.LEGS) != 0)
            return MedievalArmorIntegrityComponent.LegsWeight;

        if ((slot & SlotFlags.GLOVES) != 0)
            return MedievalArmorIntegrityComponent.GlovesWeight;

        if ((slot & SlotFlags.FEET) != 0)
            return MedievalArmorIntegrityComponent.FeetWeight;

        return MedievalArmorIntegrityComponent.DefaultWeight;
    }

    private void OnDamagePreModify(Entity<DamageableComponent> ent, ref DamagePreModifyEvent args)
    {
        if (!_net.IsServer || args.IgnoreArmorDamage || !args.Damage.AnyPositive() ||
            !TryComp<InventoryComponent>(ent, out var inventory))
            return;

        var arenaRules = EntityManager.System<SharedBossArenaRulesSystem>();
        if (arenaRules.PreservesArmor(ent.Owner, args.Origin))
            return;

        var incomingDamage = GetArmorRelevantDamage(args.Damage, ent.Comp);
        var armorDamage = GetArmorDamage(incomingDamage);

        DamageEquippedArmorByAmount(ent.Owner, inventory, armorDamage);
    }

    private void DamageEquippedArmorByAmount(EntityUid wearer, InventoryComponent inventory, float armorDamage)
    {
        if (armorDamage <= 0f)
            return;

        if (armorDamage <= MedievalArmorIntegrityComponent.FocusDamageThreshold)
        {
            if (GetWeakestArmor(inventory) is { } weakestArmor)
                DamageArmor(weakestArmor, armorDamage, wearer);
            return;
        }

        SpreadArmorDamage(wearer, inventory, armorDamage);
    }

    private void SpreadArmorDamage(EntityUid wearer, InventoryComponent inventory, float armorDamage)
    {
        var weightedArmor = new List<(Entity<MedievalArmorIntegrityComponent> Armor, float Weight)>();
        var totalWeight = 0f;

        var enumerator = new InventorySystem.InventorySlotEnumerator(inventory, SlotFlags.WITHOUT_POCKET);

        while (enumerator.NextItem(out var item, out var slotDef))
        {
            if (!TryComp<MedievalArmorIntegrityComponent>(item, out var armor) || armor.IsBroken)
                continue;

            var weight = GetArmorSpreadWeight(slotDef.SlotFlags);

            weightedArmor.Add(((item, armor), weight));
            totalWeight += weight;
        }

        if (weightedArmor.Count == 0 || totalWeight <= 0f)
            return;

        foreach (var (armor, weight) in weightedArmor)
        {
            var damage = armorDamage * (weight / totalWeight);
            DamageArmor(armor, damage, wearer);
        }
    }

    public void DamageArmor(Entity<MedievalArmorIntegrityComponent> ent, float damage, EntityUid? effectTarget = null)
    {
        if (!_net.IsServer)
            return;

        if (ent.Comp.IsBroken || damage <= 0f)
            return;

        SetCurrentArmorHP(ent, ent.Comp.CurrentArmorHP - damage, effectTarget);
    }

    public bool HasUnbrokenArmor(InventoryComponent inventory)
    {
        var enumerator = new InventorySystem.InventorySlotEnumerator(inventory, SlotFlags.WITHOUT_POCKET);

        while (enumerator.NextItem(out var item))
        {
            if (TryComp<MedievalArmorIntegrityComponent>(item, out var armorIntegrity) && !armorIntegrity.IsBroken)
                return true;
        }

        return false;
    }

    private List<Entity<MedievalArmorIntegrityComponent>> GetEquippedArmor(InventoryComponent inventory)
    {
        var equippedArmor = new List<Entity<MedievalArmorIntegrityComponent>>();
        var enumerator = new InventorySystem.InventorySlotEnumerator(inventory, SlotFlags.WITHOUT_POCKET);

        while (enumerator.NextItem(out var item))
        {
            if (TryComp<MedievalArmorIntegrityComponent>(item, out var armorIntegrity))
                equippedArmor.Add((item, armorIntegrity));
        }

        return equippedArmor;
    }

    private Entity<MedievalArmorIntegrityComponent>? GetWeakestArmor(InventoryComponent inventory)
    {
        Entity<MedievalArmorIntegrityComponent>? lowestHp = null;
        var enumerator = new InventorySystem.InventorySlotEnumerator(inventory, SlotFlags.WITHOUT_POCKET);

        while (enumerator.NextItem(out var item))
        {
            if (!TryComp<MedievalArmorIntegrityComponent>(item, out var armor) || armor.IsBroken)
                continue;

            Entity<MedievalArmorIntegrityComponent> candidate = (item, armor);
            _focusArmor.Add(candidate);
            if (lowestHp is not { } lowest || armor.CurrentArmorHP < lowest.Comp.CurrentArmorHP)
                lowestHp = candidate;
        }

        if (lowestHp is not { } lowestHpArmor)
            return null;

        var weakestArmor = lowestHpArmor;
        var percentLimit = GetArmorDurabilityPercent(lowestHpArmor.Comp) - MedievalArmorIntegrityComponent.WeakPercentMargin;
        var hpLimit = lowestHpArmor.Comp.CurrentArmorHP * MedievalArmorIntegrityComponent.WeakHpMultiplier;
        foreach (var armor in _focusArmor)
        {
            if (armor.Owner == lowestHpArmor.Owner || GetArmorDurabilityPercent(armor.Comp) > percentLimit ||
                armor.Comp.CurrentArmorHP > hpLimit)
                continue;

            if (weakestArmor.Owner == lowestHpArmor.Owner || armor.Comp.CurrentArmorHP < weakestArmor.Comp.CurrentArmorHP)
                weakestArmor = armor;
        }

        _focusArmor.Clear();
        return weakestArmor;
    }

    private static float GetArmorDurabilityPercent(MedievalArmorIntegrityComponent armor)
    {
        if (armor.MaxArmorHP <= 0f)
            return 0f;

        return armor.CurrentArmorHP / armor.MaxArmorHP;
    }
}
