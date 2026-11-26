using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.Actions;
using Content.Server.Chat.Systems;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Server.Imperial.Medieval.Telepathy;
using Content.Server.Imperial.Medieval.Tracker;
using Content.Server.Polymorph.Components;
using Content.Server.Popups;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Imperial.Medieval.Telepathy;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Server.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Content.Server.Chat.Managers;
using Robust.Shared.Utility;
using Content.Server.GameTicking;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed class LycantropyProgenitorSystem : EntitySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly LycantropySystem _lycantropy = default!;
    [Dependency] private readonly MedievalLycantropyRuleSystem _rule = default!;
    [Dependency] private readonly MedievalTelepathySystem _telepathy = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly TargetTrackerSystem _targetTracker = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly GameTicker _gameTicker = default!;

    private sealed class PendingProgenitorSpawn
    {
        public MapId MapId;
        public Vector2 WorldPos;
        public EntityUid LairUid;
    }

    private readonly List<PendingProgenitorSpawn> _pendingSpawns = new();
    private readonly HashSet<EntityUid> _wolfActionGranted = new();

    private int _completedProgenitorsCount;
    private bool _rewardsUnlocked;
    private bool _telepathyActive;
    private EntProtoId _unlockedWolfAction = "LycantropyWolfMorphAction";
    private ProtoId<MedievalTelepathyChannelPrototype> _unlockedTelepathyChannel = "LycantropyTelepathy";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundCleanup);
        SubscribeLocalEvent<CalendarEventStartedEvent>(OnCalendarEventStarted);

        SubscribeLocalEvent<LycantropyProgenitorComponent, MapInitEvent>(OnProgenitorMapInit);
        SubscribeLocalEvent<LycantropyProgenitorComponent, MobStateChangedEvent>(OnProgenitorMobStateChanged);
        SubscribeLocalEvent<LycantropyProgenitorComponent, DamageChangedEvent>(OnProgenitorDamageChanged);
        SubscribeLocalEvent<LycantropyProgenitorComponent, MeleeAttackEvent>(OnProgenitorMeleeAttack);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ProgenitorLairDoAfterEvent>(OnLairDoAfter);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ProgenitorVoluntaryRoarActionEvent>(OnVoluntaryRoar);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ComponentShutdown>(OnProgenitorShutdown);

        SubscribeLocalEvent<LycantropyProgenitorLairComponent, DamageChangedEvent>(OnLairDamageChanged);
        SubscribeLocalEvent<LycantropyProgenitorLairComponent, InteractHandEvent>(OnLairInteractHand);
        SubscribeLocalEvent<LycantropyProgenitorLairComponent, ActivateInWorldEvent>(OnLairActivateInWorld);
        SubscribeLocalEvent<LycantropyProgenitorLairComponent, GetVerbsEvent<ActivationVerb>>(OnLairGetVerbs);
    }

    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _pendingSpawns.Clear();
        _wolfActionGranted.Clear();
        _completedProgenitorsCount = 0;
        _rewardsUnlocked = false;
        _telepathyActive = false;
    }

    private void OnCalendarEventStarted(CalendarEventStartedEvent args)
    {
        if (args.SpawnedEntities.Count == 0)
            return;

        var spawners = new List<EntityUid>();
        var lairs = new List<EntityUid>();

        foreach (var info in args.SpawnedEntities)
        {
            if (TerminatingOrDeleted(info.Entity))
                continue;

            if (HasComp<LycantropyProgenitorSpawnerComponent>(info.Entity))
                spawners.Add(info.Entity);
            else if (HasComp<LycantropyProgenitorLairComponent>(info.Entity))
                lairs.Add(info.Entity);
        }

        if (spawners.Count == 0 || lairs.Count == 0)
            return;

        var pairsCount = Math.Min(spawners.Count, lairs.Count);
        for (var i = 0; i < pairsCount; i++)
        {
            var spawnerXform = Transform(spawners[i]);
            _pendingSpawns.Add(new PendingProgenitorSpawn
            {
                MapId = spawnerXform.MapID,
                WorldPos = _transform.GetWorldPosition(spawnerXform),
                LairUid = lairs[i]
            });
        }
    }

    private void OnProgenitorMapInit(EntityUid uid, LycantropyProgenitorComponent comp, MapInitEvent args)
    {
        if (EntityManager.ComponentFactory.TryGetRegistration("ReplacementAccent", out var accentReg))
            EntityManager.RemoveComponent(uid, accentReg.Type);

        var now = _timing.CurTime;
        comp.ArrivalDeadline = now + comp.ArrivalTimeLimit;
        comp.NextAutoRoar = now + TimeSpan.FromSeconds(5);
        comp.NextOverdueTick = comp.ArrivalDeadline;

        var lair = ClaimLairForProgenitor(uid);
        if (lair != null)
        {
            comp.TargetLair = lair;
            if (TryComp<LycantropyProgenitorLairComponent>(lair.Value, out var lairComp))
            {
                lairComp.LinkedProgenitor = uid;
                if (lairComp.IsBroken)
                {
                    ApplyBrokenLairWeakening(uid, comp);
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-lair-broken"), uid, uid);
                }
            }
        }

        _unlockedTelepathyChannel = comp.RewardTelepathyChannel;
        EnableTelepathyForAll();
    }

    private EntityUid? ClaimLairForProgenitor(EntityUid progenitorUid)
    {
        var xform = Transform(progenitorUid);
        var pos = _transform.GetWorldPosition(xform);

        _pendingSpawns.RemoveAll(p => TerminatingOrDeleted(p.LairUid));

        PendingProgenitorSpawn? best = null;
        var bestDistSq = float.MaxValue;

        foreach (var pending in _pendingSpawns)
        {
            if (pending.MapId != xform.MapID)
                continue;

            var distSq = Vector2.DistanceSquared(pos, pending.WorldPos);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                best = pending;
            }
        }

        if (best == null && _pendingSpawns.Count > 0)
            best = _pendingSpawns[0];

        if (best != null)
        {
            _pendingSpawns.Remove(best);
            return best.LairUid;
        }

        var query = EntityQueryEnumerator<LycantropyProgenitorLairComponent>();
        while (query.MoveNext(out var lairUid, out var lairComp))
        {
            if (!TerminatingOrDeleted(lairUid) && lairComp.LinkedProgenitor == null && !lairComp.Completed)
                return lairUid;
        }

        return null;
    }

    private void OnLairDamageChanged(EntityUid uid, LycantropyProgenitorLairComponent comp, DamageChangedEvent args)
    {
        if (comp.IsBroken || comp.Completed || !args.DamageIncreased || comp.BrokenPrototype == null)
            return;

        if (args.Damageable.TotalDamage < comp.BreakDamageThreshold)
            return;

        var coords = Transform(uid).Coordinates;
        var linkedProgenitor = comp.LinkedProgenitor;

        var brokenUid = Spawn(comp.BrokenPrototype.Value, coords);
        if (TryComp<LycantropyProgenitorLairComponent>(brokenUid, out var brokenComp))
        {
            brokenComp.IsBroken = true;
            brokenComp.LinkedProgenitor = linkedProgenitor;
        }

        foreach (var pending in _pendingSpawns)
        {
            if (pending.LairUid == uid)
                pending.LairUid = brokenUid;
        }

        if (linkedProgenitor is { } progenitorUid &&
            TryComp<LycantropyProgenitorComponent>(progenitorUid, out var progenitorComp))
        {
            progenitorComp.TargetLair = brokenUid;
            ApplyBrokenLairWeakening(progenitorUid, progenitorComp);
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-lair-broken"), progenitorUid, progenitorUid);
        }

        _chat.DispatchGlobalAnnouncement(
            Loc.GetString("announcement-lycantropy-progenitor-lair-broken"),
            playSound: true,
            colorOverride: Color.FromHex("#C83E4D"),
            sender: Loc.GetString("announcement-lycantropy-sender"));

        QueueDel(uid);
    }

    private void ApplyBrokenLairWeakening(EntityUid uid, LycantropyProgenitorComponent comp)
    {
        if (comp.WeakenedByBrokenLair || TerminatingOrDeleted(uid))
            return;

        comp.WeakenedByBrokenLair = true;

        var healthMult = Math.Clamp(comp.BrokenLairHealthMultiplier, 0.1f, 1f);
        if (_mobThreshold.TryGetThresholdForState(uid, MobState.Critical, out var critThreshold) &&
            critThreshold is { } crit &&
            crit > FixedPoint2.Zero)
        {
            _mobThreshold.SetMobStateThreshold(uid, crit * healthMult, MobState.Critical);
        }

        if (_mobThreshold.TryGetThresholdForState(uid, MobState.Dead, out var deadThreshold) &&
            deadThreshold is { } dead &&
            dead > FixedPoint2.Zero)
        {
            _mobThreshold.SetMobStateThreshold(uid, dead * healthMult, MobState.Dead);
        }

        var dmgMult = Math.Clamp(comp.BrokenLairDamageMultiplier, 0.1f, 1f);
        if (TryComp<MeleeWeaponComponent>(uid, out var melee))
        {
            melee.Damage *= dmgMult;
            Dirty(uid, melee);
        }
    }

    private void OnLairInteractHand(EntityUid uid, LycantropyProgenitorLairComponent comp, InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (TryStartLairChannel(uid, comp, args.User))
            args.Handled = true;
    }

    private void OnLairActivateInWorld(EntityUid uid, LycantropyProgenitorLairComponent comp, ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        if (TryStartLairChannel(uid, comp, args.User))
            args.Handled = true;
    }

    private void OnLairGetVerbs(EntityUid uid, LycantropyProgenitorLairComponent comp, GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || comp.Completed)
            return;

        if (!TryComp<LycantropyProgenitorComponent>(args.User, out var progenitor) ||
            progenitor.ReachedLair ||
            !_mobState.IsAlive(args.User))
        {
            return;
        }

        args.Verbs.Add(new ActivationVerb
        {
            Text = Loc.GetString("verb-lycantropy-progenitor-lair-channel"),
            Act = () => TryStartLairChannel(uid, comp, args.User)
        });
    }

    private bool TryStartLairChannel(EntityUid lairUid, LycantropyProgenitorLairComponent comp, EntityUid user)
    {
        if (comp.Completed)
            return false;

        if (!TryComp<LycantropyProgenitorComponent>(user, out var progenitor))
            return false;

        if (progenitor.ReachedLair || !_mobState.IsAlive(user))
            return false;

        if (progenitor.TargetLair == null && comp.LinkedProgenitor == null)
        {
            progenitor.TargetLair = lairUid;
            comp.LinkedProgenitor = user;
            if (comp.IsBroken)
                ApplyBrokenLairWeakening(user, progenitor);
        }

        if (progenitor.TargetLair != lairUid)
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-wrong-lair"), user, user);
            return true;
        }

        if (progenitor.ActiveLairDoAfter != null)
            return true;

        var doAfterArgs = new DoAfterArgs(EntityManager, user, progenitor.LairChannelDuration, new ProgenitorLairDoAfterEvent(), user, target: lairUid)
        {
            BreakOnMove = true,
            BreakOnHandChange = HasComp<HandsComponent>(user),
            BreakOnWeightlessMove = true,
            BreakOnDamage = false,
            NeedHand = false,
            MovementThreshold = 0.25f
        };

        if (_doAfter.TryStartDoAfter(doAfterArgs, out var doAfterId))
        {
            progenitor.ActiveLairDoAfter = doAfterId;
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-lair-channel-start"), user, user);
            return true;
        }

        return false;
    }

    private void OnProgenitorDamageChanged(EntityUid uid, LycantropyProgenitorComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || comp.ApplyingOverdueDamage || comp.ActiveLairDoAfter == null)
            return;

        _doAfter.Cancel(comp.ActiveLairDoAfter);
        comp.ActiveLairDoAfter = null;
    }

    private void OnProgenitorMeleeAttack(EntityUid uid, LycantropyProgenitorComponent comp, MeleeAttackEvent args)
    {
        if (comp.ActiveLairDoAfter == null)
            return;

        _doAfter.Cancel(comp.ActiveLairDoAfter);
        comp.ActiveLairDoAfter = null;
    }

    private void OnLairDoAfter(EntityUid uid, LycantropyProgenitorComponent comp, ProgenitorLairDoAfterEvent args)
    {
        comp.ActiveLairDoAfter = null;

        if (args.Handled || args.Cancelled || comp.ReachedLair || !_mobState.IsAlive(uid))
            return;

        args.Handled = true;
        CompleteProgenitorJourney(uid, comp);
    }

    private void CompleteProgenitorJourney(EntityUid uid, LycantropyProgenitorComponent comp)
    {
        comp.ReachedLair = true;
        _targetTracker.StopTracking(uid, $"progenitor-lair-{uid}");

        if (comp.TargetLair is { } lairUid && TryComp<LycantropyProgenitorLairComponent>(lairUid, out var lairComp))
            lairComp.Completed = true;

        _completedProgenitorsCount++;
        var rewardPoints = comp.BaseRewardPoints * _completedProgenitorsCount;

        _rewardsUnlocked = true;
        _telepathyActive = true;
        _unlockedWolfAction = comp.LycanRewardWolfAction;
        _unlockedTelepathyChannel = comp.RewardTelepathyChannel;

        GrantPointsToAllLycanthropes(rewardPoints);
        GrantUnlockedRewardsToExisting();

        _actions.AddAction(uid, comp.VoluntaryRoarAction);

        _chat.DispatchGlobalAnnouncement(
            Loc.GetString("announcement-lycantropy-progenitor-reached-lair"),
            playSound: true,
            colorOverride: Color.FromHex("#C83E4D"),
            sender: Loc.GetString("announcement-lycantropy-sender"));
    }

    private void GrantPointsToAllLycanthropes(int points)
    {
        if (points <= 0)
            return;

        var rewardedParents = new HashSet<EntityUid>();

        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out var lycan))
        {
            if (!rewardedParents.Add(uid))
                continue;

            lycan.Points += points;
            Dirty(uid, lycan);
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-points", ("points", points)), uid, uid);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent, PolymorphedEntityComponent>();
        while (wolfQuery.MoveNext(out var wolfUid, out _, out var polymorphed))
        {
            if (polymorphed.Parent is not { } parent ||
                !rewardedParents.Add(parent) ||
                !TryComp<LycantropyComponent>(parent, out var parentLycan))
            {
                continue;
            }

            parentLycan.Points += points;
            Dirty(parent, parentLycan);
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-points", ("points", points)), wolfUid, wolfUid);
        }
    }

    private void GrantUnlockedRewardsToExisting()
    {
        var progenitorQuery = EntityQueryEnumerator<LycantropyProgenitorComponent>();
        while (progenitorQuery.MoveNext(out var uid, out _))
        {
            if (_telepathyActive && _mobState.IsAlive(uid))
                _telepathy.AddChannel(uid, _unlockedTelepathyChannel);
        }

        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out _))
        {
            GrantHumanRewards(uid);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent>();
        while (wolfQuery.MoveNext(out var uid, out _))
        {
            if (_telepathyActive)
                _telepathy.AddChannel(uid, _unlockedTelepathyChannel);
        }
    }

    private void GrantHumanRewards(EntityUid uid)
    {
        if (_telepathyActive)
            _telepathy.AddChannel(uid, _unlockedTelepathyChannel);

        if (_rewardsUnlocked && _wolfActionGranted.Add(uid))
            _actions.AddAction(uid, _unlockedWolfAction);
    }

    public void SyncHumanRewards(EntityUid uid)
    {
        if (_rewardsUnlocked || _telepathyActive)
            GrantHumanRewards(uid);
    }

    public void SyncWolfRewards(EntityUid uid)
    {
        if (_telepathyActive)
            _telepathy.AddChannel(uid, _unlockedTelepathyChannel);
    }

    private bool HasOtherLivingProgenitor(EntityUid excludingUid)
    {
        var query = EntityQueryEnumerator<LycantropyProgenitorComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (uid == excludingUid || TerminatingOrDeleted(uid))
                continue;

            if (_mobState.IsAlive(uid))
                return true;
        }

        return false;
    }

    private void EnableTelepathyForAll()
    {
        _telepathyActive = true;

        var progenitorQuery = EntityQueryEnumerator<LycantropyProgenitorComponent>();
        while (progenitorQuery.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && _mobState.IsAlive(uid))
                _telepathy.AddChannel(uid, _unlockedTelepathyChannel);
        }

        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out _))
        {
            _telepathy.AddChannel(uid, _unlockedTelepathyChannel);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent>();
        while (wolfQuery.MoveNext(out var uid, out _))
        {
            _telepathy.AddChannel(uid, _unlockedTelepathyChannel);

            if (TryComp<PolymorphedEntityComponent>(uid, out var polymorphed) && polymorphed.Parent is { } parent)
                _telepathy.AddChannel(parent, _unlockedTelepathyChannel);
        }

        var giftWolfQuery = EntityQueryEnumerator<LycantropyProgenitorWolfComponent>();
        while (giftWolfQuery.MoveNext(out var uid, out _))
        {
            _telepathy.AddChannel(uid, _unlockedTelepathyChannel);

            if (TryComp<PolymorphedEntityComponent>(uid, out var polymorphed) && polymorphed.Parent is { } parent)
                _telepathy.AddChannel(parent, _unlockedTelepathyChannel);
        }
    }

    private void DisableTelepathyForAll()
    {
        _telepathyActive = false;

        var query = EntityQueryEnumerator<MedievalTelepathyComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            _telepathy.RemoveChannel(uid, _unlockedTelepathyChannel);
        }

        var polymorphedQuery = EntityQueryEnumerator<PolymorphedEntityComponent>();
        while (polymorphedQuery.MoveNext(out _, out var polymorphed))
        {
            if (polymorphed.Parent is { } parent)
                _telepathy.RemoveChannel(parent, _unlockedTelepathyChannel);
        }
    }

    private void OnVoluntaryRoar(EntityUid uid, LycantropyProgenitorComponent comp, ProgenitorVoluntaryRoarActionEvent args)
    {
        if (args.Handled || !comp.ReachedLair || !_mobState.IsAlive(uid))
            return;

        args.Handled = true;

        PerformRoarBroadcast(uid, comp, trackLair: false);
        _lycantropy.ApplyVoluntaryRoarBuffs(
            uid,
            comp.VoluntaryRoarBuffRadius,
            comp.VoluntaryRoarSpeedMultiplier,
            comp.VoluntaryRoarSpeedDuration,
            comp.VoluntaryRoarHealPerSecond,
            comp.VoluntaryRoarRegenDuration);
    }

    private void OnProgenitorMobStateChanged(EntityUid uid, LycantropyProgenitorComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive && comp.ActiveLairDoAfter != null)
        {
            _doAfter.Cancel(comp.ActiveLairDoAfter);
            comp.ActiveLairDoAfter = null;
        }

        if (args.NewMobState == MobState.Dead)
            HandleProgenitorDeath(uid, comp);
    }

    private void OnProgenitorShutdown(EntityUid uid, LycantropyProgenitorComponent comp, ComponentShutdown args)
    {
        _targetTracker.StopTracking(uid, $"progenitor-lair-{uid}");

        if (_gameTicker.RunLevel == GameRunLevel.InRound && !comp.DeathHandled)
        {
            HandleProgenitorDeath(uid, comp);
            return;
        }

        if (_telepathyActive && !HasOtherLivingProgenitor(uid))
            DisableTelepathyForAll();
    }

    private void HandleProgenitorDeath(EntityUid uid, LycantropyProgenitorComponent comp)
    {
        if (comp.DeathHandled)
            return;

        comp.DeathHandled = true;
        _targetTracker.StopTracking(uid, $"progenitor-lair-{uid}");

        if (comp.TargetLair is { } lairUid && !TerminatingOrDeleted(lairUid))
            QueueDel(lairUid);

        var telepathyLost = false;
        if (_telepathyActive && !HasOtherLivingProgenitor(uid))
        {
            DisableTelepathyForAll();
            telepathyLost = true;
        }

        _audio.PlayGlobal(comp.RoarSound, Filter.Broadcast(), false);

        if (comp.ReachedLair)
        {
            var locKey = telepathyLost
                ? "announcement-lycantropy-progenitor-died-after-lair-telepathy-lost"
                : "announcement-lycantropy-progenitor-died-after-lair";

            _chat.DispatchGlobalAnnouncement(
                Loc.GetString(locKey),
                playSound: false,
                colorOverride: Color.FromHex("#C83E4D"),
                sender: Loc.GetString("announcement-lycantropy-sender"));
            return;
        }

        if (MedievalLycantropyRuleSystem.IsBloodMoon)
        {
            _chat.DispatchGlobalAnnouncement(
                Loc.GetString("announcement-lycantropy-progenitor-died-bloodmoon"),
                playSound: false,
                colorOverride: Color.FromHex("#C83E4D"),
                sender: Loc.GetString("announcement-lycantropy-sender"));
            return;
        }

        _rule.ApplyProgenitorDeathCursePenalty(comp.DeathCurseBlockedNights);

        _chat.DispatchGlobalAnnouncement(
            Loc.GetString("announcement-lycantropy-progenitor-died", ("nights", comp.DeathCurseBlockedNights)),
            playSound: false,
            colorOverride: Color.FromHex("#C83E4D"),
            sender: Loc.GetString("announcement-lycantropy-sender"));
    }

    private void PerformRoarBroadcast(EntityUid uid, LycantropyProgenitorComponent comp, bool trackLair)
    {
        _chat.TryEmoteWithChat(uid, "Howl", ChatTransmitRange.Normal, true);

        var xform = Transform(uid);
        var filter = Filter.BroadcastMap(xform.MapID);
        _audio.PlayGlobal(comp.RoarSound, filter, false);

        _lycantropy.BroadcastRoarAcrossSectors(
            uid,
            comp.RoarTrackDuration,
            comp.PlayerTrackColor,
            $"progenitor-roar-{uid}");

        if (trackLair && comp.TargetLair is { } lairUid && !TerminatingOrDeleted(lairUid))
        {
            _targetTracker.StartTrackingEntity(
                uid,
                lairUid,
                comp.LairTrackDuration,
                comp.LairTrackColor,
                $"progenitor-lair-{uid}",
                crossSector: true);
        }
    }
    private void SendProgenitorChatNotification(EntityUid uid, string message, Color color)
    {
        if (!TryComp<ActorComponent>(uid, out var actor))
            return;

        var wrapped = $"[color={color.ToHex()}]{FormattedMessage.EscapeText(message)}[/color]";
        _chatManager.ChatMessageToOne(
            ChatChannel.Server,
            message,
            wrapped,
            uid,
            false,
            actor.PlayerSession.Channel,
            color);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<LycantropyProgenitorComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.ReachedLair || comp.DeathHandled || !_mobState.IsAlive(uid))
                continue;

            if (curTime >= comp.NextAutoRoar)
            {
                comp.NextAutoRoar = curTime + comp.AutoRoarInterval;
                PerformRoarBroadcast(uid, comp, trackLair: true);
            }

            if (!comp.OverdueWarningSent &&
                comp.OverdueWarningLeadTime > TimeSpan.Zero &&
                curTime >= comp.ArrivalDeadline - comp.OverdueWarningLeadTime &&
                curTime < comp.ArrivalDeadline)
            {
                comp.OverdueWarningSent = true;
                var secondsLeft = Math.Max(1, (int) Math.Ceiling((comp.ArrivalDeadline - curTime).TotalSeconds));
                SendProgenitorChatNotification(
                    uid,
                    Loc.GetString("chat-lycantropy-progenitor-overdue-warning", ("seconds", secondsLeft)),
                    Color.Orange);
            }

            if (curTime >= comp.ArrivalDeadline && curTime >= comp.NextOverdueTick)
            {
                if (!comp.OverdueDamageStartedNotified)
                {
                    comp.OverdueDamageStartedNotified = true;
                    SendProgenitorChatNotification(
                        uid,
                        Loc.GetString("chat-lycantropy-progenitor-overdue-damage-start"),
                        Color.Crimson);
                }

                comp.NextOverdueTick = curTime + comp.OverdueDamageInterval;
                var amount = comp.OverdueBaseDamage + comp.OverdueTickCount * comp.OverdueDamageStep;
                comp.OverdueTickCount++;

                var damageSpec = new DamageSpecifier();
                damageSpec.DamageDict[comp.OverdueDamageType] = FixedPoint2.New(amount);

                comp.ApplyingOverdueDamage = true;
                try
                {
                    _damage.TryChangeDamage(uid, damageSpec, ignoreResistances: true);
                }
                finally
                {
                    comp.ApplyingOverdueDamage = false;
                }
            }
        }
    }
}
