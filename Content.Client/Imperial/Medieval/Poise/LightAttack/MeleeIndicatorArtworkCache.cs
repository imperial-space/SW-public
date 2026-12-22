using System.Numerics;
using Content.Shared.Imperial.Medieval.Poise.CombatAim;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

internal readonly record struct MeleeIndicatorAttackSprites(MeleeIndicatorFrames Track, MeleeIndicatorFrames Fill);
internal readonly record struct MeleeIndicatorDefenseTile(MeleeIndicatorFrames Frame, MeleeIndicatorFrames? Fill);
internal readonly record struct MeleeIndicatorGuardSprites(MeleeIndicatorDefenseTile Sector,
    MeleeIndicatorDefenseTile ClockwiseHalf, MeleeIndicatorDefenseTile CounterclockwiseHalf);

internal sealed class MeleeIndicatorFrames(Texture[] frames, float[] ends, float duration)
{
    public (Texture Texture, int Index) AtProgress(float progress)
        => AtElapsed(Math.Clamp(progress, 0f, 1f) * duration);

    public (Texture Texture, int Index) AtLoopTime(double seconds)
        => frames.Length == 1 ? (frames[0], 0) : AtElapsed(Math.Max(0d, seconds) % duration);

    private (Texture Texture, int Index) AtElapsed(double elapsed)
    {
        var index = 0;
        while (index < frames.Length - 1 && elapsed >= ends[index])
            index++;
        return (frames[index], index);
    }
}

internal sealed record MeleeIndicatorSprites(
    MeleeIndicatorAttackSprites Attack120,
    MeleeIndicatorAttackSprites Attack240,
    MeleeIndicatorAttackSprites Attack360,
    MeleeIndicatorFrames AttackBoundary,
    MeleeIndicatorGuardSprites ActiveGuard,
    MeleeIndicatorGuardSprites ToggleGuard,
    MeleeIndicatorFrames BlockTrail,
    MeleeIndicatorFrames ParryPulse,
    MeleeIndicatorFrames ParryReady,
    MeleeIndicatorFrames ParryTrail,
    MeleeIndicatorFrames Pointer,
    MeleeIndicatorFrames LeftHand,
    MeleeIndicatorFrames RightHand)
{
    public MeleeIndicatorAttackSprites Attack(int width) => width switch
    {
        120 => Attack120,
        240 => Attack240,
        _ => Attack360,
    };
}

internal readonly record struct MeleeIndicatorArtwork(MeleeIndicatorSprites General, MeleeIndicatorSprites Charged)
{
    public MeleeIndicatorSprites ForAttack(bool charged) => charged ? Charged : General;
}

/// <summary>Caches resolved artwork for each styled entity when its appearance state changes.</summary>
internal sealed class MeleeIndicatorArtworkCache
{
    private static readonly ResPath DefaultSprite = new("/Textures/Imperial/Medieval/CombatIndicator/default.rsi");

    // Center the original guard and marker bounds inside the shared RSI frame.
    private static readonly Vector2 GuardFrameFraction = new(3f / 16f, 9f / 16f);
    private static readonly Vector2 MarkerFrameFraction = new(0.25f);

    private readonly IResourceCache _resources;
    private readonly IPrototypeManager _prototypes;
    private readonly MeleeIndicatorArtwork _default;
    private readonly Dictionary<ProtoId<MeleeIndicatorStylePrototype>, MeleeIndicatorSprites> _styles = new();
    private readonly Dictionary<EntityUid, Entry> _entities = new();

    private readonly record struct Choice(ProtoId<MeleeIndicatorStylePrototype>? General,
        ProtoId<MeleeIndicatorStylePrototype>? Charged, bool UseCharacterArtwork);
    private readonly record struct Entry(Choice Choice, MeleeIndicatorArtwork Artwork, MeleeIndicatorArtwork? CharacterArtwork);

    public MeleeIndicatorArtworkCache(IResourceCache resources, IPrototypeManager prototypes)
    {
        _resources = resources;
        _prototypes = prototypes;
        var sprites = LoadSprites(_resources.GetResource<RSIResource>(DefaultSprite).RSI, null, null);
        _default = new MeleeIndicatorArtwork(sprites, sprites);
    }

    public void Update(EntityUid uid, MeleeIndicatorStyleComponent style)
    {
        var choice = new Choice(style.Style, style.ChargedStyle, style.UseCharacterArtwork);
        if (_entities.TryGetValue(uid, out var entry) && entry.Choice == choice)
            return;

        var general = Resolve(choice.General);
        var charged = choice.Charged is { } chargedStyle ? Resolve(chargedStyle) : general;
        var artwork = new MeleeIndicatorArtwork(general, charged);
        _entities[uid] = new Entry(choice, artwork, choice.UseCharacterArtwork ? artwork : null);
    }

    public void Remove(EntityUid uid) => _entities.Remove(uid);

    public void Clear()
    {
        _entities.Clear();
        _styles.Clear();
    }

    public MeleeIndicatorArtwork? CharacterArtwork(EntityUid uid)
        => _entities.TryGetValue(uid, out var entry) ? entry.CharacterArtwork : null;

    public MeleeIndicatorArtwork EquipmentArtwork(EntityUid? uid)
        => uid is { } item && _entities.TryGetValue(item, out var entry) ? entry.Artwork : _default;

    public bool IsDefaultBlockTrail(MeleeIndicatorFrames trail) => ReferenceEquals(trail, _default.General.BlockTrail);

    private MeleeIndicatorSprites Resolve(ProtoId<MeleeIndicatorStylePrototype>? style)
    {
        if (style is not { } id)
            return _default.General;

        if (_styles.TryGetValue(id, out var sprites))
            return sprites;

        sprites = _default.General;
        if (_prototypes.TryIndex(id, out var prototype))
        {
            if (prototype.Sprite is { } sprite &&
                _resources.TryGetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / sprite, out var resource))
            {
                sprites = LoadSprites(resource.RSI, null, sprites);
            }
            else if (prototype.SpriteDirectory is { } directory)
            {
                sprites = LoadSprites(null, directory.ToRootedPath(), sprites);
            }
        }

        _styles.Add(id, sprites);
        return sprites;
    }

    private MeleeIndicatorSprites LoadSprites(RSI? rsi, ResPath? legacyDirectory, MeleeIndicatorSprites? fallback)
    {
        var sector = LoadBlockTile("sector", fallback?.ActiveGuard.Sector, fallback?.ToggleGuard.Sector);
        var clockwise = LoadBlockTile("clockwise_half", fallback?.ActiveGuard.ClockwiseHalf,
            fallback?.ToggleGuard.ClockwiseHalf);
        var counterclockwise = LoadBlockTile("counterclockwise_half", fallback?.ActiveGuard.CounterclockwiseHalf,
            fallback?.ToggleGuard.CounterclockwiseHalf);

        return new MeleeIndicatorSprites(
            LoadAttack(120, fallback?.Attack120),
            LoadAttack(240, fallback?.Attack240),
            LoadAttack(360, fallback?.Attack360),
            Load("attack_boundary", fallback?.AttackBoundary),
            new MeleeIndicatorGuardSprites(sector.Active, clockwise.Active, counterclockwise.Active),
            new MeleeIndicatorGuardSprites(sector.Toggle, clockwise.Toggle, counterclockwise.Toggle),
            Load("block_trail", fallback?.BlockTrail, GuardFrameFraction),
            Load("parry_pulse", fallback?.ParryPulse),
            Load("parry_ready", fallback?.ParryReady),
            Load("parry_trail", fallback?.ParryTrail),
            Load("aim_pointer", fallback?.Pointer, MarkerFrameFraction),
            Load("hand_left", fallback?.LeftHand, MarkerFrameFraction),
            Load("hand_right", fallback?.RightHand, MarkerFrameFraction));

        MeleeIndicatorAttackSprites LoadAttack(int width, MeleeIndicatorAttackSprites? defaults) => new(
            Load($"attack_{width}_track", defaults?.Track),
            Load($"attack_{width}_fill", defaults?.Fill));

        (MeleeIndicatorDefenseTile Active, MeleeIndicatorDefenseTile Toggle) LoadBlockTile(
            string shape, MeleeIndicatorDefenseTile? activeDefault, MeleeIndicatorDefenseTile? toggleDefault)
        {
            if (LoadLayeredTile($"block_{shape}", activeDefault) is { } shared)
                return (shared, shared);

            if (activeDefault is not { } active || toggleDefault is not { } toggle)
                throw new InvalidOperationException($"Default melee indicator RSI is missing block_{shape}.");

            return (TryLoadCombined($"block_active_{shape}") ?? active,
                TryLoadCombined($"block_toggle_{shape}") ?? toggle);
        }

        MeleeIndicatorDefenseTile? LoadLayeredTile(string name, MeleeIndicatorDefenseTile? defaults)
        {
            var frameName = $"{name}_frame";
            var fillName = $"{name}_fill";
            var frame = TryLoad(frameName, GuardFrameFraction);
            var fill = TryLoad(fillName, GuardFrameFraction);
            if (frame == null && fill == null)
                return null;

            return new MeleeIndicatorDefenseTile(
                Require(frame ?? defaults?.Frame, frameName),
                Require(fill ?? defaults?.Fill, fillName));
        }

        MeleeIndicatorFrames Load(string name, MeleeIndicatorFrames? defaultFrames, Vector2? frameFraction = null)
            => Require(TryLoad(name, frameFraction) ?? defaultFrames, name);

        MeleeIndicatorDefenseTile? TryLoadCombined(string name)
            => TryLoad(name, GuardFrameFraction) is { } frames ? new MeleeIndicatorDefenseTile(frames, null) : null;

        static MeleeIndicatorFrames Require(MeleeIndicatorFrames? frames, string name)
            => frames ?? throw new InvalidOperationException($"Default melee indicator RSI is missing state {name}.");

        MeleeIndicatorFrames? TryLoad(string name, Vector2? frameFraction)
        {
            if (rsi != null && rsi.TryGetState(name, out var state))
            {
                var source = state.Icons[0];
                var frames = new Texture[source.Length];
                var ends = new float[source.Length];
                var duration = 0f;
                for (var i = 0; i < source.Length; i++)
                {
                    frames[i] = frameFraction is { } fraction ? CropFrame(source[i], fraction) : source[i];
                    duration += state.GetDelay(i);
                    ends[i] = duration;
                }

                return new MeleeIndicatorFrames(frames, ends, duration);
            }

            if (legacyDirectory is { } directory &&
                _resources.TryGetResource<TextureResource>(directory / (name + ".png"), out var loaded))
                return new MeleeIndicatorFrames([loaded.Texture], [1f], 1f);

            return null;
        }
    }

    private static Texture CropFrame(Texture frame, Vector2 fraction)
    {
        var frameSize = (Vector2) frame.Size;
        var size = frameSize * fraction;
        var topLeft = (frameSize - size) * 0.5f;
        if (frame is AtlasTexture atlas)
        {
            topLeft += atlas.SubRegion.TopLeft;
            frame = atlas.SourceTexture;
        }

        return new AtlasTexture(frame, UIBox2.FromDimensions(topLeft, size));
    }
}
