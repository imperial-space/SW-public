using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Inventory.Events;

namespace Content.Shared.Imperial.Medieval.Magic.ManaRegen;

public sealed partial class ManaRegenSystem : EntitySystem
{
    [Dependency] private readonly ManaSystem _manaSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ManaRegenComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<ManaRegenComponent, GotEquippedEvent>(OnEquip);
        SubscribeLocalEvent<ManaRegenComponent, GotUnequippedEvent>(OnUnequip);
        SubscribeLocalEvent<ManaRegenComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnEquip(EntityUid uid, ManaRegenComponent component, GotEquippedEvent args)
    {
        if (component.Equipee is { } old && old != args.Equipee)
            _manaSystem.RemoveEquipmentModifier(old, new ManaSource(uid, "equipment"));
        component.Equipee = args.Equipee;
        _manaSystem.SetEquipmentModifier(args.Equipee, new ManaSource(uid, "equipment"),
            component.GetRegenMultiplier(), component.MaxManaMultiplier);
    }

    private void OnUnequip(EntityUid uid, ManaRegenComponent component, GotUnequippedEvent args)
    {
        _manaSystem.RemoveEquipmentModifier(args.Equipee, new ManaSource(uid, "equipment"));
        component.Equipee = null;
    }

    private void OnShutdown(EntityUid uid, ManaRegenComponent component, ComponentShutdown args)
    {
        if (component.Equipee is { } owner)
            _manaSystem.RemoveEquipmentModifier(owner, new ManaSource(uid, "equipment"));
    }

    private void OnExamine(EntityUid uid, ManaRegenComponent component, ExaminedEvent args)
    {
        if (!TryComp<ManaStatsComponent>(args.Examiner, out var stats) || stats.MaxMana <= 0f)
            return;

        var regen = stats.EquipmentRegenScale * (component.GetRegenMultiplier() - 1f);
        var capacity = stats.EquipmentCapacityScale * (component.MaxManaMultiplier - 1f);
        if (regen != 0f)
            args.PushMarkup(Loc.GetString(component.ManaRegenMessage, ("regen", Math.Round(regen, 3))));
        if (capacity != 0f)
            args.PushMarkup(Loc.GetString("medieval-mana-capacity", ("capacity", Math.Round(capacity, 2))));
    }
}
