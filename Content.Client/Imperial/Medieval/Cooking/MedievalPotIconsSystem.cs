using System.Numerics;
using Content.Client.Eye;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Cooking;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Cooking;

public sealed class MedievalPotIconsSystem : EntitySystem
{
    private const float ShowRange = 7f;
    // bigger than ShowRange so icons don't flicker at the edge
    private const float HideRange = 8f;
    private const float HoverRadius = 0.6f;
    private const string ViewportContainer = "ViewportContainer";
    private const int HashPrime = 397;

    // boxed once, read every frame
    private static readonly Enum StateKey = MedievalPotVisuals.State;
    private static readonly Enum ResultKey = MedievalPotVisuals.Result;
    private static readonly Enum PortionsKey = MedievalPotVisuals.Portions;
    private static readonly Enum WaterKey = MedievalPotVisuals.Water;
    private static readonly Enum MaxWaterKey = MedievalPotVisuals.MaxWater;
    private static readonly Enum OtherLiquidKey = MedievalPotVisuals.OtherLiquid;
    private static readonly TimeSpan SightCheckInterval = TimeSpan.FromSeconds(0.25);

    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private readonly Dictionary<EntityUid, MedievalPotIcons> _shown = new();
    private readonly LayoutContainer _root = new() { MouseFilter = Control.MouseFilterMode.Ignore };
    private Control? _screen;

    private readonly HashSet<EntityUid> _near = new();
    private readonly List<EntityUid> _gone = new();
    private readonly List<MedievalPotIcons.Entry> _entries = new();

    public override void Initialize()
    {
        base.Initialize();

        // after eye lerp, or icons lag behind a moving player
        UpdatesAfter.Add(typeof(EyeLerpingSystem));
        UpdatesAfter.Add(typeof(SharedEyeSystem));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _shown.Clear();
        _root.RemoveAllChildren();
        _root.Orphan();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _near.Clear();
        AttachRoot();

        if (_player.LocalEntity is { } player && TryComp(player, out TransformComponent? playerXform))
            ShowNearPots(player, playerXform);

        RemoveFarPots();
    }

    // the HUD layout can change, so check every frame
    private void AttachRoot()
    {
        var screen = _ui.ActiveScreen;
        if (screen == _screen && _root.Parent != null)
            return;

        _screen = screen;
        _root.Orphan();

        Control parent = _ui.WindowRoot;
        if (screen != null)
        {
            try
            {
                parent = screen.FindControl<LayoutContainer>(ViewportContainer);
            }
            catch (ArgumentException)
            {
                // no usual game view, use the window layer
            }
        }

        parent.AddChild(_root);
        LayoutContainer.SetAnchorPreset(_root, LayoutContainer.LayoutPreset.Wide);
    }

    private void ShowNearPots(EntityUid player, TransformComponent playerXform)
    {
        var map = playerXform.MapID;
        var playerPos = _transform.GetWorldPosition(playerXform);
        var mouse = _eye.PixelToMap(_input.MouseScreenPosition);
        var canTake = _hands.TryGetEmptyHand(player, out _);
        var wallsHide = _examine.IsOccluded(player);

        var query = EntityQueryEnumerator<MedievalCookingPotComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var pot, out var xform))
        {
            if (xform.MapID != map)
                continue;

            var worldPos = _transform.GetWorldPosition(xform);
            var distance = (worldPos - playerPos).LengthSquared();
            var shown = _shown.TryGetValue(uid, out var icons);
            if (distance > (shown ? HideRange * HideRange : ShowRange * ShowRange))
                continue;

            _near.Add(uid);
            icons ??= AddIcons(uid);
            icons.Interactive = canTake;

            // ray cast, so not every frame
            if (_timing.RealTime >= icons.NextSightCheck)
            {
                icons.NextSightCheck = _timing.RealTime + SightCheckInterval;
                icons.Visible = !wallsHide || _examine.InRangeUnOccluded(player, uid, HideRange);
            }

            Place(icons, worldPos, pot.IconsOffset);

            icons.PotHovered = mouse.MapId == map && IsHovered(pot, xform, worldPos, mouse);

            // state first so ingredients sink before they vanish
            SyncState(uid, icons);
            SyncContents(uid, pot, icons);
        }
    }

    // a pot on a stove has its own part of the sprite
    private bool IsHovered(MedievalCookingPotComponent pot, TransformComponent xform, Vector2 worldPos, MapCoordinates mouse)
    {
        if (pot.Zone == null)
            return (mouse.Position - worldPos).LengthSquared() < HoverRadius * HoverRadius;

        return MedievalStoveZones.Contains(_transform, xform.Coordinates, pot.Zone, _transform.ToCoordinates(mouse));
    }

    private MedievalPotIcons AddIcons(EntityUid pot)
    {
        var icons = new MedievalPotIcons();
        icons.TryTake = item => RequestTake(pot, item);
        _shown.Add(pot, icons);
        _root.AddChild(icons);
        return icons;
    }

    // the offset is on screen, a rotated grid must not turn it
    private void Place(MedievalPotIcons icons, Vector2 worldPos, Vector2 offset)
    {
        var scale = _root.UIScale;
        var onScreen = _eye.WorldToScreen(worldPos) / scale;
        var tile = (_eye.WorldToScreen(worldPos + Vector2.UnitX) / scale - onScreen).Length();
        icons.Place(onScreen + new Vector2(offset.X, -offset.Y) * tile, tile);
    }

    private void SyncContents(EntityUid uid, MedievalCookingPotComponent pot, MedievalPotIcons icons)
    {
        if (!_container.TryGetContainer(uid, pot.ContainerId, out var container))
            return;

        // indexed loop, foreach allocates here
        var items = container.ContainedEntities;
        var signature = items.Count;
        for (var i = 0; i < items.Count; i++)
        {
            signature = unchecked(signature * HashPrime ^ items[i].GetHashCode());
        }

        if (signature == icons.Signature)
            return;

        _entries.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            // not sent by the server yet, retry next frame
            if (!TryComp(items[i], out MetaDataComponent? meta) || meta.EntityPrototype == null)
            {
                signature = -1;
                continue;
            }

            AddEntry(meta.EntityPrototype.ID, meta.EntityName, items[i]);
        }

        icons.Signature = signature;
        icons.SetContents(_entries);
    }

    private void AddEntry(string prototype, string name, EntityUid item)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.Prototype != prototype)
                continue;

            entry.Count++;
            entry.Item = item;
            _entries[i] = entry;
            return;
        }

        _entries.Add(new MedievalPotIcons.Entry { Prototype = prototype, Name = name, Item = item, Count = 1 });
    }

    private void SyncState(EntityUid uid, MedievalPotIcons icons)
    {
        if (!TryComp(uid, out AppearanceComponent? appearance))
            return;

        _appearance.TryGetData<MedievalPotState>(uid, StateKey, out var state, appearance);
        _appearance.TryGetData<string>(uid, ResultKey, out var result, appearance);
        _appearance.TryGetData<int>(uid, PortionsKey, out var portions, appearance);
        _appearance.TryGetData<int>(uid, WaterKey, out var water, appearance);
        _appearance.TryGetData<int>(uid, MaxWaterKey, out var maxWater, appearance);
        _appearance.TryGetData<int>(uid, OtherLiquidKey, out var other, appearance);

        var done = state is MedievalPotState.Ready or MedievalPotState.Burnt && !string.IsNullOrEmpty(result);
        icons.SetDish(done ? result : null, portions);
        icons.SetWater(water, maxWater, other);
    }

    private void RemoveFarPots()
    {
        _gone.Clear();
        foreach (var uid in _shown.Keys)
        {
            if (!_near.Contains(uid))
                _gone.Add(uid);
        }

        foreach (var uid in _gone)
        {
            _shown.Remove(uid, out var icons);
            icons?.Orphan();
        }
    }

    private bool RequestTake(EntityUid pot, EntityUid item)
    {
        // client check only, the server decides
        if (_player.LocalEntity is not { } player || !_hands.TryGetEmptyHand(player, out _))
            return false;

        RaiseNetworkEvent(new MedievalPotTakeRequestEvent(GetNetEntity(pot), GetNetEntity(item)));
        return true;
    }
}
