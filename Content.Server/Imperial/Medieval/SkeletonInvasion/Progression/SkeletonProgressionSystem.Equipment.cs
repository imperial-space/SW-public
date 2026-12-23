using Content.Server.Imperial.Medieval.Magic.BindStoreOnEquip;
using Content.Server.Popups;
using Content.Shared.Clothing.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

public sealed partial class SkeletonProgressionSystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    private void GrantEquipment(EntityUid owner, SkeletonUpgradePrototype upgrade)
    {
        if (upgrade.Equipment.Count == 0)
            return;

        var gifts = Comp<MorbiusGiftsComponent>(owner);
        EntityUid? quiver = null;
        var dropped = false;
        foreach (var prototype in upgrade.Equipment)
        {
            var item = Spawn(prototype, Transform(owner).Coordinates);
            gifts.Gear.Add(item);
            if (TryComp<StorageComponent>(item, out var storage))
                gifts.Gear.UnionWith(storage.Container.ContainedEntities);

            if (quiver is { } container && _storage.Insert(container, item, out _, owner))
                continue;

            if (prototype.Id == "MedievalQuiverNecro")
                quiver = item;

            if (TryWear(owner, item) || _hands.TryPickupAnyHand(owner, item))
                continue;

            if (_inventory.TryGetSlotEntity(owner, "back", out var backpack) &&
                TryComp<StorageComponent>(backpack, out var pack) &&
                _storage.Insert(backpack.Value, item, out _, owner, pack))
                continue;

            dropped = true;
        }

        if (dropped)
            _popup.PopupEntity(Loc.GetString("morbius-gear-floor"), owner, owner);
    }

    private bool TryWear(EntityUid owner, EntityUid item)
    {
        if (!HasComp<ClothingComponent>(item) || !_inventory.TryGetSlots(owner, out var slots))
            return false;

        foreach (var slot in slots)
        {
            if ((slot.SlotFlags & SlotFlags.POCKET) == 0 && !_inventory.TryGetSlotEntity(owner, slot.Name, out _) &&
                _inventory.TryEquip(owner, item, slot.Name, silent: true))
                return true;
        }

        return false;
    }

    private void EndBody(Entity<SkeletonProgressionComponent> ent)
    {
        if (!TryComp<MorbiusGiftsComponent>(ent, out var gifts))
            return;

        if (ent.Comp.Upgrades.Contains("LastRattle"))
            MarkCarriedParts(ent.Owner, gifts);

        foreach (var item in gifts.Gear)
        {
            if (!TerminatingOrDeleted(item) && !HasComp<BindStoreOnEquipComponent>(item) &&
                !HasComp<MorbiusGearExpiryComponent>(item))
                AddComp<MorbiusGearExpiryComponent>(item).DeleteAt = _timing.CurTime + gifts.GearLifetime;
        }

        gifts.Gear.Clear();
        gifts.Charges = 0;
        gifts.WaveAt = TimeSpan.Zero;
        gifts.MarchEnd = TimeSpan.Zero;
        StopTransfer(ent.Owner, gifts);
    }

    private void UpdateGear()
    {
        var query = EntityQueryEnumerator<MorbiusGearExpiryComponent>();
        while (query.MoveNext(out var uid, out var expiry))
        {
            if (expiry.DeleteAt > _timing.CurTime || TerminatingOrDeleted(uid))
                continue;

            if (TryComp<StorageComponent>(uid, out var storage))
                _containers.EmptyContainer(storage.Container, true, _transform.ToCoordinates(_transform.GetMapCoordinates(uid)));
            QueueDel(uid);
        }
    }
}
