using Content.Shared.Destructible;
using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalPanSystem : EntitySystem
{
    private const float TickInterval = 1f;

    [Dependency] private readonly MedievalCookChamberSystem _chamber = default!;
    [Dependency] private readonly MedievalHearthSystem _hearth = default!;
    [Dependency] private readonly MedievalStoveAimSystem _aim = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MedievalPanComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<MedievalPanComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MedievalPanComponent, InteractUsingEvent>(OnInteractUsing,
            before: new[] { typeof(MedievalCookingPotSystem) });
        SubscribeLocalEvent<MedievalPanComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<MedievalPanComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<MedievalPanComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MedievalPanComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<MedievalPanComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnInit(EntityUid uid, MedievalPanComponent pan, ComponentInit args)
    {
        _chamber.Init(uid, pan.Chamber);
    }

    private void OnMapInit(EntityUid uid, MedievalPanComponent pan, MapInitEvent args)
    {
        UpdateVisuals(uid, pan);
    }

    private void OnInteractUsing(EntityUid uid, MedievalPanComponent pan, InteractUsingEvent args)
    {
        if (args.Handled || !_chamber.InZone(uid, pan.Chamber, args.ClickLocation)
            || _chamber.FindByInput(pan.Chamber, args.Used) == null)
            return;

        args.Handled = true;
        if (_chamber.TryInsert(uid, pan.Chamber, args.User, args.Used))
            UpdateVisuals(uid, pan);
    }

    // an empty hand aimed at the pan takes finished food
    private void OnInteractHand(EntityUid uid, MedievalPanComponent pan, InteractHandEvent args)
    {
        if (args.Handled || pan.Chamber.Slot.ContainedEntity is not { } item
            || _chamber.GetReady(pan.Chamber) == MedievalOvenReady.None)
            return;

        if (_aim.TryGetAim(args.User, uid, out var aim) && !_chamber.InZone(uid, pan.Chamber, aim))
            return;

        args.Handled = true;
        _chamber.TryTake(pan.Chamber, args.User, item);
    }

    private void OnGetVerbs(EntityUid uid, MedievalPanComponent pan, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract
            || pan.Chamber.Slot.ContainedEntity is not { } item)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("medieval-pan-verb-take"),
            Act = () => _chamber.TryTake(pan.Chamber, user, item)
        });
    }

    private void OnExamined(EntityUid uid, MedievalPanComponent pan, ExaminedEvent args)
    {
        if (args.IsInDetailsRange && pan.Chamber.Slot.ContainedEntity is { } item)
            args.PushMarkup(Loc.GetString("medieval-pan-examine-item", ("item", MetaData(item).EntityName)));
    }

    private void OnDestroyed(EntityUid uid, MedievalPanComponent pan, DestructionEventArgs args)
    {
        _chamber.Empty(uid, pan.Chamber);
    }

    private void OnRemoved(Entity<MedievalPanComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.Chamber.ContainerId || TerminatingOrDeleted(ent))
            return;

        _chamber.StartCooling(args.Entity);

        // raw turning into cooked keeps sizzling
        if (!TerminatingOrDeleted(args.Entity))
            SetFrying(ent, ent.Comp, false);

        UpdateVisuals(ent, ent.Comp);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<MedievalPanComponent, MedievalHearthComponent>();
        while (query.MoveNext(out var uid, out var pan, out var hearth))
        {
            pan.TickTimer += frameTime;
            if (pan.TickTimer < TickInterval)
                continue;

            var elapsed = pan.TickTimer;
            pan.TickTimer = 0f;

            var lit = _hearth.IsLit(hearth);
            var item = pan.Chamber.Slot.ContainedEntity;
            SetCooking(uid, pan, lit && item != null && _chamber.FindByInput(pan.Chamber, item.Value) != null);
            SetFrying(uid, pan, lit && item != null && _chamber.GetReady(pan.Chamber) != MedievalOvenReady.Burnt);

            if (lit && _chamber.Tick(uid, pan.Chamber, elapsed))
                UpdateVisuals(uid, pan);
        }
    }

    private void SetCooking(EntityUid uid, MedievalPanComponent pan, bool cooking)
    {
        if (pan.Cooking == cooking)
            return;

        pan.Cooking = cooking;
        _appearance.SetData(uid, MedievalPanVisuals.Cooking, cooking);
    }

    // sizzles while lit and the food is not burnt
    private void SetFrying(EntityUid uid, MedievalPanComponent pan, bool frying)
    {
        if (!frying)
        {
            pan.FryStream = _audio.Stop(pan.FryStream);
            return;
        }

        if (pan.FryStream == null && pan.FrySound != null)
            pan.FryStream = _audio.PlayPvs(pan.FrySound, uid, pan.FrySound.Params.WithLoop(true))?.Entity;
    }

    private void UpdateVisuals(EntityUid uid, MedievalPanComponent pan)
    {
        _appearance.SetData(uid, MedievalPanVisuals.Item, _chamber.GetItemState(pan.Chamber));
        _appearance.SetData(uid, MedievalPanVisuals.Ready, _chamber.GetReady(pan.Chamber));
    }
}
