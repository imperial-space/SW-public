using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalOvenSystem : EntitySystem
{
    private const float TickInterval = 1f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MedievalHearthSystem _hearth = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly DamageOnInteractSystem _damageOnInteract = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalOvenComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<MedievalOvenComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MedievalOvenComponent, InteractUsingEvent>(OnInteractUsing,
            after: new[] { typeof(MedievalHearthSystem) }, before: new[] { typeof(MedievalCookingPotSystem) });
        SubscribeLocalEvent<MedievalOvenComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<MedievalOvenComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<MedievalOvenComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MedievalOvenComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<MedievalOvenComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnInit(EntityUid uid, MedievalOvenComponent oven, ComponentInit args)
    {
        oven.Slot = _container.EnsureContainer<ContainerSlot>(uid, oven.ContainerId);
    }

    private void OnMapInit(EntityUid uid, MedievalOvenComponent oven, MapInitEvent args)
    {
        UpdateVisuals(uid, oven);
    }

    private void OnInteractUsing(EntityUid uid, MedievalOvenComponent oven, InteractUsingEvent args)
    {
        // other food falls through to the pot
        if (args.Handled || !InFirebox(uid, oven, args.ClickLocation) || FindByInput(oven, args.Used) == null)
            return;

        args.Handled = true;

        if (!oven.DoorOpen)
        {
            _popup.PopupEntity(Loc.GetString("medieval-oven-closed"), uid, args.User);
            return;
        }

        if (oven.Slot.ContainedEntity != null)
        {
            _popup.PopupEntity(Loc.GetString("medieval-oven-full"), uid, args.User);
            return;
        }

        if (!_hands.TryDropIntoContainer(args.User, args.Used, oven.Slot))
            return;

        oven.Progress = 0f;
        oven.ReadyTimer = 0f;
        _popup.PopupEntity(Loc.GetString("medieval-oven-put", ("item", MetaData(args.Used).EntityName)), uid, args.User);
        SetDoor(uid, oven, false);
    }

    private void OnInteractHand(EntityUid uid, MedievalOvenComponent oven, InteractHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (oven.DoorOpen && oven.Slot.ContainedEntity is { } item)
        {
            TryTake(uid, oven, args.User, item);
            return;
        }

        SetDoor(uid, oven, !oven.DoorOpen);
    }

    private void OnGetVerbs(EntityUid uid, MedievalOvenComponent oven, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(oven.DoorOpen ? "medieval-oven-verb-close" : "medieval-oven-verb-open"),
            Priority = 1,
            Act = () => SetDoor(uid, oven, !oven.DoorOpen)
        });
    }

    private void OnExamined(EntityUid uid, MedievalOvenComponent oven, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(oven.DoorOpen ? "medieval-oven-examine-open" : "medieval-oven-examine-closed"));

        if (oven.Slot.ContainedEntity is { } item)
            args.PushMarkup(Loc.GetString("medieval-oven-examine-item", ("item", MetaData(item).EntityName)));
    }

    private void OnDestroyed(EntityUid uid, MedievalOvenComponent oven, DestructionEventArgs args)
    {
        _container.EmptyContainer(oven.Slot, force: true, destination: _transform.GetMoverCoordinates(uid));
    }

    private void OnRemoved(Entity<MedievalOvenComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.ContainerId || TerminatingOrDeleted(ent))
            return;

        if (TryComp<MedievalCoolingComponent>(args.Entity, out var cooling))
            cooling.CoolAt = _timing.CurTime + TimeSpan.FromSeconds(cooling.CoolTime);

        UpdateVisuals(ent, ent.Comp);
    }

    private void TryTake(EntityUid uid, MedievalOvenComponent oven, EntityUid user, EntityUid item)
    {
        if (BurnsHand(user, item) || !_container.Remove(item, oven.Slot))
            return;

        _hands.PickupOrDrop(user, item);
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

    private bool InFirebox(EntityUid uid, MedievalOvenComponent oven, EntityCoordinates click)
    {
        var map = _transform.ToMapCoordinates(click);
        if (map.MapId != Transform(uid).MapID)
            return false;

        return map.Position.Y - _transform.GetWorldPosition(uid).Y < oven.ZoneTop;
    }

    private MedievalOvenRecipe? FindByInput(MedievalOvenComponent oven, EntityUid item)
    {
        var id = MetaData(item).EntityPrototype?.ID;
        foreach (var recipe in oven.Recipes)
        {
            if (recipe.Input.Id == id)
                return recipe;
        }

        return null;
    }

    private MedievalOvenRecipe? FindByResult(MedievalOvenComponent oven, EntityUid item)
    {
        var id = MetaData(item).EntityPrototype?.ID;
        foreach (var recipe in oven.Recipes)
        {
            if (recipe.Result.Id == id)
                return recipe;
        }

        return null;
    }

    private MedievalOvenReady GetReady(MedievalOvenComponent oven)
    {
        if (oven.Slot.ContainedEntity is not { } item)
            return MedievalOvenReady.None;

        if (FindByResult(oven, item) != null)
            return MedievalOvenReady.Ready;

        var id = MetaData(item).EntityPrototype?.ID;
        foreach (var recipe in oven.Recipes)
        {
            if (recipe.Burnt.Id == id)
                return MedievalOvenReady.Burnt;
        }

        return MedievalOvenReady.None;
    }

    private void SetDoor(EntityUid uid, MedievalOvenComponent oven, bool open)
    {
        if (oven.DoorOpen == open)
            return;

        oven.DoorOpen = open;
        _audio.PlayPvs(oven.DoorSound, uid);
        UpdateVisuals(uid, oven);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<MedievalOvenComponent, MedievalHearthComponent>();
        while (query.MoveNext(out var uid, out var oven, out var hearth))
        {
            oven.TickTimer += frameTime;
            if (oven.TickTimer < TickInterval)
                continue;

            var elapsed = oven.TickTimer;
            oven.TickTimer = 0f;

            UpdateFire(uid, oven, hearth);

            if (oven.DoorOpen || !_hearth.IsLit(hearth) || oven.Slot.ContainedEntity is not { } item)
                continue;

            TickBaking(uid, oven, item, elapsed);
        }
    }

    private void TickBaking(EntityUid uid, MedievalOvenComponent oven, EntityUid item, float elapsed)
    {
        if (FindByInput(oven, item) is { } raw)
        {
            oven.Progress += elapsed;
            if (oven.Progress < raw.Time)
                return;

            Replace(uid, oven, item, raw.Result);
            oven.ReadyTimer = 0f;
            _audio.PlayPvs(oven.ReadySound, uid);
            return;
        }

        if (FindByResult(oven, item) is not { } done)
            return;

        oven.ReadyTimer += elapsed;
        if (oven.ReadyTimer >= oven.BurnAfter)
            Replace(uid, oven, item, done.Burnt);
    }

    private void Replace(EntityUid uid, MedievalOvenComponent oven, EntityUid item, EntProtoId result)
    {
        Del(item);
        var baked = SpawnInContainerOrDrop(result, uid, oven.ContainerId);

        // hot until it leaves the oven and cools down
        if (TryComp<DamageOnInteractComponent>(baked, out var hot) && HasComp<MedievalCoolingComponent>(baked))
            _damageOnInteract.SetIsDamageActiveTo((baked, hot), true);

        UpdateVisuals(uid, oven);
    }

    private void UpdateFire(EntityUid uid, MedievalOvenComponent oven, MedievalHearthComponent hearth)
    {
        var fire = MedievalOvenFire.None;
        if (_hearth.IsLit(hearth))
        {
            if (!oven.DoorOpen)
                fire = MedievalOvenFire.Seam;
            else
                fire = hearth.State == MedievalHearthState.Burning ? MedievalOvenFire.Open : MedievalOvenFire.OpenLow;
        }

        if (fire == oven.VisualFire)
            return;

        oven.VisualFire = fire;
        _appearance.SetData(uid, MedievalOvenVisuals.Fire, fire);
    }

    private void UpdateVisuals(EntityUid uid, MedievalOvenComponent oven)
    {
        var state = oven.NoItemState;
        if (oven.DoorOpen && oven.Slot.ContainedEntity is { } item
            && MetaData(item).EntityPrototype?.ID is { } id
            && oven.ItemStates.TryGetValue(id, out var itemState))
        {
            state = itemState;
        }

        _appearance.SetData(uid, MedievalOvenVisuals.Door, oven.DoorOpen);
        _appearance.SetData(uid, MedievalOvenVisuals.Item, state);
        _appearance.SetData(uid, MedievalOvenVisuals.Ready, GetReady(oven));

        if (TryComp<MedievalHearthComponent>(uid, out var hearth))
            UpdateFire(uid, oven, hearth);
    }
}
