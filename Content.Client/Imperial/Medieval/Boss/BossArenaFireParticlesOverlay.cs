using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Imperial.Medieval.Boss;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.Boss;

/// <summary>
/// Draws purely cosmetic fire particles around entities with <see cref="BossArenaFireParticlesComponent"/>.
/// Besides ambient embers it renders a ring of flame tongues along the arena wall perimeter.
/// All motion is deterministic and calculated locally, so the effect has no gameplay logic behind it.
/// </summary>
public sealed class BossArenaFireParticlesOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Unshaded = "unshaded";
    private static readonly ResPath ParticlesRsi = new("/Textures/Imperial/Medieval/Effects/IfritArenaParticles.rsi");
    private static readonly ResPath FlameRsi = new("/Textures/Imperial/Medieval/Magic/firewall.rsi");
    private const int WispFrameCount = 4;
    private static readonly float[] WallRowOffsets = { -1f, 0f, 1f };

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private readonly IEntityManager _entities;
    private readonly SharedTransformSystem _transform;
    private readonly IResourceCache _resources;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance _shader;

    private Texture? _glow;
    private Texture[]? _wisps;
    private Texture[]? _flames;
    private bool _texturesTried;

    public BossArenaFireParticlesOverlay(IEntityManager entities, IResourceCache resources, IPrototypeManager prototypes,
        IGameTiming timing)
    {
        _entities = entities;
        _transform = entities.System<SharedTransformSystem>();
        _resources = resources;
        _timing = timing;
        _shader = prototypes.Index(Unshaded).Instance();
        ZIndex = 860;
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

        if (!_resources.TryGetResource<RSIResource>(FlameRsi, out var flameResource) ||
            !flameResource.RSI.TryGetState("fire", out var flameState) ||
            flameState.DelayCount <= 0)
        {
            return;
        }

        var flameFrames = new Texture[flameState.DelayCount];
        for (var i = 0; i < flameState.DelayCount; i++)
            flameFrames[i] = flameState.GetFrame(RsiDirection.South, i);
        _flames = flameFrames;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        EnsureTextures();
        if (_glow is not { } glow || _wisps is not { } wisps)
            return;

        var handle = args.WorldHandle;
        var time = (float)_timing.RealTime.TotalSeconds;
        var query = _entities.AllEntityQueryEnumerator<BossArenaFireParticlesComponent, TransformComponent>();

        handle.UseShader(_shader);
        while (query.MoveNext(out var uid, out var particles, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var radius = MathF.Max(0.5f, particles.Radius);
            var center = _transform.GetWorldPosition(xform);
            var extent = MathF.Max(radius, particles.WallRadius) + 7f;
            if (!Box2.CenteredAround(center, new Vector2(extent * 2f)).Intersects(args.WorldAABB))
                continue;

            var speed = MathF.Max(0.05f, particles.Speed);
            var sizeScale = MathF.Max(0.05f, particles.Size);
            var count = System.Math.Max(0, particles.Count);
            var seed = (uint)uid.Id;

            handle.SetTransform(Matrix3x2.Identity);
            DrawEmbers(handle, glow, center, radius, count, speed, sizeScale, time, seed);
            DrawWisps(handle, wisps, center, radius, count / 4, speed, sizeScale, time, seed);

            if (particles.WallRadius > 0.01f && _flames is { } flames)
            {
                var wallTime = time * speed;
                var wallHeight = MathF.Max(0.2f, particles.WallHeight);
                var wallClusters = System.Math.Max(0, particles.WallFlameCount);
                DrawWallFlames(handle, flames, center, particles.WallRadius, wallClusters, wallHeight, wallTime, seed);
            }
        }

        if (_flames is { } labyrinthFlames)
            DrawLabyrinthWallFlames(handle, labyrinthFlames, time, args.MapId, args.WorldAABB);

        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(null);
    }

    private void DrawLabyrinthWallFlames(DrawingHandleWorld handle, Texture[] frames, float time, MapId mapId,
        Box2 worldAabb)
    {
        if (frames.Length == 0)
            return;

        const int tongues = 2;
        var pixelsPerMeter = EyeManager.PixelsPerMeter;
        var query = _entities.AllEntityQueryEnumerator<IfritLabyrinthWallFireComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var wall, out var xform))
        {
            if (xform.MapID != mapId)
                continue;

            var center = _transform.GetWorldPosition(xform);
            if (!Box2.CenteredAround(center, new Vector2(4f)).Intersects(worldAabb))
                continue;

            var sizeScale = MathF.Max(0.1f, wall.Size);
            var seed = (uint)uid.Id;

            for (var i = 0; i < tongues; i++)
            {
                var salt = (uint)(100 + i * 30);
                var offset = new Vector2(
                    (Rand(seed, i, salt) - 0.5f) * 0.55f,
                    (Rand(seed, i, salt + 1) - 0.5f) * 0.35f);
                var size = Lerp(1.15f, 1.75f, Rand(seed, i, salt + 2)) * sizeScale;
                var frameOffset = Rand(seed, i, salt + 3) * frames.Length;
                var frameIndex = (int)((time * 9f + frameOffset + i * 0.7f) % frames.Length);
                if (frameIndex < 0)
                    frameIndex += frames.Length;
                frameIndex %= frames.Length;
                var frame = frames[frameIndex];

                var sway = MathF.Sin(time * (1.4f + i * 0.2f) + i * 0.73f) * 0.07f;
                var flicker = 0.86f + 0.14f * MathF.Sin(time * Lerp(6f, 11f, Rand(seed, i, salt + 4)) + i * 1.7f);
                var alpha = Math.Clamp(flicker, 0f, 1f);
                var position = center + offset + new Vector2(sway * 0.15f, size * 0.08f);
                var half = new Vector2(frame.Size.X, frame.Size.Y) / pixelsPerMeter * (size * 0.5f);

                handle.SetTransform(Matrix3x2.CreateRotation(sway) * Matrix3x2.CreateTranslation(position));
                handle.DrawTextureRect(frame, new Box2(-half, half), Color.White.WithAlpha(alpha));
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private static void DrawWallFlames(DrawingHandleWorld handle, Texture[] frames, Vector2 center,
        float radius, int clusters, float heightScale, float time, uint seed)
    {
        if (clusters <= 0 || frames.Length == 0)
            return;

        var perimeter = radius * 8f;
        var pixelsPerMeter = EyeManager.PixelsPerMeter;

        for (var row = 0; row < WallRowOffsets.Length; row++)
        {
            var rowOffset = WallRowOffsets[row];
            var salt = (uint)(10 + row * 30);

            for (var i = 0; i < clusters; i++)
            {
                var s = (i + 0.5f + (Rand(seed, i, salt) - 0.5f) * 0.4f) * perimeter / clusters;
                RingPoint(s, radius, out var ring, out var normal, out var tangent);

                var along = (Rand(seed, i, salt + 1) - 0.5f) * 0.6f * heightScale;
                var across = (rowOffset + (Rand(seed, i, salt + 2) - 0.5f) * 0.5f) * heightScale;
                var basePos = center + ring + normal * across + tangent * along;

                var size = Lerp(1.15f, 1.75f, Rand(seed, i, salt + 3)) * heightScale;
                var frameOffset = Rand(seed, i, salt + 4) * frames.Length;
                var frameIndex = (int)((time * 9f + frameOffset + i * 0.7f) % frames.Length);
                if (frameIndex < 0)
                    frameIndex += frames.Length;
                frameIndex %= frames.Length;
                var frame = frames[frameIndex];

                var sway = MathF.Sin(time * (1.4f + row * 0.2f) + i * 0.73f + row) * 0.07f;
                var rotation = sway;
                var flicker = 0.86f + 0.14f * MathF.Sin(time * Lerp(6f, 11f, Rand(seed, i, salt + 5)) + i * 1.7f);
                var alpha = Math.Clamp(flicker, 0f, 1f);

                var pos = basePos + new Vector2(sway * 0.15f, size * 0.08f);
                var half = new Vector2(frame.Size.X, frame.Size.Y) / pixelsPerMeter * (size * 0.5f);
                var color = Color.White.WithAlpha(alpha);

                handle.SetTransform(Matrix3x2.CreateRotation(rotation) * Matrix3x2.CreateTranslation(pos));
                handle.DrawTextureRect(frame, new Box2(-half, half), color);
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private static void RingPoint(float s, float halfSize, out Vector2 point, out Vector2 normal, out Vector2 tangent)
    {
        var side = halfSize * 2f;
        var index = (int)(s / side) & 3;
        var t = s % side;

        switch (index)
        {
            case 0:
                point = new Vector2(-halfSize + t, halfSize);
                normal = new Vector2(0f, 1f);
                break;
            case 1:
                point = new Vector2(halfSize, halfSize - t);
                normal = new Vector2(1f, 0f);
                break;
            case 2:
                point = new Vector2(halfSize - t, -halfSize);
                normal = new Vector2(0f, -1f);
                break;
            default:
                point = new Vector2(-halfSize, -halfSize + t);
                normal = new Vector2(-1f, 0f);
                break;
        }

        tangent = new Vector2(normal.Y, normal.X);
    }

    private static void DrawEmbers(DrawingHandleWorld handle, Texture texture, Vector2 center, float radius,
        int count, float speed, float sizeScale, float time, uint seed)
    {
        var pixelsPerMeter = EyeManager.PixelsPerMeter;
        var textureSize = new Vector2(texture.Size.X, texture.Size.Y);

        for (var i = 0; i < count; i++)
        {
            var life = Lerp(3.2f, 7.5f, Rand(seed, i, 1));
            var phase = Rand(seed, i, 2) * life;
            var age = (time * speed + phase) % life;
            var t = age / life;

            var angle = Rand(seed, i, 3) * MathF.PI * 2f;
            var startRadius = radius * MathF.Sqrt(Rand(seed, i, 4)) * 0.86f;
            var start = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * startRadius;

            var drift = (Rand(seed, i, 5) - 0.5f) * 1.4f;
            var rise = Lerp(0.5f, 2.2f, Rand(seed, i, 6)) * t;
            var swayFreq = Lerp(0.8f, 2.2f, Rand(seed, i, 7));
            var swayAmp = Lerp(0.12f, 0.45f, Rand(seed, i, 8)) * sizeScale;
            var sway = MathF.Sin(t * MathF.PI * 2f * swayFreq + angle * 3f) * swayAmp;
            var pos = center + start + new Vector2(drift * rise + sway, rise);

            var edgeFade = Math.Clamp((radius - (pos - center).Length()) / 1.8f, 0f, 1f);
            if (edgeFade <= 0f)
                continue;

            var fade = MathF.Sin(t * MathF.PI);
            if (fade <= 0.001f)
                continue;

            fade = MathF.Pow(fade, 0.7f) * edgeFade;
            var flicker = 0.72f + 0.28f * MathF.Sin(time * Lerp(5f, 12f, Rand(seed, i, 9)) * speed + i * 1.7f);
            var alpha = fade * flicker * Lerp(0.55f, 0.95f, Rand(seed, i, 10));

            var size = Lerp(0.09f, 0.27f, Rand(seed, i, 11)) * sizeScale * (0.65f + 0.45f * fade);
            var half = textureSize / pixelsPerMeter * (size * 0.5f);

            var heat = Math.Clamp(1f - t + (Rand(seed, i, 12) - 0.5f) * 0.25f, 0f, 1f);
            var color = LerpColor(new Color(1f, 0.28f, 0.04f), new Color(1f, 0.92f, 0.55f), heat).WithAlpha(alpha);
            handle.DrawTextureRect(texture, new Box2(pos - half, pos + half), color);
        }
    }

    private static void DrawWisps(DrawingHandleWorld handle, Texture[] frames, Vector2 center, float radius,
        int count, float speed, float sizeScale, float time, uint seed)
    {
        var pixelsPerMeter = EyeManager.PixelsPerMeter;

        for (var i = 0; i < count; i++)
        {
            var life = Lerp(4.5f, 8.5f, Rand(seed, i, 21));
            var phase = Rand(seed, i, 22) * life;
            var age = (time * speed + phase) % life;
            var t = age / life;

            var angle = Rand(seed, i, 23) * MathF.PI * 2f;
            var startRadius = radius * MathF.Sqrt(Rand(seed, i, 24)) * 0.72f;
            var start = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * startRadius;

            var driftAngle = Rand(seed, i, 25) * MathF.PI * 2f;
            var drift = Lerp(0.8f, 2.4f, Rand(seed, i, 26)) * t;
            var wobble = Lerp(0.10f, 0.32f, Rand(seed, i, 27)) * MathF.Sin(t * MathF.PI);
            var wobblePhase = Rand(seed, i, 28) * MathF.PI * 2f;
            var pos = center + start + new Vector2(MathF.Cos(driftAngle), MathF.Sin(driftAngle)) * drift +
                      new Vector2(MathF.Cos(wobblePhase), MathF.Sin(wobblePhase)) * wobble;

            var edgeFade = Math.Clamp((radius - (pos - center).Length()) / 2.2f, 0f, 1f);
            if (edgeFade <= 0f)
                continue;

            var fade = MathF.Sin(t * MathF.PI);
            if (fade <= 0.001f)
                continue;

            fade = MathF.Pow(fade, 0.8f) * edgeFade;
            var alpha = fade * Lerp(0.25f, 0.55f, Rand(seed, i, 29));

            var size = Lerp(0.45f, 0.95f, Rand(seed, i, 30)) * sizeScale * (0.7f + 0.45f * fade);
            var half = new Vector2(frames[0].Size.X, frames[0].Size.Y) / pixelsPerMeter * (size * 0.5f);

            var frameIndex = (int)((time * speed * 8f + i * 1.3f) % frames.Length);
            var frame = frames[frameIndex];

            // Flames mostly point upward, with a lazy sway and a slight lean in their drift direction.
            var lean = MathF.Cos(driftAngle) * 0.25f;
            var rotation = lean + MathF.Sin(time * speed * 0.9f + i * 2.1f) * 0.18f;

            var heat = Math.Clamp(1f - t + (Rand(seed, i, 31) - 0.5f) * 0.2f, 0f, 1f);
            var color = LerpColor(new Color(1f, 0.18f, 0.02f), new Color(1f, 0.58f, 0.12f), heat).WithAlpha(alpha);

            handle.SetTransform(Matrix3x2.CreateRotation(rotation) * Matrix3x2.CreateTranslation(pos));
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

public sealed class BossArenaFireParticlesOverlaySystem : BossOverlaySystem
{
    protected override IEnumerable<Overlay> CreateOverlays()
    {
        yield return new BossArenaFireParticlesOverlay(EntityManager, Resources, Prototypes, Timing);
    }
}
