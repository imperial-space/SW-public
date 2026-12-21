using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Imperial.Medieval.Boss;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.Boss;

/// <summary>
/// Draws cosmetic fire smoke that gradually fills the ifrit maze while its heart is still alive.
/// The visual density follows the networked <see cref="IfritLabyrinthSmokeComponent.Progress"/> value.
/// </summary>
public sealed class IfritLabyrinthSmokeOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Unshaded = "unshaded";
    private static readonly ResPath SmokeRsi = new("/Textures/Effects/chemsmoke.rsi");
    private const int MaxPuffs = 130;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private readonly IEntityManager _entities;
    private readonly SharedTransformSystem _transform;
    private readonly IResourceCache _resources;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance _shader;

    private Texture[]? _frames;
    private bool _texturesTried;

    public IfritLabyrinthSmokeOverlay(IEntityManager entities, IResourceCache resources, IPrototypeManager prototypes,
        IGameTiming timing)
    {
        _entities = entities;
        _transform = entities.System<SharedTransformSystem>();
        _resources = resources;
        _timing = timing;
        _shader = prototypes.Index(Unshaded).Instance();
        ZIndex = 865;
    }

    private void EnsureTextures()
    {
        if (_texturesTried)
            return;

        _texturesTried = true;
        if (!_resources.TryGetResource<RSIResource>(SmokeRsi, out var resource) ||
            !resource.RSI.TryGetState("chemsmoke", out var state) ||
            state.DelayCount <= 0)
        {
            return;
        }

        var frames = new Texture[state.DelayCount];
        for (var i = 0; i < state.DelayCount; i++)
            frames[i] = state.GetFrame(RsiDirection.South, i);
        _frames = frames;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        EnsureTextures();
        if (_frames is not { Length: > 0 } frames)
            return;

        var handle = args.WorldHandle;
        var time = (float)_timing.RealTime.TotalSeconds;
        var query = _entities.AllEntityQueryEnumerator<IfritLabyrinthSmokeComponent, TransformComponent>();

        handle.UseShader(_shader);
        while (query.MoveNext(out var uid, out var smoke, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var progress = Math.Clamp(smoke.Progress, 0f, 1f);
            if (progress <= 0.005f)
                continue;

            var center = _transform.GetWorldPosition(xform);
            var half = MathF.Max(1f, smoke.HalfExtent);
            if (!Box2.CenteredAround(center, new Vector2((half + 2f) * 2f)).Intersects(args.WorldAABB))
                continue;

            DrawSmoke(handle, frames, center, half, progress, time, (uint)uid.Id);
        }

        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(null);
    }

    private static void DrawSmoke(DrawingHandleWorld handle, Texture[] frames, Vector2 center, float halfExtent,
        float progress, float time, uint seed)
    {
        var pixelsPerMeter = EyeManager.PixelsPerMeter;

        for (var i = 0; i < MaxPuffs; i++)
        {
            // More puffs become visible as the smoke fills the maze, starting sparse and ending dense.
            if (Rand(seed, i, 1) > progress * 1.12f)
                continue;

            var baseLocal = new Vector2(
                (Rand(seed, i, 2) * 2f - 1f) * halfExtent,
                (Rand(seed, i, 3) * 2f - 1f) * halfExtent);

            var life = Lerp(7f, 14f, Rand(seed, i, 4));
            var phase = Rand(seed, i, 5) * life;
            var age = (time + phase) % life;
            var t = age / life;
            var fade = MathF.Sin(t * MathF.PI);
            if (fade <= 0.001f)
                continue;

            var driftAngle = Rand(seed, i, 6) * MathF.PI * 2f;
            var drift = (t - 0.5f) * Lerp(0.5f, 1.8f, Rand(seed, i, 7));
            var swirl = MathF.Sin(time * 0.35f + Rand(seed, i, 8) * MathF.PI * 2f) * 0.35f;
            var local = baseLocal + new Vector2(MathF.Cos(driftAngle), MathF.Sin(driftAngle)) * drift +
                        new Vector2(-MathF.Sin(driftAngle), MathF.Cos(driftAngle)) * swirl;

            var edgeDistance = MathF.Min(halfExtent - MathF.Abs(local.X), halfExtent - MathF.Abs(local.Y));
            var edgeFade = Math.Clamp(edgeDistance / 1.8f, 0f, 1f);
            if (edgeFade <= 0f)
                continue;

            var size = Lerp(2.4f, 4.4f, Rand(seed, i, 9)) * (0.75f + 0.25f * progress);
            var half = new Vector2(frames[0].Size.X, frames[0].Size.Y) / pixelsPerMeter * (size * 0.5f);

            var frameIndex = (int)((time * 0.35f + Rand(seed, i, 10) * frames.Length) % frames.Length);
            if (frameIndex < 0)
                frameIndex += frames.Length;
            frameIndex %= frames.Length;
            var frame = frames[frameIndex];

            var alpha = (0.11f + 0.19f * progress) * fade * edgeFade * Lerp(0.65f, 1f, Rand(seed, i, 11));
            var color = new Color(0.24f, 0.16f, 0.15f, alpha);
            var rotation = (Rand(seed, i, 12) - 0.5f) * 0.8f + MathF.Sin(time * 0.25f + i * 0.7f) * 0.15f;

            handle.SetTransform(Matrix3x2.CreateRotation(rotation) * Matrix3x2.CreateTranslation(center + local));
            handle.DrawTextureRect(frame, new Box2(-half, half), color);
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private static float Rand(uint seed, int index, uint salt)
    {
        unchecked
        {
            var x = seed ^ ((uint)index * 747796405u) ^ (salt * 2891336453u);
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return (x & 0xFFFFFF) / 16777215f;
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}

/// <summary>
/// Screen-space timer and progress bar showing how much of the labyrinth has been filled with smoke.
/// It is only visible while the local player is near the labyrinth arena.
/// </summary>
public sealed class IfritLabyrinthSmokeTimerOverlay : Overlay
{
    private static readonly Color BorderColor = Color.FromHex("#f2a23a");
    private static readonly Color BackgroundColor = new(0.055f, 0.045f, 0.06f, 0.9f);
    private static readonly Color FillColor = Color.FromHex("#ff5a1a");
    private static readonly Color FullColor = Color.FromHex("#ff3b1f");

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    private const float PanelWidth = 360f;
    private const float PanelHeight = 60f;
    private const float ScreenMargin = 8f;

    private readonly IEntityManager _entities;
    private readonly SharedTransformSystem _transform;
    private readonly IPlayerManager _player;
    private readonly IInputManager _input;
    private readonly Font _boldFont;

    private Vector2 _panelOffset;
    private bool _dragging;
    private bool _mouseWasDown;
    private Vector2 _lastDragMouse;

    public IfritLabyrinthSmokeTimerOverlay(IEntityManager entities, IResourceCache resources,
        IPlayerManager player, IInputManager input)
    {
        _entities = entities;
        _transform = entities.System<SharedTransformSystem>();
        _player = player;
        _input = input;
        _boldFont = new VectorFont(resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 16);
        ZIndex = 900;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null)
            return;

        if (_player.LocalEntity is not { } localPlayer ||
            !_entities.TryGetComponent<TransformComponent>(localPlayer, out var playerXform))
        {
            _dragging = false;
            _mouseWasDown = false;
            return;
        }

        var playerMap = playerXform.MapID;
        if (playerMap == MapId.Nullspace)
        {
            _dragging = false;
            _mouseWasDown = false;
            return;
        }

        var playerPos = _transform.GetWorldPosition(playerXform);
        var found = false;
        var foundProgress = 0f;
        var foundDuration = 120f;

        var query = _entities.AllEntityQueryEnumerator<IfritLabyrinthSmokeComponent, TransformComponent>();
        while (query.MoveNext(out _, out var smoke, out var xform))
        {
            if (xform.MapID != playerMap)
                continue;

            var center = _transform.GetWorldPosition(xform);
            var showRange = MathF.Max(30f, smoke.HalfExtent + 20f);
            if ((playerPos - center).LengthSquared() > showRange * showRange)
                continue;

            found = true;
            foundProgress = Math.Clamp(smoke.Progress, 0f, 1f);
            foundDuration = MathF.Max(0.1f, smoke.FillDuration);
            break;
        }

        if (!found)
        {
            _dragging = false;
            _mouseWasDown = false;
            return;
        }

        var viewportSize = new Vector2(args.Viewport.Size.X, args.Viewport.Size.Y);
        var defaultOrigin = new Vector2((viewportSize.X - PanelWidth) * 0.5f, 96f);
        var minOrigin = new Vector2(ScreenMargin, ScreenMargin);
        var maxOrigin = new Vector2(
            MathF.Max(minOrigin.X, viewportSize.X - PanelWidth - ScreenMargin),
            MathF.Max(minOrigin.Y, viewportSize.Y - PanelHeight - ScreenMargin));
        var panelOrigin = Vector2.Clamp(defaultOrigin + _panelOffset, minOrigin, maxOrigin);

        var mouseValid = _input.MouseScreenPosition.IsValid;
        var mouse = mouseValid ? _input.MouseScreenPosition.Position : _lastDragMouse;
        var mouseDown = _input.IsKeyDown(Keyboard.Key.MouseLeft);
        var mouseInsidePanel = mouseValid &&
                               mouse.X >= panelOrigin.X &&
                               mouse.X <= panelOrigin.X + PanelWidth &&
                               mouse.Y >= panelOrigin.Y &&
                               mouse.Y <= panelOrigin.Y + PanelHeight;

        if (mouseDown && !_mouseWasDown && mouseInsidePanel)
        {
            _dragging = true;
            _lastDragMouse = mouse;
        }

        if (_dragging)
        {
            if (!mouseDown)
            {
                _dragging = false;
            }
            else if (mouseValid)
            {
                panelOrigin = Vector2.Clamp(panelOrigin + (mouse - _lastDragMouse), minOrigin, maxOrigin);
                _lastDragMouse = mouse;
            }
        }

        _mouseWasDown = mouseDown;
        _panelOffset = panelOrigin - defaultOrigin;

        var handle = args.ScreenHandle;

        handle.DrawRect(new UIBox2(panelOrigin.X - 3f, panelOrigin.Y - 3f,
            panelOrigin.X + PanelWidth + 3f, panelOrigin.Y + PanelHeight + 3f), BorderColor.WithAlpha(0.85f));
        handle.DrawRect(new UIBox2(panelOrigin.X, panelOrigin.Y,
            panelOrigin.X + PanelWidth, panelOrigin.Y + PanelHeight), BackgroundColor);

        var remaining = MathF.Max(0f, (1f - foundProgress) * foundDuration);
        var secondsTotal = (int)MathF.Ceiling(remaining);
        var percent = (int)MathF.Round(foundProgress * 100f);
        var timeText = $"{secondsTotal / 60:00}:{secondsTotal % 60:00}";
        var text = foundProgress >= 0.999f
            ? Loc.GetString("ifrit-labyrinth-smoke-filled")
            : Loc.GetString("ifrit-labyrinth-smoke-timer", ("time", timeText), ("percent", percent));

        var textDim = handle.GetDimensions(_boldFont, text, 1f);
        var textPos = new Vector2(panelOrigin.X + (PanelWidth - textDim.X) * 0.5f, panelOrigin.Y + 10f);
        handle.DrawString(_boldFont, textPos + new Vector2(1f, 1f), text, 1f, Color.Black.WithAlpha(0.85f));
        handle.DrawString(_boldFont, textPos, text, 1f, Color.White);

        var barLeft = panelOrigin.X + 14f;
        var barWidth = PanelWidth - 28f;
        var barTop = panelOrigin.Y + 38f;
        const float barHeight = 9f;
        handle.DrawRect(new UIBox2(barLeft - 1f, barTop - 1f, barLeft + barWidth + 1f, barTop + barHeight + 1f),
            BorderColor.WithAlpha(0.7f));
        handle.DrawRect(new UIBox2(barLeft, barTop, barLeft + barWidth, barTop + barHeight),
            Color.Black.WithAlpha(0.6f));

        if (foundProgress > 0f)
        {
            var fillColor = Color.InterpolateBetween(FillColor, FullColor, foundProgress);
            handle.DrawRect(new UIBox2(barLeft, barTop, barLeft + barWidth * foundProgress, barTop + barHeight),
                fillColor);
        }
    }
}

public sealed class IfritLabyrinthSmokeOverlaySystem : BossOverlaySystem
{
    [Dependency] private readonly IInputManager _input = default!;

    protected override IEnumerable<Overlay> CreateOverlays()
    {
        yield return new IfritLabyrinthSmokeOverlay(EntityManager, Resources, Prototypes, Timing);
        yield return new IfritLabyrinthSmokeTimerOverlay(EntityManager, Resources, Player, _input);
    }
}
