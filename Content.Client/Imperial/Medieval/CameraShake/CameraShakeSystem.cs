using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client.Viewport;
using Content.Client.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.CameraShake;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.MeleeParry;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using ClientMelee = Content.Client.Weapons.Melee.MeleeWeaponSystem;

namespace Content.Client.Imperial.Medieval.CameraShake;

public sealed class CameraShakeSystem : EntitySystem
{
    [Dependency] private readonly IEyeManager _eyes = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ClientMelee _melee = default!;
    [Dependency] private readonly MedievalMeleeRaycastSystem _raycast = default!;
    [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
    [Dependency] private readonly MeleeParrySystem _parry = default!;

    private const float MaxTranslation = 0.30f;
    private const float MaxRotation = 1f;
    private const string Block = "MedievalBlockImpact";
    private const float BlockImpactStrength = 50f;
    private const string Parry = "MedievalParryImpact";
    private const string PoiseBreak = "MedievalPoiseBreak";
    private static readonly TimeSpan IncomingDirectionLifetime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PoiseBreakDuplicateWindow = TimeSpan.FromMilliseconds(750);

    private readonly List<Shake> _effects = new();
    private readonly Dictionary<AttackKey, TimeSpan> _played = new();
    private readonly List<AttackKey> _expired = new();
    private readonly record struct AttackKey(NetEntity Attacker, NetEntity Weapon, uint Id);
    private readonly record struct Shake(CameraShakePrototype Profile, Vector2 Direction, float Strength, TimeSpan Start);

    private ScalingViewport? _viewport;
    private EntityUid? _owner;
    private float _intensity;
    private Vector2 _lastIncomingDirection;
    private TimeSpan _lastIncomingAt;
    private bool _hasIncomingDirection;
    private bool _poiseStateInitialized;
    private bool _lastPoiseBroken;
    private TimeSpan _lastPoiseBreakShakeAt;
    private bool _hasPoiseBreakShakeTime;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        UpdatesAfter.Add(typeof(AdvancedMeleePresentationSystem));
        UpdatesBefore.Add(typeof(SpriteSystem));
        Subs.CVar(_cfg, CCVars.ScreenShakeIntensity, OnIntensity, true);
        SubscribeNetworkEvent<MeleeBlockImpactCueEvent>(OnBlock);
        SubscribeNetworkEvent<MeleeParryImpactCueEvent>(OnParry);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Clear());
        _players.LocalPlayerDetached += OnDetached;
    }

    private void OnIntensity(float value)
    {
        _intensity = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
        if (_intensity == 0f)
            ClearEffects();
    }

    private void OnDetached(EntityUid _) => Clear();

    private bool EnsureOwner()
    {
        var owner = _players.LocalEntity;
        if (owner != _owner)
        {
            Clear();
            _owner = owner;
        }
        return owner != null;
    }

    internal void PredictDefense(MsgAdvancedLightAttackCue cue, EntityUid attacker, EntityUid weapon)
    {
        if (_intensity <= 0f || !EnsureOwner() || _owner is not { } defender || cue.AttackId == 0 ||
            cue.Presentation is not { } data)
            return;

        var key = new AttackKey(cue.Attacker, cue.Weapon, cue.AttackId);
        if (_played.ContainsKey(key))
            return;
        if (!TryComp<TransformComponent>(attacker, out _) || !TryComp<TransformComponent>(defender, out _))
            return;

        // Contact is sampled even without an active guard so a later poise-break transition
        // can use the incoming attack's direction. This query has no gameplay side effects.
        var contacts = _melee.PredictIncomingContact(cue, attacker, weapon, defender);
        if (contacts == null)
            return;

        var origin = _transform.GetMapCoordinates(attacker);
        var delta = origin.Position - _transform.GetWorldPosition(defender);
        if (delta.LengthSquared() < 0.000001f)
            delta = -data.ContactDirection;
        var heading = delta.ToWorldAngle();
        RememberIncomingDirection(heading);

        var canParry = _raycast.IsParryable(attacker, weapon) && _parry.GetPotentialParryWeapon(defender, origin) != null &&
            _parry.CheckParryable(defender, out _, out _, out _, out _);
        if (!canParry && _blocking.GetVisualGuard(defender, _timing.CurTime) == null)
            return;

        if (canParry)
            PlayConfirmedOrPredicted(Parry, heading, 1f, key);
        else if (contacts.Blocks.TryGetValue(defender, out var block) && block.AtImpact != null)
            PlayConfirmedOrPredicted(Block, heading, BlockImpactStrength, key);
    }

    private static AttackKey? Key(NetEntity? attacker, NetEntity? weapon, uint id)
        => id != 0 && attacker is { } a && weapon is { } w ? new AttackKey(a, w, id) : null;

    private bool IsLocal(NetEntity defender) => EnsureOwner() && _owner is { } owner && GetNetEntity(owner) == defender;

    private void OnBlock(MeleeBlockImpactCueEvent ev)
    {
        if (_intensity <= 0f || !IsLocal(ev.Defender))
            return;
        var key = Key(ev.Attacker, ev.AttackWeapon, ev.AttackId);
        PlayConfirmedOrPredicted(Block, ev.Heading, BlockImpactStrength, key);
    }

    private void OnParry(MeleeParryImpactCueEvent ev)
    {
        if (_intensity > 0f && IsLocal(ev.Defender))
            PlayConfirmedOrPredicted(Parry, ev.Heading, 1f, Key(ev.Attacker, ev.AttackWeapon, ev.AttackId));
    }

    private void RememberIncomingDirection(Angle heading)
    {
        if (!double.IsFinite(heading.Theta))
            return;

        var away = -heading.ToWorldVec();
        if (away.LengthSquared() < 0.000001f)
            return;

        _lastIncomingDirection = Vector2.Normalize(away);
        _lastIncomingAt = _timing.RealTime;
        _hasIncomingDirection = true;
    }

    private void PlayConfirmedOrPredicted(string id, Angle heading, float strength, AttackKey? key)
    {
        RememberIncomingDirection(heading);
        if (key is { } identity && _played.ContainsKey(identity))
            return;
        if (Play(id, heading, strength) && key is { } played)
            _played[played] = _timing.RealTime;
    }

    public bool Play(string id, Angle incomingHeading, float impactStrength)
    {
        if (!double.IsFinite(incomingHeading.Theta))
            return false;
        return Play(id, -incomingHeading.ToWorldVec(), impactStrength);
    }

    private bool Play(string id, Vector2 direction, float impactStrength)
    {
        if (_intensity <= 0f || !EnsureOwner() || !float.IsFinite(impactStrength) ||
            !float.IsFinite(direction.X) || !float.IsFinite(direction.Y) ||
            !_prototypes.TryIndex<CameraShakePrototype>(id, out var profile) ||
            !float.IsFinite(profile.Duration) || profile.Duration <= 0f ||
            !float.IsFinite(profile.Amplitude) || !float.IsFinite(profile.Rotation) ||
            !float.IsFinite(profile.AttackTime) || !float.IsFinite(profile.ReferenceDamage) ||
            !float.IsFinite(profile.Frequency) || !float.IsFinite(profile.Damping) ||
            profile.Bounce && profile.Sway)
            return false;

        var strength = profile.Sway || profile.Bounce
            ? 1f
            : Math.Clamp(impactStrength / MathF.Max(1f, profile.ReferenceDamage), 0f, 1f);
        if (strength <= 0f)
            return false;

        if (direction.LengthSquared() < 0.000001f)
            direction = Vector2.UnitY;
        else
            direction = Vector2.Normalize(direction);

        // Parry redirects sideways; use a deterministic tangent instead of random movement.
        if (profile.Sway)
            direction = new Vector2(-direction.Y, direction.X);

        if (_effects.Count >= 32)
            _effects.RemoveAt(0);
        _effects.Add(new Shake(profile, direction, strength, _timing.RealTime));
        return true;
    }

    private void UpdatePoiseBreak(EntityUid owner, bool allowEffect)
    {
        if (!TryComp<PoiseComponent>(owner, out var poise))
        {
            _poiseStateInitialized = false;
            return;
        }

        if (!_poiseStateInitialized)
        {
            _lastPoiseBroken = poise.PoiseBroken;
            _poiseStateInitialized = true;
            return;
        }

        if (poise.PoiseBroken && !_lastPoiseBroken && allowEffect)
        {
            var now = _timing.RealTime;
            if (!_hasPoiseBreakShakeTime || now - _lastPoiseBreakShakeAt >= PoiseBreakDuplicateWindow)
            {
                var direction = _hasIncomingDirection && now - _lastIncomingAt <= IncomingDirectionLifetime
                    ? _lastIncomingDirection
                    : Vector2.UnitY;
                Play(PoiseBreak, direction, 1f);
                _lastPoiseBreakShakeAt = now;
                _hasPoiseBreakShakeTime = true;
            }
        }

        _lastPoiseBroken = poise.PoiseBroken;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (!EnsureOwner() || _owner is not { } owner)
        {
            ClearEffects();
            return;
        }

        var viewport = _eyes.MainViewport as ScalingViewport;
        UpdatePoiseBreak(owner, !_timing.Paused && _intensity > 0f && viewport != null);
        if (viewport == null || _timing.Paused)
        {
            ClearEffects();
            return;
        }

        if (_viewport != viewport)
        {
            _viewport?.SetVisualCameraOffset(Vector2.Zero, Angle.Zero);
            _viewport = viewport;
        }
        var now = _timing.RealTime;
        _expired.Clear();
        foreach (var (key, time) in _played)
            if (now - time > TimeSpan.FromSeconds(10))
                _expired.Add(key);
        foreach (var key in _expired)
            _played.Remove(key);

        Vector2 translation = default;
        var rotation = 0f;
        for (var i = _effects.Count - 1; i >= 0; i--)
        {
            var effect = _effects[i];
            var profile = effect.Profile;
            var age = (float)(now - effect.Start).TotalSeconds;
            if (age >= profile.Duration || age < 0f)
            {
                _effects.RemoveAt(i);
                continue;
            }

            var t = age / profile.Duration;
            var envelope = profile.Bounce
                ? CameraShakeMath.Bounce(age, profile.Duration, profile.AttackTime, profile.Frequency, profile.Damping)
                : profile.Sway
                    ? CameraShakeMath.Sway(t)
                    : CameraShakeMath.Kick(t, Math.Clamp(profile.AttackTime / profile.Duration, 0.001f, 0.999f));
            var weight = envelope * effect.Strength * _intensity;
            translation += effect.Direction * (Math.Clamp(profile.Amplitude, 0f, MaxTranslation) * weight);
            rotation += Math.Clamp(profile.Rotation, -MaxRotation, MaxRotation) * weight;
        }

        if (translation.LengthSquared() > MaxTranslation * MaxTranslation)
            translation = Vector2.Normalize(translation) * MaxTranslation;
        if (_effects.Count == 0)
            ClearEffects();
        else
            viewport.SetVisualCameraOffset(translation, Angle.FromDegrees(Math.Clamp(rotation, -MaxRotation, MaxRotation)));
    }

    private void ClearEffects()
    {
        _effects.Clear();
        _viewport?.SetVisualCameraOffset(Vector2.Zero, Angle.Zero);
        _viewport = null;
    }

    private void Clear()
    {
        ClearEffects();
        _played.Clear();
        _owner = null;
        _hasIncomingDirection = false;
        _lastIncomingDirection = Vector2.Zero;
        _lastIncomingAt = TimeSpan.Zero;
        _poiseStateInitialized = false;
        _lastPoiseBroken = false;
        _hasPoiseBreakShakeTime = false;
        _lastPoiseBreakShakeAt = TimeSpan.Zero;
    }

    public override void Shutdown()
    {
        _players.LocalPlayerDetached -= OnDetached;
        Clear();
        base.Shutdown();
    }
}

internal static class CameraShakeMath
{
    public static float Kick(float t, float peak)
    {
        if (t <= 0f || t >= 1f) return 0f;
        if (t < peak)
        {
            var x = t / peak;
            return x * x * (3f - 2f * x);
        }
        var recovery = (1f - t) / (1f - peak);
        return recovery * recovery * recovery;
    }

    public static float Sway(float t)
    {
        if (t <= 0f || t >= 1f) return 0f;
        var value = MathF.Sin(MathF.PI * t);
        return value * value;
    }

    /// <summary>Damped, directional oscillation with a short attack and a clean final fade.</summary>
    public static float Bounce(float age, float duration, float attackTime, float frequency, float damping)
    {
        if (age <= 0f || duration <= 0f || age >= duration)
            return 0f;

        var attackDuration = Math.Clamp(attackTime, 0.001f, MathF.Min(0.1f, duration * 0.5f));
        var attackT = Math.Clamp(age / attackDuration, 0f, 1f);
        var attack = attackT * attackT * (3f - 2f * attackT);
        var elapsed = MathF.Max(0f, age - attackDuration);
        var oscillation = MathF.Cos(2f * MathF.PI * MathF.Max(0.1f, frequency) * elapsed);
        var decay = MathF.Exp(-MathF.Max(0f, damping) * elapsed);
        const float fadeDuration = 0.05f;
        var fadeT = Math.Clamp((duration - age) / fadeDuration, 0f, 1f);
        var fade = fadeT * fadeT * (3f - 2f * fadeT);
        return attack * oscillation * decay * fade;
    }
}
