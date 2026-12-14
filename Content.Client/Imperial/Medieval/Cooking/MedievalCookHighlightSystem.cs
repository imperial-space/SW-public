using Content.Client.Gameplay;
using Content.Client.Viewport;
using Content.Shared.ActionBlocker;
using Content.Shared.Chemistry.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Content.Shared.Whitelist;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Client.Imperial.Medieval.Cooking;

// lights the part of a stove that a click would use
public sealed class MedievalCookHighlightSystem : EntitySystem
{
    // a stove is one tile, skip the click lookup when the mouse is farther
    private const float NearMouse = 1f;

    private static readonly Enum DoorKey = MedievalOvenVisuals.Door;
    private static readonly Enum PanReadyKey = MedievalPanVisuals.Ready;
    private static readonly Enum PotStateKey = MedievalPotVisuals.State;

    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IStateManager _state = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    private EntityUid? _litEntity;
    private string? _litLayer;

    private EntityUid? _aimStove;
    private AimPart _aimPart;

    public override void Shutdown()
    {
        base.Shutdown();
        SetLit(null, null);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        string? layer = null;
        var stove = FindHovered(out var player, out var mouse);
        if (stove is { } uid && TryComp(uid, out MedievalCookHighlightComponent? highlight))
            layer = PickLayer(uid, highlight, player, mouse);

        SetLit(layer == null ? null : stove, layer);
        SendAim(stove, mouse);
    }

    // the server needs it for empty hand clicks, sent only when the part changes
    private void SendAim(EntityUid? stove, MapCoordinates mouse)
    {
        if (stove is not { } uid || !TryComp(uid, out MedievalOvenComponent? oven))
        {
            _aimStove = null;
            return;
        }

        var click = _transform.ToCoordinates(mouse);
        var part = GetPart(uid, oven, Transform(uid).Coordinates, click);
        if (uid == _aimStove && part == _aimPart)
            return;

        _aimStove = uid;
        _aimPart = part;
        RaiseNetworkEvent(new MedievalStoveAimEvent(GetNetEntity(uid), GetNetCoordinates(click)));
    }

    private AimPart GetPart(EntityUid uid, MedievalOvenComponent oven, EntityCoordinates own, EntityCoordinates click)
    {
        if (MedievalStoveZones.Contains(_transform, own, oven.Chamber.Zone, click))
            return AimPart.Oven;

        if (TryComp<MedievalPanComponent>(uid, out var pan) && MedievalStoveZones.Contains(_transform, own, pan.Chamber.Zone, click))
            return AimPart.Pan;

        return AimPart.Other;
    }

    private EntityUid? FindHovered(out EntityUid player, out MapCoordinates mouse)
    {
        player = default;
        mouse = MapCoordinates.Nullspace;

        if (_player.LocalEntity is not { } local
            || _state.CurrentState is not GameplayStateBase screen
            || _ui.CurrentlyHovered is not IViewportControl viewport
            || !_input.MouseScreenPosition.IsValid)
            return null;

        player = local;
        if (!_actionBlocker.CanComplexInteract(player))
            return null;

        mouse = viewport.PixelToMap(_input.MouseScreenPosition.Position);
        if (!AnyStoveNear(mouse))
            return null;

        var hovered = viewport is ScalingViewport scaling
            ? screen.GetClickedEntity(mouse, scaling.Eye)
            : screen.GetClickedEntity(mouse);

        if (hovered is not { } uid || !HasComp<MedievalCookHighlightComponent>(uid)
            || !_interaction.InRangeUnobstructed(player, uid))
            return null;

        return uid;
    }

    private bool AnyStoveNear(MapCoordinates mouse)
    {
        var query = EntityQueryEnumerator<MedievalCookHighlightComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapID != mouse.MapId)
                continue;

            if ((_transform.GetWorldPosition(xform) - mouse.Position).LengthSquared() < NearMouse * NearMouse)
                return true;
        }

        return false;
    }

    // same order and rules as the server handlers
    private string? PickLayer(EntityUid uid, MedievalCookHighlightComponent highlight, EntityUid player, MapCoordinates mouse)
    {
        TryComp<MedievalOvenComponent>(uid, out var oven);
        TryComp<MedievalPanComponent>(uid, out var pan);
        TryComp<MedievalCookingPotComponent>(uid, out var pot);

        var own = Transform(uid).Coordinates;
        var click = _transform.ToCoordinates(mouse);

        if (_hands.GetActiveItem(player) is not { } held)
        {
            if (pan != null && PanReady(uid) && MedievalStoveZones.Contains(_transform, own, pan.Chamber.Zone, click))
                return highlight.PanLayer;

            return oven != null && MedievalStoveZones.Contains(_transform, own, oven.Chamber.Zone, click)
                ? highlight.OvenLayer
                : null;
        }

        if (oven != null)
        {
            var open = _appearance.TryGetData<bool>(uid, DoorKey, out var door) && door;
            if (TryComp<MedievalHearthComponent>(uid, out var hearth) && IsFuel(hearth, held))
                return open ? highlight.OvenLayer : null;

            if (open && FitsChamber(uid, oven.Chamber, held, own, click))
                return highlight.OvenLayer;
        }

        if (pan != null && FitsChamber(uid, pan.Chamber, held, own, click))
            return highlight.PanLayer;

        if (pot != null && PotTakes(uid, pot, held, own, click))
            return highlight.PotLayer;

        return null;
    }

    private bool FitsChamber(EntityUid uid, MedievalCookChamber chamber, EntityUid held, EntityCoordinates own, EntityCoordinates click)
    {
        if (!MedievalStoveZones.Contains(_transform, own, chamber.Zone, click)
            || chamber.FindInput(MetaData(held).EntityPrototype?.ID) == null)
            return false;

        return !_container.TryGetContainer(uid, chamber.ContainerId, out var slot) || slot.ContainedEntities.Count == 0;
    }

    private bool PotTakes(EntityUid uid, MedievalCookingPotComponent pot, EntityUid held, EntityCoordinates own, EntityCoordinates click)
    {
        var isBowl = _whitelist.IsWhitelistPass(pot.BowlWhitelist, held);
        var inZone = MedievalStoveZones.Contains(_transform, own, pot.Zone, click);
        _appearance.TryGetData<MedievalPotState>(uid, PotStateKey, out var state);
        var done = state is MedievalPotState.Ready or MedievalPotState.Burnt;

        if (isBowl && inZone && done)
            return true;

        // anything else that pours goes into the pot from any spot
        if (HasComp<SolutionTransferComponent>(held))
            return true;

        if (!inZone || isBowl)
            return false;

        return !done && _whitelist.IsWhitelistPass(pot.IngredientWhitelist, held)
            && !_whitelist.IsBlacklistPass(pot.IngredientBlacklist, held);
    }

    private bool PanReady(EntityUid uid)
    {
        return _appearance.TryGetData<MedievalOvenReady>(uid, PanReadyKey, out var ready)
            && ready != MedievalOvenReady.None;
    }

    // same check as MedievalHearthSystem.IsFuel on the server
    private bool IsFuel(MedievalHearthComponent hearth, EntityUid held)
    {
        if (TryComp<StackComponent>(held, out var stack))
            return hearth.StackFuels.ContainsKey(stack.StackTypeId);

        return MetaData(held).EntityPrototype is { } proto && hearth.Fuels.ContainsKey(proto.ID);
    }

    private void SetLit(EntityUid? uid, string? layer)
    {
        if (uid == _litEntity && layer == _litLayer)
            return;

        if (_litEntity is { } old && _litLayer != null && !TerminatingOrDeleted(old))
            _sprite.LayerSetVisible(old, _litLayer, false);

        _litEntity = uid;
        _litLayer = layer;

        if (uid is { } lit && layer != null)
            _sprite.LayerSetVisible(lit, layer, true);
    }

    private enum AimPart : byte
    {
        Other,
        Oven,
        Pan
    }
}
