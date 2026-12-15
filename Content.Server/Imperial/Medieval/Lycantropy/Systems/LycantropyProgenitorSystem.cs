using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.Actions;
using Content.Server.Atmos.Rotting;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.Boss;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Server.Imperial.Medieval.Telepathy;
using Content.Server.Imperial.Medieval.Tracker;
using Content.Server.Polymorph.Components;
using Content.Server.Popups;
using Content.Server.Stunnable;
using Content.Shared.Body.Components;
using Content.Shared.Chat;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Imperial.Medieval.Telepathy;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Server.Audio;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed class LycantropyProgenitorSystem : EntitySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly BossHealthBarServerSystem _bossBar = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly GameTicker _gameTicker = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly LycantropySystem _lycantropy = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly MedievalLycantropyRuleSystem _rule = default!;
    [Dependency] private readonly MedievalTelepathySystem _telepathy = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly PuddleSystem _puddle = default!;
    [Dependency] private readonly RottingSystem _rotting = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutionContainer = default!;
    [Dependency] private readonly StunSystem _stun = default!;
    [Dependency] private readonly TargetTrackerSystem _targetTracker = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private const string BloodSolutionName = "bloodstream";

    private sealed class PendingProgenitorSpawn
    {
        public MapId MapId;
        public Vector2 WorldPos;
        public EntityUid? LairAnchorUid;
        public EntityUid? ExistingLairUid;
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
        SubscribeLocalEvent<LycantropyProgenitorComponent, ProgenitorBloodFeastActionEvent>(OnBloodFeastAction);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ProgenitorBloodFeastDoAfterEvent>(OnBloodFeastDoAfter);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ProgenitorVoluntaryRoarActionEvent>(OnVoluntaryRoar);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ProgenitorStunRoarActionEvent>(OnStunRoar);
        SubscribeLocalEvent<LycantropyProgenitorComponent, ComponentShutdown>(OnProgenitorShutdown);

        SubscribeLocalEvent<LycantropyProgenitorLairComponent, DamageChangedEvent>(OnLairDamageChanged);
        SubscribeLocalEvent<LycantropyProgenitorLairComponent, InteractHandEvent>(OnLairInteractHand);
        SubscribeLocalEvent<LycantropyProgenitorLairComponent, ActivateInWorldEvent>(OnLairActivateInWorld);
        SubscribeLocalEvent<LycantropyProgenitorLairComponent, GetVerbsEvent<ActivationVerb>>(OnLairGetVerbs);

        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, ComponentStartup>(OnProgenitorWolfStartup);
    }

    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _pendingSpawns.Clear();
        _wolfActionGranted.Clear();
        _completedProgenitorsCount = 0;
        _rewardsUnlocked = false;
        _telepathyActive = false;
    }

    private void OnProgenitorWolfStartup(EntityUid uid, LycantropyProgenitorWolfComponent comp, ComponentStartup args)
    {
        _lycantropy.SyncProgenitorAura(uid);

        if (_telepathyActive)
            _telepathy.AddChannel(uid, _unlockedTelepathyChannel);
    }

    private void OnCalendarEventStarted(CalendarEventStartedEvent args)
    {
        if (args.SpawnedEntities.Count == 0)
            return;

        var spawners = new List<EntityUid>();
        var lairAnchors = new List<EntityUid>();
        var directLairs = new List<EntityUid>();

        foreach (var info in args.SpawnedEntities)
        {
            if (TerminatingOrDeleted(info.Entity))
                continue;

            if (HasComp<LycantropyProgenitorSpawnerComponent>(info.Entity))
                spawners.Add(info.Entity);
            else if (HasComp<LycantropyProgenitorLairAnchorComponent>(info.Entity))
                lairAnchors.Add(info.Entity);
            else if (HasComp<LycantropyProgenitorLairComponent>(info.Entity))
                directLairs.Add(info.Entity);
        }

        if (spawners.Count == 0 || (lairAnchors.Count == 0 && directLairs.Count == 0))
            return;

        if (lairAnchors.Count > 0)
        {
            var pairsCount = Math.Min(spawners.Count, lairAnchors.Count);
            for (var i = 0; i < pairsCount; i++)
            {
                var spawnerXform = Transform(spawners[i]);
                _pendingSpawns.Add(new PendingProgenitorSpawn
                {
                    MapId = spawnerXform.MapID,
                    WorldPos = _transform.GetWorldPosition(spawnerXform),
                    LairAnchorUid = lairAnchors[i]
                });
            }

            return;
        }

        var directPairsCount = Math.Min(spawners.Count, directLairs.Count);
        for (var i = 0; i < directPairsCount; i++)
        {
            var spawnerXform = Transform(spawners[i]);
            _pendingSpawns.Add(new PendingProgenitorSpawn
            {
                MapId = spawnerXform.MapID,
                WorldPos = _transform.GetWorldPosition(spawnerXform),
                ExistingLairUid = directLairs[i]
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

        var lair = ClaimOrSpawnLairForProgenitor(uid);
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

        foreach (var actionId in comp.StartingActions)
        {
            _actions.AddAction(uid, actionId);
        }

        _actions.AddAction(uid, ref comp.InfectAction, comp.InfectActionId);

        _unlockedTelepathyChannel = comp.RewardTelepathyChannel;
        EnableTelepathyForAll();
    }

    private EntityUid? ClaimOrSpawnLairForProgenitor(EntityUid progenitorUid)
    {
        var xform = Transform(progenitorUid);
        var pos = _transform.GetWorldPosition(xform);

        _pendingSpawns.RemoveAll(p =>
            (p.LairAnchorUid == null || TerminatingOrDeleted(p.LairAnchorUid.Value)) &&
            (p.ExistingLairUid == null || TerminatingOrDeleted(p.ExistingLairUid.Value)));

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

            if (best.LairAnchorUid is { } anchorUid &&
                !TerminatingOrDeleted(anchorUid) &&
                TryComp<LycantropyProgenitorLairAnchorComponent>(anchorUid, out var anchorComp))
            {
                return SpawnLairAtAnchor(anchorUid, anchorComp);
            }

            if (best.ExistingLairUid is { } existingUid && !TerminatingOrDeleted(existingUid))
                return existingUid;
        }

        var anchorQuery = EntityQueryEnumerator<LycantropyProgenitorLairAnchorComponent>();
        while (anchorQuery.MoveNext(out var anchorUid, out var anchorComp))
        {
            if (!TerminatingOrDeleted(anchorUid))
                return SpawnLairAtAnchor(anchorUid, anchorComp);
        }

        var lairQuery = EntityQueryEnumerator<LycantropyProgenitorLairComponent>();
        while (lairQuery.MoveNext(out var lairUid, out var lairComp))
        {
            if (!TerminatingOrDeleted(lairUid) && lairComp.LinkedProgenitor == null && !lairComp.Completed)
                return lairUid;
        }

        return null;
    }

    private EntityUid SpawnLairAtAnchor(EntityUid anchorUid, LycantropyProgenitorLairAnchorComponent anchorComp)
    {
        var coords = Transform(anchorUid).Coordinates;
        var lairUid = Spawn(anchorComp.LairPrototype, coords);
        QueueDel(anchorUid);
        return lairUid;
    }

    private void OnLairDamageChanged(EntityUid uid, LycantropyProgenitorLairComponent comp, DamageChangedEvent args)
    {
        if (comp.IsBroken || comp.Completed || !args.DamageIncreased)
            return;

        if (comp.BrokenPrototype != null && args.Damageable.TotalDamage >= comp.BreakDamageThreshold)
        {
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
                if (pending.ExistingLairUid == uid)
                    pending.ExistingLairUid = brokenUid;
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
            return;
        }

        var curTime = _timing.CurTime;
        if (curTime >= comp.NextAttackNotifyTime &&
            comp.LinkedProgenitor is { } ownerProgenitor &&
            !TerminatingOrDeleted(ownerProgenitor) &&
            _mobState.IsAlive(ownerProgenitor))
        {
            comp.NextAttackNotifyTime = curTime + comp.AttackNotifyCooldown;
            SendProgenitorChatNotification(
                ownerProgenitor,
                Loc.GetString("chat-lycantropy-progenitor-lair-under-attack"),
                Color.OrangeRed);
        }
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

        if (_container.TryGetContainer(uid, "tearing_weapon", out var tearingContainer))
        {
            foreach (var item in tearingContainer.ContainedEntities)
            {
                if (TryComp<MeleeWeaponComponent>(item, out var innerMelee))
                {
                    innerMelee.Damage *= dmgMult;
                    Dirty(item, innerMelee);
                }
            }
        }

        _bossBar.SyncNonBossHealth(uid);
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
        if (!comp.ApplyingOverdueDamage)
            _lycantropy.RecordHostileDamage(uid, args);

        if (!args.DamageIncreased || comp.ApplyingOverdueDamage || comp.ActiveLairDoAfter == null)
            return;

        _doAfter.Cancel(comp.ActiveLairDoAfter);
        comp.ActiveLairDoAfter = null;
    }

    private void OnProgenitorMeleeAttack(EntityUid uid, LycantropyProgenitorComponent comp, MeleeAttackEvent args)
    {
        _lycantropy.ClearTearingWeapon(uid, comp.TearingAction);

        if (comp.ActiveLairDoAfter != null)
        {
            _doAfter.Cancel(comp.ActiveLairDoAfter);
            comp.ActiveLairDoAfter = null;
        }

        if (comp.ActiveBloodFeastDoAfter != null)
        {
            _doAfter.Cancel(comp.ActiveBloodFeastDoAfter);
        }
    }

    private void OnLairDoAfter(EntityUid uid, LycantropyProgenitorComponent comp, ProgenitorLairDoAfterEvent args)
    {
        comp.ActiveLairDoAfter = null;

        if (args.Handled || args.Cancelled || comp.ReachedLair || !_mobState.IsAlive(uid))
            return;

        args.Handled = true;
        CompleteProgenitorJourney(uid, comp);
    }

    private void OnBloodFeastAction(EntityUid uid, LycantropyProgenitorComponent comp, ProgenitorBloodFeastActionEvent args)
    {
        if (args.Handled || !_mobState.IsAlive(uid) || comp.ActiveBloodFeastDoAfter != null)
            return;

        var target = args.Target;
        if (target == uid || TerminatingOrDeleted(target))
            return;

        if (!_mobState.IsDead(target))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-blood-feast-not-dead"), uid, uid);
            return;
        }

        if (!HasComp<BloodstreamComponent>(target))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-blood-feast-no-blood"), uid, uid);
            return;
        }

        if (_rotting.IsRotten(target))
        {
            args.Handled = true;
            DoBloodFeastLunge(uid, target);

            if (args.TickSound != null)
                _audio.PlayPvs(args.TickSound, target);

            var rotDamage = new DamageSpecifier();
            rotDamage.DamageDict["Blunt"] = FixedPoint2.New(args.RottenBluntDamage);
            _damage.TryChangeDamage(target, rotDamage, ignoreResistances: true, origin: uid);

            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-blood-feast-rotten"), uid, uid);
            return;
        }

        if (!_solutionContainer.TryGetSolution(target, BloodSolutionName, out _, out var bloodSolution) ||
            bloodSolution.MaxVolume <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-blood-feast-no-blood"), uid, uid);
            return;
        }

        var bloodFraction = bloodSolution.FillFraction;
        if (bloodFraction < args.MinBloodFraction)
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-blood-feast-too-little-blood"), uid, uid);
            return;
        }

        var drainPerTick = Math.Max(0.01f, args.DrainFractionPerTick);
        var tickInterval = args.TickInterval > TimeSpan.Zero ? args.TickInterval : TimeSpan.FromSeconds(0.5);
        var fullDurationSeconds = (1f / drainPerTick) * tickInterval.TotalSeconds;
        var duration = TimeSpan.FromSeconds(Math.Max(0.1, fullDurationSeconds * bloodFraction));

        var doAfterArgs = new DoAfterArgs(EntityManager, uid, duration, new ProgenitorBloodFeastDoAfterEvent(), uid, target: target)
        {
            BreakOnMove = true,
            BreakOnHandChange = false,
            BreakOnWeightlessMove = true,
            BreakOnDamage = false,
            NeedHand = false,
            MovementThreshold = 0.3f
        };

        if (!_doAfter.TryStartDoAfter(doAfterArgs, out var doAfterId))
            return;

        args.Handled = true;
        comp.ActiveBloodFeastDoAfter = doAfterId;
        comp.BloodFeastTarget = target;
        comp.BloodFeastTickInterval = tickInterval;
        comp.BloodFeastDrainFractionPerTick = drainPerTick;
        comp.BloodFeastFullSlashDamage = args.FullSlashDamage;
        comp.BloodFeastFullBluntDamage = args.FullBluntDamage;
        comp.BloodFeastHealPerUnit = args.HealPerBloodUnit;
        comp.BloodFeastHumanoidHealMultiplier = args.HumanoidHealMultiplier;
        comp.BloodFeastTotalHealed = FixedPoint2.Zero;
        comp.BloodFeastTickSound = args.TickSound;
        comp.NextBloodFeastTick = _timing.CurTime + tickInterval;
    }

    private void OnBloodFeastDoAfter(EntityUid uid, LycantropyProgenitorComponent comp, ProgenitorBloodFeastDoAfterEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var target = comp.BloodFeastTarget;
        if (!args.Cancelled && _mobState.IsAlive(uid) && target is { } targetUid)
        {
            ExecuteBloodFeastTick(uid, comp, targetUid, drainAllRemaining: true);
        }

        if (comp.BloodFeastTotalHealed > FixedPoint2.Zero && !TerminatingOrDeleted(uid))
        {
            var healedDisplay = (int) Math.Round(comp.BloodFeastTotalHealed.Float());
            _popup.PopupEntity(
                Loc.GetString("popup-lycantropy-progenitor-blood-feast-healed", ("amount", healedDisplay)),
                uid,
                uid);
        }

        ClearBloodFeastState(comp);
    }

    private void UpdateBloodFeast(EntityUid uid, LycantropyProgenitorComponent comp, TimeSpan curTime)
    {
        if (comp.ActiveBloodFeastDoAfter == null)
            return;

        if (comp.BloodFeastTarget is not { } target ||
            TerminatingOrDeleted(target) ||
            !_mobState.IsDead(target))
        {
            _doAfter.Cancel(comp.ActiveBloodFeastDoAfter);
            return;
        }

        if (curTime < comp.NextBloodFeastTick)
            return;

        comp.NextBloodFeastTick = curTime + comp.BloodFeastTickInterval;
        var hasBloodLeft = ExecuteBloodFeastTick(uid, comp, target, drainAllRemaining: false);
        if (!hasBloodLeft && comp.ActiveBloodFeastDoAfter != null)
            _doAfter.Cancel(comp.ActiveBloodFeastDoAfter);
    }

    private bool ExecuteBloodFeastTick(EntityUid uid, LycantropyProgenitorComponent comp, EntityUid target, bool drainAllRemaining)
    {
        if (TerminatingOrDeleted(target) || !_mobState.IsDead(target))
            return false;

        if (!_solutionContainer.TryGetSolution(target, BloodSolutionName, out var bloodSolEnt, out var bloodSolution) ||
            bloodSolution.Volume <= FixedPoint2.Zero ||
            bloodSolution.MaxVolume <= FixedPoint2.Zero)
        {
            return false;
        }

        var maxVolume = bloodSolution.MaxVolume;
        var desiredDrain = drainAllRemaining
            ? bloodSolution.Volume
            : FixedPoint2.Min(bloodSolution.Volume, maxVolume * comp.BloodFeastDrainFractionPerTick);

        if (desiredDrain <= FixedPoint2.Zero)
            return false;

        var split = _solutionContainer.SplitSolution(bloodSolEnt.Value, desiredDrain);
        var actualDrained = split.Volume;
        if (actualDrained <= FixedPoint2.Zero)
            return false;

        _puddle.TrySpillAt(target, split, out _, sound: false);
        DoBloodFeastLunge(uid, target);

        if (comp.BloodFeastTickSound != null)
            _audio.PlayPvs(comp.BloodFeastTickSound, target);

        var portion = actualDrained.Float() / maxVolume.Float();
        var damageSpec = new DamageSpecifier();
        if (comp.BloodFeastFullSlashDamage > 0f)
            damageSpec.DamageDict["Slash"] = FixedPoint2.New(comp.BloodFeastFullSlashDamage * portion);

        if (comp.BloodFeastFullBluntDamage > 0f)
            damageSpec.DamageDict["Blunt"] = FixedPoint2.New(comp.BloodFeastFullBluntDamage * portion);

        if (damageSpec.DamageDict.Count > 0)
            _damage.TryChangeDamage(target, damageSpec, ignoreResistances: true, origin: uid);

        var healMult = HasComp<HumanoidAppearanceComponent>(target) ? comp.BloodFeastHumanoidHealMultiplier : 1f;
        var healAmount = FixedPoint2.New(actualDrained.Float() * comp.BloodFeastHealPerUnit * healMult);

        if (healAmount > FixedPoint2.Zero && TryComp<DamageableComponent>(uid, out var damageable))
        {
            var before = damageable.TotalDamage;
            _lycantropy.HealTotalDamage(uid, healAmount, damageable);
            var healed = FixedPoint2.Max(FixedPoint2.Zero, before - damageable.TotalDamage);
            comp.BloodFeastTotalHealed += healed;
        }

        return !TerminatingOrDeleted(target) && bloodSolution.Volume > FixedPoint2.Zero;
    }

    private void DoBloodFeastLunge(EntityUid user, EntityUid target)
    {
        if (!TryComp<TransformComponent>(user, out var userXform) ||
            !TryComp<TransformComponent>(target, out var targetXform))
        {
            return;
        }

        if (userXform.MapID != targetXform.MapID)
            return;

        var targetPos = _transform.GetWorldPosition(targetXform);
        var invMatrix = _transform.GetInvWorldMatrix(userXform);
        var localPos = Vector2.Transform(targetPos, invMatrix);

        if (localPos.LengthSquared() <= 0.0001f)
        {
            localPos = new Vector2(0f, -0.5f);
        }
        else
        {
            localPos = userXform.LocalRotation.RotateVec(localPos);
            const float maxVisualLength = 1.5f;
            if (localPos.Length() > maxVisualLength)
                localPos = localPos.Normalized() * maxVisualLength;
        }

        _melee.DoLunge(user, user, Angle.Zero, localPos, "WeaponArcBite", predicted: false);
    }

    private void ClearBloodFeastState(LycantropyProgenitorComponent comp)
    {
        comp.ActiveBloodFeastDoAfter = null;
        comp.BloodFeastTarget = null;
        comp.BloodFeastTotalHealed = FixedPoint2.Zero;
        comp.BloodFeastTickSound = null;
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
        _unlockedWolfAction = comp.LycanRewardWolfAction;
        _unlockedTelepathyChannel = comp.RewardTelepathyChannel;

        GrantPointsToAllLycanthropes(rewardPoints);
        GrantUnlockedRewardsToExisting();

        _actions.AddAction(uid, comp.VoluntaryRoarAction);
        _actions.AddAction(uid, comp.StunRoarAction);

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

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent, PolymorphedEntityComponent>();
        while (wolfQuery.MoveNext(out var wolfUid, out _, out var polymorphed))
        {
            if (polymorphed.Parent is not { } parent ||
                !rewardedParents.Add(parent) ||
                !TryComp<LycantropyComponent>(parent, out var parentLycan))
            {
                continue;
            }

            var scaledPoints = Math.Max(1, (int) Math.Round(points * _lycantropy.GetPointsMultiplier(wolfUid)));
            parentLycan.Points += scaledPoints;
            Dirty(parent, parentLycan);
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-points", ("points", scaledPoints)), wolfUid, wolfUid);
        }

        var giftWolfQuery = EntityQueryEnumerator<LycantropyProgenitorWolfComponent, PolymorphedEntityComponent>();
        while (giftWolfQuery.MoveNext(out var wolfUid, out _, out var polymorphed))
        {
            if (polymorphed.Parent is not { } parent ||
                !rewardedParents.Add(parent) ||
                !TryComp<LycantropyComponent>(parent, out var parentLycan))
            {
                continue;
            }

            var scaledPoints = Math.Max(1, (int) Math.Round(points * _lycantropy.GetPointsMultiplier(wolfUid)));
            parentLycan.Points += scaledPoints;
            Dirty(parent, parentLycan);
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-points", ("points", scaledPoints)), wolfUid, wolfUid);
        }

        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out var lycan))
        {
            if (!rewardedParents.Add(uid))
                continue;

            var scaledPoints = Math.Max(1, (int) Math.Round(points * _lycantropy.GetPointsMultiplier(uid)));
            lycan.Points += scaledPoints;
            Dirty(uid, lycan);
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-progenitor-points", ("points", scaledPoints)), uid, uid);
        }
    }

    private void GrantUnlockedRewardsToExisting()
    {
        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out _))
        {
            GrantHumanRewards(uid);
        }

        if (_telepathyActive)
            EnableTelepathyForAll();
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
        while (query.MoveNext(out var uid, out var comp))
        {
            if (uid == excludingUid || TerminatingOrDeleted(uid) || comp.DeathHandled)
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

    private void OnStunRoar(EntityUid uid, LycantropyProgenitorComponent comp, ProgenitorStunRoarActionEvent args)
    {
        if (args.Handled || !_mobState.IsAlive(uid))
            return;

        args.Handled = true;

        _chat.TryEmoteWithChat(uid, "Howl", ChatTransmitRange.Normal, true);
        _audio.PlayGlobal(args.Sound ?? comp.RoarSound, Filter.Pvs(uid), true);

        var casterXform = Transform(uid);
        if (comp.StunRoarShockWavePrototype is { } waveProto)
            Spawn(waveProto, casterXform.Coordinates);

        if (args.Radius <= 0f || args.StunDuration <= TimeSpan.Zero)
            return;

        var casterPos = _transform.GetWorldPosition(casterXform);
        var radiusSq = args.Radius * args.Radius;

        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var targetUid, out _, out var targetXform))
        {
            if (targetUid == uid ||
                TerminatingOrDeleted(targetUid) ||
                MetaData(targetUid).EntityPaused ||
                _mobState.IsDead(targetUid))
            {
                continue;
            }

            if (HasComp<WerewolfComponent>(targetUid) || HasComp<LycantropyProgenitorComponent>(targetUid))
                continue;

            if (targetXform.MapID != casterXform.MapID)
                continue;

            if (Vector2.DistanceSquared(casterPos, _transform.GetWorldPosition(targetXform)) > radiusSq)
                continue;

            _stun.TryAddParalyzeDuration(targetUid, args.StunDuration);
        }
    }

    private void OnProgenitorMobStateChanged(EntityUid uid, LycantropyProgenitorComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
        {
            if (comp.ActiveLairDoAfter != null)
            {
                _doAfter.Cancel(comp.ActiveLairDoAfter);
                comp.ActiveLairDoAfter = null;
            }

            if (comp.ActiveBloodFeastDoAfter != null)
            {
                _doAfter.Cancel(comp.ActiveBloodFeastDoAfter);
            }
        }

        if (args.NewMobState == MobState.Dead)
            HandleProgenitorDeath(uid, comp);
    }

    private void OnProgenitorShutdown(EntityUid uid, LycantropyProgenitorComponent comp, ComponentShutdown args)
    {
        _targetTracker.StopTracking(uid, $"progenitor-lair-{uid}");

        if (comp.ActiveBloodFeastDoAfter != null)
            _doAfter.Cancel(comp.ActiveBloodFeastDoAfter);
        ClearBloodFeastState(comp);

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

        var hasOtherLiving = HasOtherLivingProgenitor(uid);
        var telepathyLost = false;
        if (_telepathyActive && !hasOtherLiving)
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

        if (hasOtherLiving)
        {
            _chat.DispatchGlobalAnnouncement(
                Loc.GetString("announcement-lycantropy-progenitor-died-another-alive"),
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
            if (comp.DeathHandled || !_mobState.IsAlive(uid))
                continue;

            UpdateBloodFeast(uid, comp, curTime);

            if (comp.ReachedLair)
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
