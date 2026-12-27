using Content.Shared.Actions;
using Content.Shared.Clothing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Imperial.Medieval.ToggleHair.Components;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Robust.Shared.Utility;

namespace Content.Shared.Imperial.Medieval.ToggleHair.Systems;

public sealed partial class MedievalToggleHairSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly InventorySystem _inventorySystem = default!;
    [Dependency] private readonly HideLayerClothingSystem _layers = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalToggleHairComponent, GotEquippedEvent>(OnGotEquipped);
        SubscribeLocalEvent<MedievalToggleHairComponent, GotUnequippedEvent>(OnGotUnequipped);

        SubscribeLocalEvent<HideHairToggleEvent>(ToggleEvent);
    }

    private void OnGotEquipped(EntityUid uid, MedievalToggleHairComponent comp, GotEquippedEvent ev)
    {
        if (!TryComp<MetaDataComponent>(ev.Equipment, out var meta) || meta.EntityPrototype == null) return;
        _actions.AddAction(ev.EquipTarget, ref comp.Action, out var action, comp.PrototypeID);
        if (action != null && comp.Action != null)
        {
            action.EntityIcon = ev.Equipment;
            action.Icon = new SpriteSpecifier.EntityPrototype(meta.EntityPrototype.ID);
            Dirty(comp.Action.Value, action);
        }
    }

    private void OnGotUnequipped(EntityUid uid, MedievalToggleHairComponent comp, GotUnequippedEvent ev)
    {
        _actions.RemoveAction(ev.EquipTarget, comp.Action);
    }

    private void ToggleEvent(HideHairToggleEvent ev)
    {
        var uid = ev.Performer;
        if (ev.Handled) return;
        if (!_inventorySystem.TryGetSlotEntity(uid, "head", out var head)) return; // i really wish i could find all prototypes of slots, and not search in Resources/Prototypes/InventoryTemplate
        ev.Handled = true;
        if (HasComp<HideLayerClothingComponent>(head))
        {
            _layers.SetLayerVisibility(head.Value!, uid, hideLayers: false);
            RemComp<HideLayerClothingComponent>(head.Value);
            return;
        }
        var comp = EnsureComp<HideLayerClothingComponent>(head.Value);
        comp.Layers.Add(HumanoidVisualLayers.Hair, SlotFlags.HEAD);
        _layers.SetLayerVisibility(head.Value!, uid, hideLayers: true);
    }
}
