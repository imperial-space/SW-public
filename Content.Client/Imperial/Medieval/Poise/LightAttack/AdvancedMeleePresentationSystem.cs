using System;
using System.Collections.Generic;
using Content.Client.Imperial.Medieval.CameraShake;
using Content.Shared.Imperial.ICCVar;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.Timing;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using ClientMelee = Content.Client.Weapons.Melee.MeleeWeaponSystem;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

/// <summary>Plays observer swings and confirmed swings routed to the local attacker.</summary>
public sealed class AdvancedMeleePresentationSystem : EntitySystem
{
    [Dependency] private readonly IClientGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly ClientMelee _melee = default!;
    [Dependency] private readonly CameraShakeSystem _shake = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    private readonly Dictionary<NetEntity, AdvancedMeleePresentationTimeline> _latest = new();
    private readonly Dictionary<AdvancedMeleePresentationKey, Running> _running = new();
    private readonly List<AdvancedMeleePresentationKey> _remove = new();
    private readonly List<NetEntity> _prune = new();
    private TimeSpan _nextSkillPredictionWarning;
    private sealed record Running(AdvancedMeleePresentationTimeline Timeline, ClientMelee.ObserverMeleeSwing Playback,
        Entity<MetaDataComponent> Attacker, Entity<MetaDataComponent> Weapon);

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(AdvancedLightAttackVisualSystem));
        UpdatesBefore.Add(typeof(SpriteSystem));
    }

    public bool Accept(MsgAdvancedLightAttackCue message)
    {
        if (_latest.TryGetValue(message.Weapon, out var current))
        {
            if (message.Revision <= current.Message!.Revision)
                return false;
            if (current.Key == AdvancedMeleePresentationTimeline.KeyFor(message))
                return current.Accept(message);
        }
        var timeline = new AdvancedMeleePresentationTimeline();
        if (!timeline.Accept(message))
            return false;
        _latest[message.Weapon] = timeline;
        return true;
    }

    internal bool HasPresented(MsgAdvancedLightAttackCue message, out AdvancedMeleePresentationTimeline? timeline)
        => _latest.TryGetValue(message.Weapon, out timeline) && timeline.Presented &&
           timeline.Key == AdvancedMeleePresentationTimeline.KeyFor(message);

    internal static (TimeSpan AttackTime, TimeSpan DefenseTime) GetWindupTimes(MsgAdvancedLightAttackCue message,
        AdvancedMeleePresentationTimeline? timeline, TimeSpan snapshotTime, TimeSpan serverRealTime, TimeSpan? inputTime)
    {
        if (timeline == null || timeline.Message != message)
            return (snapshotTime, snapshotTime);

        var attackTime = timeline.AttackTime(snapshotTime, serverRealTime);
        // The server clock gates phases and late feints. The defense clock supplies
        // the deadline for both the ordinary final windup fill and its parry highlight.
        var defenseTime = message.ParryCounterattack || attackTime < message.CueStarts
            ? attackTime
            : timeline.DefenseTime(attackTime, inputTime);
        return (attackTime, defenseTime);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var snapshotTime = AdvancedMeleePresentationTimeline.ObserverTime(_timing);
        var serverRealTime = _timing.Paused ? TimeSpan.Zero : _timing.ServerTime;
        var local = _players.LocalEntity;
        var netLocal = GetNetEntity(local);
        TimeSpan? inputTime = !_timing.Paused && local != null ? _timing.CurTime : null;
        foreach (var timeline in _latest.Values)
        {
            if (timeline.Presented)
                continue;

            var message = timeline.Message!;
            var (now, defenseTime) = GetWindupTimes(message, timeline, snapshotTime, serverRealTime, inputTime);
            if (message.Attacker != netLocal && message.SkillWindupOpen)
            {
                var remaining = message.Strikes - defenseTime;
                if (remaining <= TimeSpan.Zero && _timing.RealTime >= _nextSkillPredictionWarning)
                {
                    _nextSkillPredictionWarning = _timing.RealTime + TimeSpan.FromSeconds(5);
                    Log.Warning($"Skill attack {message.AttackId}: prediction might be inaccurate. " +
                        $"The final schedule has not arrived; predicted remaining windup is {remaining.TotalMilliseconds:F0} ms.");
                }
            }
            // Reuse the existing scheduled observer playback. An ordinary remote strike
            // is due when the accelerated final windup reaches the defense deadline.
            // Owner confirmations, known feints and counterattacks keep the original path.
            var predicted = inputTime.HasValue && message.Attacker != netLocal &&
                timeline.PredictedSwingDue(now, defenseTime);
            if (!predicted && !timeline.SwingDue(now, snapshotTime))
                continue;

            if (GetPlaybackEntities(message) is not { } entities)
                continue;

            // Sample the incoming defense once at the same predicted strike deadline
            // used by observer swing playback. This is cosmetic only; no attack is resolved.
            if (predicted && !timeline.DefenseSampled)
            {
                timeline.DefenseSampled = true;
                _shake.PredictDefense(message, entities.Attacker.Owner, entities.Weapon.Owner);
            }

            // A revised schedule may re-arm this attack before the old animation ends.
            if (_running.Remove(timeline.Key, out var invalidated))
                invalidated.Playback.Dispose();
            var strikeTime = predicted ? message.Strikes : message.PresentationStrike;
            var elapsed = predicted ? MathF.Max(0f, (float)(defenseTime - strikeTime).TotalSeconds) : timeline.Elapsed(now);
            var playback = _melee.CreateObserverMeleeSwing(entities.Attacker.Owner, entities.Weapon.Owner,
                message.Presentation!, elapsed, strikeTime);
            if (playback == null)
                continue;
            timeline.MarkPresented(predicted ? strikeTime : null);
            _running[timeline.Key] = new Running(timeline, playback, entities.Attacker, entities.Weapon);
            if (predicted && _config.GetCVar(ICCVars.MeleeIndicatorRuntimeTest))
                Log.Info($"[indicator-test] PREDICTED_SWING {timeline.Key}; rev={message.Revision} " +
                    $"state={message.PresentationState} defenseRemaining={(message.Strikes - defenseTime).TotalMilliseconds:F1} " +
                    $"visualRemaining={(message.Strikes - now).TotalMilliseconds:F1} " +
                    $"snapshotRemaining={(message.Strikes - snapshotTime).TotalMilliseconds:F1} elapsed={elapsed * 1000f:F1}");
        }
        _remove.Clear();
        foreach (var (key, running) in _running)
        {
            var message = running.Timeline.Message!;
            var now = running.Timeline.AttackTime(snapshotTime, serverRealTime);
            if (!running.Timeline.Presented || message.PresentationState == AdvancedMeleeVisualState.Cancelled ||
                GetPlaybackEntities(message, running) == null)
            {
                running.Playback.Dispose();
                _remove.Add(key);
                continue;
            }
            if (message.Presentation is { } data)
                running.Playback.Reconfigure(data);
            // Keep sampling the same absolute predicted clock and original strike
            // after confirmation. Do not restart or freeze on the server-clock handoff.
            var playbackTime = running.Timeline.PredictedStrike.HasValue
                ? running.Timeline.DefenseTime(now, inputTime)
                : now;
            if (!running.Playback.Sample(running.Timeline.Elapsed(playbackTime)))
            {
                running.Playback.Dispose();
                _remove.Add(key);
            }
        }
        foreach (var key in _remove)
            _running.Remove(key);

        // Keep terminal ordering while the weapon exists, including outside PVS.
        _prune.Clear();
        foreach (var (weapon, timeline) in _latest)
        {
            if ((!TryGetEntity(weapon, out var uid) || TerminatingOrDeleted(uid)) &&
                snapshotTime > timeline.Message!.ServerSimulationSample + TimeSpan.FromSeconds(10))
                _prune.Add(weapon);
        }
        foreach (var weapon in _prune)
            _latest.Remove(weapon);
    }

    private (Entity<MetaDataComponent> Attacker, Entity<MetaDataComponent> Weapon)? GetPlaybackEntities(
        MsgAdvancedLightAttackCue message, Running? running = null)
    {
        if (GetAttachedEntity(message.Attacker, running?.Attacker) is not { Comp.EntityPaused: false } attacker ||
            attacker.Owner == _players.LocalEntity && message.PresentationState != AdvancedMeleeVisualState.Confirmed)
            return null;

        if (GetAttachedEntity(message.Weapon, running?.Weapon) is not { } weapon)
            return null;

        return (attacker, weapon);
    }

    private Entity<MetaDataComponent>? GetAttachedEntity(NetEntity entity, Entity<MetaDataComponent>? cached)
    {
        Entity<MetaDataComponent> resolved;
        // Replay checkpoints can recreate a deleted entity under the same network ID.
        if (cached is { } previous && !previous.Comp.EntityDeleted)
            resolved = previous;
        else if (TryGetEntityData(entity, out var uid, out var metadata))
            resolved = (uid.Value, metadata);
        else
            return null;

        return resolved.Comp.EntityLifeStage < EntityLifeStage.Terminating &&
               (resolved.Comp.Flags & MetaDataFlags.Detached) == 0 ? resolved : null;
    }

    public void Clear()
    {
        foreach (var running in _running.Values)
            running.Playback.Dispose();
        _running.Clear();
        _latest.Clear();
    }

    public override void Shutdown()
    {
        Clear();
        base.Shutdown();
    }
}
