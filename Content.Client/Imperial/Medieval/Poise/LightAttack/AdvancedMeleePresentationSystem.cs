using System;
using System.Collections.Generic;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.MeleeParry.Components;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.Timing;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using ClientMelee = Content.Client.Weapons.Melee.MeleeWeaponSystem;

namespace Content.Client.Imperial.Medieval.Poise.LightAttack;

/// <summary>Observer-only scheduled playback; this system never executes attacks.</summary>
public sealed class AdvancedMeleePresentationSystem : EntitySystem
{
    [Dependency] private readonly IClientGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly ClientMelee _melee = default!;
    private readonly Dictionary<NetEntity, AdvancedMeleePresentationTimeline> _latest = new();
    private readonly Dictionary<AdvancedMeleePresentationKey, Running> _running = new();
    private readonly List<AdvancedMeleePresentationKey> _remove = new();
    private readonly List<NetEntity> _prune = new();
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
        var local = GetNetEntity(_players.LocalEntity);
        if (local == message.Attacker)
            return false;
        if (_latest.TryGetValue(message.Weapon, out var current))
        {
            if (message.Revision <= current.Message!.Revision)
                return false;
            if (current.Key == AdvancedMeleePresentationTimeline.KeyFor(message))
                return current.Accept(message, local);
        }
        var timeline = new AdvancedMeleePresentationTimeline();
        if (!timeline.Accept(message, local))
            return false;
        _latest[message.Weapon] = timeline;
        return true;
    }

    internal bool HasPresented(MsgAdvancedLightAttackCue message, out AdvancedMeleePresentationTimeline? timeline)
        => _latest.TryGetValue(message.Weapon, out timeline) && timeline.Presented &&
           timeline.Key == AdvancedMeleePresentationTimeline.KeyFor(message);

    internal static (TimeSpan AttackTime, TimeSpan WindupTime) GetWindupTimes(MsgAdvancedLightAttackCue message,
        AdvancedMeleePresentationTimeline? timeline, TimeSpan snapshotTime, TimeSpan serverRealTime, TimeSpan? inputTime)
    {
        if (timeline == null || timeline.Message != message)
            return (snapshotTime, snapshotTime);

        var attackTime = timeline.AttackTime(snapshotTime, serverRealTime);
        var windupTime = attackTime < message.CueStarts ? attackTime : timeline.WindupTime(attackTime, inputTime);
        return (attackTime, windupTime);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var snapshotTime = AdvancedMeleePresentationTimeline.ObserverTime(_timing);
        var serverRealTime = _timing.Paused ? TimeSpan.Zero : _timing.ServerTime;
        foreach (var timeline in _latest.Values)
        {
            if (timeline.Presented)
                continue;

            var message = timeline.Message!;
            var now = timeline.AttackTime(snapshotTime, serverRealTime);
            // Early cues show the windup immediately. Play the actual swing once the server confirms it,
            // or use the existing scheduled playback when the buffered snapshot reaches the strike.
            if (!timeline.SwingDue(now, snapshotTime))
                continue;

            if (GetPlaybackEntities(message, now) is not { } entities)
                continue;

            var playback = _melee.CreateObserverMeleeSwing(entities.Attacker.Owner, entities.Weapon.Owner,
                message.Presentation!, timeline.Elapsed(now), message.PresentationStrike);
            if (playback == null)
                continue;
            timeline.MarkPresented();
            _running[timeline.Key] = new Running(timeline, playback, entities.Attacker, entities.Weapon);
        }
        _remove.Clear();
        foreach (var (key, running) in _running)
        {
            var message = running.Timeline.Message!;
            var now = running.Timeline.AttackTime(snapshotTime, serverRealTime);
            if (message.PresentationState == AdvancedMeleeVisualState.Cancelled ||
                GetPlaybackEntities(message, now, running) == null)
            {
                running.Playback.Dispose();
                _remove.Add(key);
                continue;
            }
            if (message.Presentation is { } data)
                running.Playback.Reconfigure(data);
            if (!running.Playback.Sample(running.Timeline.Elapsed(now)))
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

    internal bool WasInterruptedByParry(EntityUid user, MsgAdvancedLightAttackCue cue, TimeSpan now)
        => TryComp<MeleeParryStorageComponent>(user, out var parry) &&
           AdvancedMeleePresentationTimeline.InterruptedByParry(cue, parry.VisualStarts, parry.VisualEnds, now);

    private (Entity<MetaDataComponent> Attacker, Entity<MetaDataComponent> Weapon)? GetPlaybackEntities(
        MsgAdvancedLightAttackCue message, TimeSpan now, Running? running = null)
    {
        if (GetAttachedEntity(message.Attacker, running?.Attacker) is not { Comp.EntityPaused: false } attacker ||
            attacker.Owner == _players.LocalEntity)
            return null;

        if (GetAttachedEntity(message.Weapon, running?.Weapon) is not { } weapon ||
            WasInterruptedByParry(attacker.Owner, message, now))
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
