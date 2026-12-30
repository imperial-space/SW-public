using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.IfritGuardian;
using Robust.Client.GameObjects;
using Robust.Shared.Analyzers;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Adds the burning fire-anomaly eyes layer to possessed bodies and draws cosmetic fire particles around them.
/// </summary>
public sealed class IfritPossessedVisualClientSystem : EntitySystem
{
    private const string EyesLayerKey = "ifrit_possessed_eyes";
    private static readonly ResPath EyeRsi = new("/Textures/Structures/Specific/Anomalies/inner_anom_layer.rsi");

    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private IfritPossessedOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new IfritPossessedOverlay(EntityManager, _resources, _prototypes, _timing);
        _overlays.AddOverlay(_overlay);

        SubscribeLocalEvent<IfritPossessedComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<IfritPossessedComponent, AfterAutoHandleStateEvent>(OnAfterState);
        SubscribeLocalEvent<IfritPossessedComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_overlay);
        base.Shutdown();
    }

    private void OnStartup(EntityUid uid, IfritPossessedComponent component, ComponentStartup args)
    {
        ApplyEyes(uid);
    }

    private void OnAfterState(Entity<IfritPossessedComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        ApplyEyes(ent.Owner);
    }

    private void ApplyEyes(EntityUid uid)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var state = "fire";
        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.Species.Id == "Vox")
            state = "fire_VOX";

        var index = _sprite.LayerMapReserve((uid, sprite), EyesLayerKey);
        _sprite.LayerSetSprite((uid, sprite), index, new SpriteSpecifier.Rsi(EyeRsi, state));
        _sprite.LayerSetVisible((uid, sprite), index, true);
        sprite.LayerSetShader(index, "unshaded");
    }

    private void OnShutdown(EntityUid uid, IfritPossessedComponent component, ComponentShutdown args)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        if (_sprite.LayerMapTryGet((uid, sprite), EyesLayerKey, out var index, false))
            _sprite.LayerSetVisible((uid, sprite), index, false);
    }
}

public sealed class IfritPossessedOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Unshaded = "unshaded";
    private static readonly ResPath ParticlesRsi = new("/Textures/Imperial/Medieval/Effects/IfritArenaParticles.rsi");
    private const int WispFrameCount = 4;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private readonly IEntityManager _entities;
    private readonly SharedTransformSystem _transform;
    private readonly IResourceCache _resources;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance _shader;

    private Texture? _glow;
    private Texture[]? _wisps;
    private bool _texturesTried;

    public IfritPossessedOverlay(IEntityManager entities, IResourceCache resources, IPrototypeManager prototypes,
        IGameTiming timing)
    {
        _entities = entities;
        _transform = entities.System<SharedTransformSystem>();
        _resources = resources;
        _timing = timing;
        _shader = prototypes.Index(Unshaded).Instance();
        ZIndex = 875;
    }

    private void EnsureTextures()
    {
        if (_texturesTried)
            return;

        _texturesTried = true;
        if (!_resources.TryGetResource<RSIResource>(ParticlesRsi, out var resource) ||
            !resource.RSI.TryGetState("glow", out var glow) ||
            !resource.RSI.TryGetState("wisp", out var wisp))
            return;

        _glow = glow.GetFrame(RsiDirection.South, 0);
        var frames = new Texture[WispFrameCount];
        for (var i = 0; i < WispFrameCount; i++)
            frames[i] = wisp.GetFrame(RsiDirection.South, System.Math.Min(i, wisp.DelayCount - 1));
        _wisps = frames;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        EnsureTextures();
        if (_glow is not { } glow || _wisps is not { } wisps)
            return;

        var handle = args.WorldHandle;
        var time = (float)_timing.RealTime.TotalSeconds;
        var query = _entities.AllEntityQueryEnumerator<IfritPossessedComponent, TransformComponent>();

        handle.UseShader(_shader);
        while (query.MoveNext(out var uid, out var possessed, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var radius = MathF.Max(0.3f, possessed.Radius);
            var center = _transform.GetWorldPosition(xform);
            if (!Box2.CenteredAround(center, new Vector2(radius * 2f + 3f)).Intersects(args.WorldAABB))
                continue;

            var speed = MathF.Max(0.05f, possessed.Speed);
            var sizeScale = MathF.Max(0.05f, possessed.Size);
            var count = System.Math.Max(0, possessed.Count);
            var seed = (uint)uid.Id;

            handle.SetTransform(Matrix3x2.Identity);
            DrawEmbers(handle, glow, center, radius, count, speed, sizeScale, time, seed);
            DrawWisps(handle, wisps, center, radius, System.Math.Max(1, count / 6), speed, sizeScale, time, seed);
        }

        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(null);
    }

    private static void DrawEmbers(DrawingHandleWorld handle, Texture texture, Vector2 center, float radius,
        int count, float speed, float sizeScale, float time, uint seed)
    {
        var pixelsPerMeter = EyeManager.PixelsPerMeter;
        var textureSize = new Vector2(texture.Size.X, texture.Size.Y);

        for (var i = 0; i < count; i++)
        {
            var life = Lerp(1.5f, 3.0f, Rand(seed, i, 1));
            var phase = Rand(seed, i, 2) * life;
            var age = (time * speed + phase) % life;
            var t = age / life;
            var fade = MathF.Sin(t * MathF.PI);
            if (fade <= 0.001f)
                continue;

            var directionSign = Rand(seed, i, 3) > 0.5f ? 1f : -1f;
            var baseAngle = Rand(seed, i, 4) * MathF.PI * 2f;
            var orbitSpeed = Lerp(0.8f, 1.6f, Rand(seed, i, 5)) * directionSign;
            var angle = baseAngle + time * speed * orbitSpeed;
            var orbitRadius = radius * Lerp(0.35f, 1.0f, Rand(seed, i, 6));
            orbitRadius *= 0.86f + 0.14f * MathF.Sin(time * speed * 2f + i * 1.3f);

            var pos = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * orbitRadius;
            pos += new Vector2(0f, (t - 0.5f) * 0.35f * radius);
            var posOffset = new Vector2(MathF.Sin(time * speed * 1.4f + i * 0.7f), 0f) * 0.08f * radius;
            pos += posOffset;

            var flicker = 0.72f + 0.28f * MathF.Sin(time * Lerp(5f, 11f, Rand(seed, i, 7)) * speed + i * 1.7f);
            var alpha = fade * flicker * Lerp(0.5f, 0.95f, Rand(seed, i, 8));
            var size = Lerp(0.07f, 0.18f, Rand(seed, i, 9)) * sizeScale * (0.7f + 0.4f * fade);
            var half = textureSize / pixelsPerMeter * (size * 0.5f);

            var heat = Math.Clamp(1f - t * 0.6f + (Rand(seed, i, 10) - 0.5f) * 0.3f, 0f, 1f);
            var color = LerpColor(new Color(1f, 0.22f, 0.04f), new Color(1f, 0.9f, 0.5f), heat).WithAlpha(alpha);
            handle.DrawTextureRect(texture, new Box2(pos - half, pos + half), color);
        }
    }

    private static void DrawWisps(DrawingHandleWorld handle, Texture[] frames, Vector2 center, float radius,
        int count, float speed, float sizeScale, float time, uint seed)
    {
        var pixelsPerMeter = EyeManager.PixelsPerMeter;

        for (var i = 0; i < count; i++)
        {
            var life = Lerp(2.2f, 4.0f, Rand(seed, i, 21));
            var phase = Rand(seed, i, 22) * life;
            var age = (time * speed + phase) % life;
            var t = age / life;
            var fade = MathF.Sin(t * MathF.PI);
            if (fade <= 0.001f)
                continue;

            var directionSign = Rand(seed, i, 23) > 0.5f ? 1f : -1f;
            var baseAngle = Rand(seed, i, 24) * MathF.PI * 2f;
            var orbitSpeed = Lerp(0.55f, 1.0f, Rand(seed, i, 25)) * directionSign;
            var angle = baseAngle + time * speed * orbitSpeed;
            var orbitRadius = radius * Lerp(0.45f, 0.95f, Rand(seed, i, 26));
            orbitRadius *= 0.9f + 0.1f * MathF.Sin(time * speed * 1.6f + i * 1.9f);

            var pos = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * orbitRadius;
            var alpha = fade * Lerp(0.25f, 0.55f, Rand(seed, i, 27));
            var size = Lerp(0.22f, 0.42f, Rand(seed, i, 28)) * sizeScale * (0.7f + 0.4f * fade);
            var frame = frames[(int)((time * speed * 8f + i * 1.3f) % frames.Length)];

            var tilt = MathF.Sin(time * speed * 0.8f + i * 1.8f) * 0.2f;
            var heat = Math.Clamp(1f - t * 0.7f + (Rand(seed, i, 29) - 0.5f) * 0.2f, 0f, 1f);
            var color = LerpColor(new Color(1f, 0.16f, 0.02f), new Color(1f, 0.58f, 0.12f), heat).WithAlpha(alpha);
            var half = new Vector2(frame.Size.X, frame.Size.Y) / pixelsPerMeter * (size * 0.5f);

            handle.SetTransform(Matrix3x2.CreateRotation(tilt) * Matrix3x2.CreateTranslation(pos));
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

    private static Color LerpColor(Color a, Color b, float t)
        => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
}
