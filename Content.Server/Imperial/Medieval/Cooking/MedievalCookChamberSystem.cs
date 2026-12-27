using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Inventory;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Cooking;

// shared logic of the firebox and the pan, each cooks one item by time
public sealed class MedievalCookChamberSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly DamageOnInteractSystem _damageOnInteract = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public void Init(EntityUid uid, MedievalCookChamber chamber)
    {
        chamber.Slot = _container.EnsureContainer<ContainerSlot>(uid, chamber.ContainerId);
    }

    public bool InZone(EntityUid uid, MedievalCookChamber chamber, EntityCoordinates click)
    {
        return MedievalStoveZones.Contains(_transform, Transform(uid).Coordinates, chamber.Zone, click);
    }

    public MedievalOvenRecipe? FindByInput(MedievalCookChamber chamber, EntityUid item)
    {
        return chamber.FindInput(MetaData(item).EntityPrototype?.ID);
    }

    public MedievalOvenRecipe? FindByResult(MedievalCookChamber chamber, EntityUid item)
    {
        var id = MetaData(item).EntityPrototype?.ID;
        foreach (var recipe in chamber.Recipes)
        {
            if (recipe.Result.Id == id)
                return recipe;
        }

        return null;
    }

    public MedievalOvenReady GetReady(MedievalCookChamber chamber)
    {
        if (chamber.Slot.ContainedEntity is not { } item)
            return MedievalOvenReady.None;

        if (FindByResult(chamber, item) != null)
            return MedievalOvenReady.Ready;

        var id = MetaData(item).EntityPrototype?.ID;
        foreach (var recipe in chamber.Recipes)
        {
            if (recipe.Burnt.Id == id)
                return MedievalOvenReady.Burnt;
        }

        return MedievalOvenReady.None;
    }

    public string GetItemState(MedievalCookChamber chamber)
    {
        if (chamber.Slot.ContainedEntity is { } item
            && MetaData(item).EntityPrototype?.ID is { } id
            && chamber.ItemStates.TryGetValue(id, out var state))
        {
            return state;
        }

        return chamber.NoItemState;
    }

    public bool TryInsert(EntityUid uid, MedievalCookChamber chamber, EntityUid user, EntityUid used)
    {
        if (chamber.Slot.ContainedEntity != null)
        {
            _popup.PopupEntity(Loc.GetString(chamber.FullMessage), uid, user);
            return false;
        }

        if (!_hands.TryDropIntoContainer(user, used, chamber.Slot))
            return false;

        chamber.Progress = 0f;
        chamber.ReadyTimer = 0f;
        _popup.PopupEntity(Loc.GetString(chamber.PutMessage, ("item", MetaData(used).EntityName)), uid, user);
        return true;
    }

    public void TryTake(MedievalCookChamber chamber, EntityUid user, EntityUid item)
    {
        if (BurnsHand(user, item) || !_container.Remove(item, chamber.Slot))
            return;

        // full hands drop it by the cook, under the stove it would block clicks
        _hands.PickupOrDrop(user, item, dropNear: true);
    }

    public void Empty(EntityUid uid, MedievalCookChamber chamber)
    {
        _container.EmptyContainer(chamber.Slot, force: true, destination: _transform.GetMoverCoordinates(uid));
    }

    // returns true when the item turned into something else
    public bool Tick(EntityUid uid, MedievalCookChamber chamber, float elapsed)
    {
        if (chamber.Slot.ContainedEntity is not { } item)
            return false;

        if (FindByInput(chamber, item) is { } raw)
        {
            chamber.Progress += elapsed;
            if (chamber.Progress < raw.Time)
                return false;

            Replace(uid, chamber, item, raw.Result, true);
            chamber.ReadyTimer = 0f;
            _audio.PlayPvs(chamber.ReadySound, uid);
            return true;
        }

        if (FindByResult(chamber, item) is not { } done)
            return false;

        chamber.ReadyTimer += elapsed;
        if (chamber.ReadyTimer < chamber.BurnAfter)
            return false;

        Replace(uid, chamber, item, done.Burnt);
        return true;
    }

    private void Replace(EntityUid uid, MedievalCookChamber chamber, EntityUid item, EntProtoId result, bool fresh = false)
    {
        Del(item);
        var cooked = SpawnInContainerOrDrop(result, uid, chamber.ContainerId);
        if (fresh)
            EntityManager.System<LastBells.LastBellsSystem>().MarkDish(uid, cooked);

        // hot until it leaves the chamber and cools down
        if (TryComp<DamageOnInteractComponent>(cooked, out var hot) && HasComp<MedievalCoolingComponent>(cooked))
            _damageOnInteract.SetIsDamageActiveTo((cooked, hot), true);
    }

    public void StartCooling(EntityUid item)
    {
        if (TryComp<MedievalCoolingComponent>(item, out var cooling))
            cooling.CoolAt = _timing.CurTime + TimeSpan.FromSeconds(cooling.CoolTime);
    }

    // same rules as DamageOnInteract, gloves protect
    private bool BurnsHand(EntityUid user, EntityUid item)
    {
        if (!TryComp<DamageOnInteractComponent>(item, out var hot) || !hot.IsDamageActive)
            return false;

        var damage = hot.Damage;
        if (!hot.IgnoreResistances)
        {
            _inventory.TryGetInventoryEntity<DamageOnInteractProtectionComponent>(user, out var gloves);
            if (gloves.Comp != null)
                damage = DamageSpecifier.ApplyModifierSet(damage, gloves.Comp.DamageProtection);
        }

        var dealt = _damageable.TryChangeDamage(user, damage, origin: item);
        if (dealt == null || !dealt.AnyPositive())
            return false;

        if (hot.PopupText != null)
            _popup.PopupEntity(Loc.GetString(hot.PopupText), user, user);

        _audio.PlayPvs(hot.InteractSound, item);
        return true;
    }
}
