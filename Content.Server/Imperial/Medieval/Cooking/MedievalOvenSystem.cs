using Content.Server.Popups;
using Content.Shared.Destructible;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalOvenSystem : EntitySystem
{
    private const float TickInterval = 1f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MedievalCookChamberSystem _chamber = default!;
    [Dependency] private readonly MedievalHearthSystem _hearth = default!;
    [Dependency] private readonly MedievalStoveAimSystem _aim = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPointLightSystem _lights = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalOvenComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<MedievalOvenComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MedievalOvenComponent, InteractUsingEvent>(OnInteractUsing,
            before: new[] { typeof(MedievalHearthSystem), typeof(MedievalCookingPotSystem) });
        SubscribeLocalEvent<MedievalOvenComponent, InteractHandEvent>(OnInteractHand,
            after: new[] { typeof(MedievalPanSystem) });
        SubscribeLocalEvent<MedievalOvenComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<MedievalOvenComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MedievalOvenComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<MedievalOvenComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnInit(EntityUid uid, MedievalOvenComponent oven, ComponentInit args)
    {
        _chamber.Init(uid, oven.Chamber);
    }

    private void OnMapInit(EntityUid uid, MedievalOvenComponent oven, MapInitEvent args)
    {
        _lights.SetEnergy(uid, oven.ClosedLightEnergy);
        UpdateVisuals(uid, oven);
    }

    private void OnInteractUsing(EntityUid uid, MedievalOvenComponent oven, InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        // wood goes into the firebox too
        if (!oven.DoorOpen && TryComp<MedievalHearthComponent>(uid, out var hearth) && _hearth.IsFuel(hearth, args.Used))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("medieval-oven-closed"), uid, args.User);
            return;
        }

        // other food falls through to the pan and the pot
        if (!_chamber.InZone(uid, oven.Chamber, args.ClickLocation) || _chamber.FindByInput(oven.Chamber, args.Used) == null)
            return;

        args.Handled = true;

        if (!oven.DoorOpen)
        {
            _popup.PopupEntity(Loc.GetString("medieval-oven-closed"), uid, args.User);
            return;
        }

        if (_chamber.TryInsert(uid, oven.Chamber, args.User, args.Used))
            UpdateVisuals(uid, oven);
    }

    private void OnInteractHand(EntityUid uid, MedievalOvenComponent oven, InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (_aim.TryGetAim(args.User, uid, out var aim) && !_chamber.InZone(uid, oven.Chamber, aim))
            return;

        args.Handled = true;
        ToggleDoor(uid, oven);
    }

    private void OnGetVerbs(EntityUid uid, MedievalOvenComponent oven, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(oven.DoorOpen ? "medieval-oven-verb-close" : "medieval-oven-verb-open"),
            Priority = 1,
            Act = () => ToggleDoor(uid, oven)
        });

        // alt click takes the food out, a plain click works the door
        if (!oven.DoorOpen || !args.CanComplexInteract || oven.Chamber.Slot.ContainedEntity is not { } item)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("medieval-oven-verb-take"),
            Priority = 2,
            Act = () => _chamber.TryTake(oven.Chamber, user, item)
        });
    }

    private void OnExamined(EntityUid uid, MedievalOvenComponent oven, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(oven.DoorOpen ? "medieval-oven-examine-open" : "medieval-oven-examine-closed"));

        if (oven.Chamber.Slot.ContainedEntity is { } item)
            args.PushMarkup(Loc.GetString("medieval-oven-examine-item", ("item", MetaData(item).EntityName)));
    }

    private void OnDestroyed(EntityUid uid, MedievalOvenComponent oven, DestructionEventArgs args)
    {
        _chamber.Empty(uid, oven.Chamber);
    }

    private void OnRemoved(Entity<MedievalOvenComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.Chamber.ContainerId || TerminatingOrDeleted(ent))
            return;

        _chamber.StartCooling(args.Entity);
        UpdateVisuals(ent, ent.Comp);
    }

    private void ToggleDoor(EntityUid uid, MedievalOvenComponent oven)
    {
        if (_timing.CurTime < oven.NextDoorToggle)
            return;

        SetDoor(uid, oven, !oven.DoorOpen);
    }

    private void SetDoor(EntityUid uid, MedievalOvenComponent oven, bool open)
    {
        if (oven.DoorOpen == open)
            return;

        oven.DoorOpen = open;
        oven.NextDoorToggle = _timing.CurTime + TimeSpan.FromSeconds(oven.DoorCooldown);
        _audio.PlayPvs(oven.DoorSound, uid);
        _lights.SetEnergy(uid, open ? oven.OpenLightEnergy : oven.ClosedLightEnergy);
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

            if (oven.DoorOpen || !_hearth.IsLit(hearth))
                continue;

            if (_chamber.Tick(uid, oven.Chamber, elapsed))
                UpdateVisuals(uid, oven);
        }
    }

    private void UpdateFire(EntityUid uid, MedievalOvenComponent oven, MedievalHearthComponent hearth)
    {
        var fire = MedievalOvenFire.None;
        if (_hearth.IsLit(hearth))
        {
            if (!oven.DoorOpen)
                fire = MedievalOvenFire.Seam;
            else
                fire = hearth.State == MedievalHearthState.Dying ? MedievalOvenFire.OpenLow : MedievalOvenFire.Open;
        }

        if (fire == oven.VisualFire)
            return;

        oven.VisualFire = fire;
        _appearance.SetData(uid, MedievalOvenVisuals.Fire, fire);
    }

    private void UpdateVisuals(EntityUid uid, MedievalOvenComponent oven)
    {
        var state = oven.DoorOpen ? _chamber.GetItemState(oven.Chamber) : oven.Chamber.NoItemState;

        _appearance.SetData(uid, MedievalOvenVisuals.Door, oven.DoorOpen);
        _appearance.SetData(uid, MedievalOvenVisuals.Item, state);
        _appearance.SetData(uid, MedievalOvenVisuals.Ready, _chamber.GetReady(oven.Chamber));

        if (TryComp<MedievalHearthComponent>(uid, out var hearth))
            UpdateFire(uid, oven, hearth);
    }
}
