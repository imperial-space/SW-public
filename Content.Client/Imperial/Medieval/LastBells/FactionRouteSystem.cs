using System.Numerics;
using Content.Shared.Imperial.Medieval.Factions;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Client.Imperial.Medieval.LastBells;

public sealed class FactionRouteSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private RouteOverlay? _overlay;
    public MapCoordinates? Waypoint { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<FactionWaypointEvent>(OnWaypoint);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(_ => Clear());
    }

    private void OnWaypoint(FactionWaypointEvent ev)
    {
        if (_player.LocalEntity is not { } user || GetNetEntity(user) != ev.User)
            return;
        if (ev.Waypoint == null)
        {
            Clear();
            return;
        }
        Waypoint = ev.Waypoint;
        if (_overlay == null)
        {
            _overlay = new RouteOverlay(this, _resources);
            _overlays.AddOverlay(_overlay);
        }
    }

    private void Clear()
    {
        Waypoint = null;
        if (_overlay != null)
            _overlays.RemoveOverlay(_overlay);
        _overlay = null;
    }

    public override void Shutdown()
    {
        Clear();
        base.Shutdown();
    }

    private sealed class RouteOverlay(FactionRouteSystem system, IResourceCache resources) : Overlay
    {
        private static readonly Color Ink = new(45, 28, 20, 230);
        private static readonly Color Gold = new(248, 198, 102);
        private static readonly Color Light = new(255, 237, 182);
        private readonly Font _font = new VectorFont(resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf"), 11);
        private int _distance = -1;
        private string _label = string.Empty;
        private float _width;

        public override OverlaySpace Space => OverlaySpace.ScreenSpace;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (args.ViewportControl == null || system.Waypoint is not { } point || point.MapId != args.MapId ||
                system._player.LocalEntity is not { } user)
                return;
            var origin = system._transform.GetMapCoordinates(user);
            if (origin.MapId != point.MapId)
                return;

            var screen = args.ViewportControl.GetWorldToScreenMatrix();
            var actor = Vector2.Transform(origin.Position, screen);
            var target = Vector2.Transform(point.Position, screen);
            var offset = target - actor;
            var nearby = offset.LengthSquared() <= 128 * 128;
            var forward = nearby ? Vector2.UnitY : Vector2.Normalize(offset);
            var side = new Vector2(-forward.Y, forward.X);
            var tip = nearby ? target - forward * 22 : actor + forward * 96;
            var handle = args.ScreenHandle;
            DrawArrow(handle, tip + forward * 3, forward, side, 1.32f, Ink);
            DrawArrow(handle, tip, forward, side, 1f, Gold);
            handle.DrawLine(tip, tip - forward * 12, Light);
            if (nearby)
                return;

            var distance = (int) Math.Round(Vector2.Distance(origin.Position, point.Position));
            if (distance != _distance)
            {
                _distance = distance;
                _label = system.Loc.GetString("campaign-path-distance", ("n", distance));
                _width = 0;
                foreach (var rune in _label.EnumerateRunes())
                    _width += _font.GetCharMetrics(rune, 1)?.Advance ?? 0;
            }

            var label = tip - forward * 10 + Vector2.UnitY * (forward.Y < 0 ? -23 : 23);
            var half = new Vector2(_width / 2 + 5, 10);
            handle.DrawRect(new UIBox2(label - half, label + half), Ink);
            handle.DrawString(_font, label - new Vector2(_width / 2, 10), _label, 1, Light);
        }

        private static void DrawArrow(DrawingHandleScreen handle, Vector2 tip, Vector2 forward, Vector2 side,
            float scale, Color color)
        {
            var tail = tip - forward * (18 * scale);
            var notch = tip - forward * (12 * scale);
            var wing = side * (9 * scale);
            ReadOnlySpan<Vector2> vertices = [tip, tail + wing, notch, tip, notch, tail - wing];
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, vertices, color);
        }
    }
}
