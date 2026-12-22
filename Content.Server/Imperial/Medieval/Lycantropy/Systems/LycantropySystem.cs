using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Actions;
using Content.Server.Administration;
using Content.Server.Body.Systems;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Server.Imperial.Medieval.Sectors;
using Content.Server.Imperial.Medieval.Telepathy;
using Content.Server.Imperial.Medieval.Tracker;
using Content.Server.Jittering;
using Content.Server.Mind;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Server.Roles;
using Content.Server.Stunnable;
using Content.Shared.Administration;
using Content.Shared.Alert;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Imperial.Medieval.Weapons;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Polymorph;
using Content.Shared.StatusEffect;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed partial class LycantropySystem : SharedLycantropySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly AppearanceSystem _appearance = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly BloodstreamSystem _blood = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly InnerWeaponSystem _inner = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly JitteringSystem _jitter = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private readonly PolymorphSystem _polymorph = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly RoleSystem _role = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly StunSystem _stun = default!;
    [Dependency] private readonly TargetTrackerSystem _targetTracker = default!;
    [Dependency] private readonly MedievalSectorSystem _sectors = default!;
    [Dependency] private readonly MedievalTelepathySystem _telepathy = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IConsoleHost _console = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly MedievalLycantropyRuleSystem _rule = default!;

    private static readonly ProtoId<AlertPrototype> AlertRoarSpeed = "MedievalLycantropyRoarSpeed";
    private static readonly ProtoId<AlertPrototype> AlertRoarRegen = "MedievalLycantropyRoarRegen";
    private static readonly ProtoId<AlertPrototype> AlertProgenitorAura = "MedievalLycantropyProgenitorAura";
    private static readonly ProtoId<PolymorphPrototype> ProgenitorGiftWolfPolymorph = "LycantropyProgenitorWolf";

    private static readonly EntProtoId SelectWerewolfFormActionId = "SelectWerewolfFormAction";
    private static readonly EntProtoId LycantropyProgressMenuActionId = "LycantropyProgressMenuAction";

    private static readonly TimeSpan ProgenitorAuraCheckInterval = TimeSpan.FromSeconds(0.5);

    private const int PointsPerNight = 0;
    private const int PointsPerInfect = 4;
    private const int PointsPerCrit = 1;
    private const float PointsRewardRadius = 15f;

    private readonly FixedPoint2 _regenAmount = 3f;
    private readonly HashSet<EntityUid> _roleJoinedLivingPlayers = new();
    private readonly HashSet<EntityUid> _morphingEntities = new();
    private readonly HashSet<EntityUid> _inProgenitorAura = new();
    private readonly HashSet<EntityUid> _currentInProgenitorAura = new();
    private readonly List<EntityUid> _progenitorAuraToRemove = new();
    private readonly List<EntityUid> _roarSpeedToRemove = new();
    private readonly List<EntityUid> _roarRegenToRemove = new();
    private readonly List<EntityUid> _expiredCrittedKeys = new();
    private readonly HashSet<EntityUid> _livingLycanUnique = new();
    private readonly List<(MapId MapId, Vector2 Pos, float RadiusSq)> _livingProgenitorsCache = new();
    private TimeSpan _nextProgenitorAuraCheck = TimeSpan.Zero;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LycantropyComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<LycantropyComponent, PolymorphWerewolfActionEvent>(OnWerewolfPolymorph);

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundCleanup);

        SubscribeLocalEvent<LycantropyRoarSpeedBuffComponent, ComponentShutdown>(OnRoarSpeedShutdown);
        SubscribeLocalEvent<LycantropyRoarSpeedBuffComponent, RefreshMovementSpeedModifiersEvent>(OnRoarSpeedRefresh);
        SubscribeLocalEvent<LycantropyRoarRegenBuffComponent, ComponentShutdown>(OnRoarRegenShutdown);

        SubscribeLocalEvent<LycantropyComponent, LycantropyWolfMorphActionEvent>(OnWolfMorphAction);

        InitializeAbilities();
        InitializeInfection();
        InitializeBloom();
        InitializeCure();
        InitializeHostile();

        _console.RegisterCommand("setlycantropynight",
            "Toggles lycanthropy night state.",
            "Usage: setlycantropynight <true|false>",
            SetNightCommand,
            CommandCompletion);
    }

    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _roleJoinedLivingPlayers.Clear();
        _morphingEntities.Clear();
        _inProgenitorAura.Clear();
        _currentInProgenitorAura.Clear();
        _progenitorAuraToRemove.Clear();
        _livingProgenitorsCache.Clear();
        _nextProgenitorAuraCheck = TimeSpan.Zero;
        _curePopupCooldowns.Clear();
        _cureTestDurationOverride = null;
        _roarSpeedToRemove.Clear();
        _roarRegenToRemove.Clear();
        _expiredCrittedKeys.Clear();
        _livingLycanUnique.Clear();
        CleanupHostile();
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        if (args.JobId == null)
            return;

        if (!TerminatingOrDeleted(args.Mob) && !_mobState.IsDead(args.Mob))
            _roleJoinedLivingPlayers.Add(args.Mob);
    }

    private void OnMapInit(EntityUid uid, LycantropyComponent comp, MapInitEvent args)
    {
        RemComp<LycantropyRevealSightComponent>(uid);

        EntityUid? formEntity = null;
        var changed = false;
        if (_actions.AddAction(uid, ref formEntity, SelectWerewolfFormActionId))
        {
            comp.Actions.Add("Form", formEntity.Value);
            changed = true;
        }

        EntityUid? shopEntity = null;
        if (_actions.AddAction(uid, ref shopEntity, LycantropyProgressMenuActionId))
        {
            comp.Actions.Add("Menu", shopEntity.Value);
            changed = true;
        }

        if (changed)
            Dirty(uid, comp);
    }

    public bool HasTransformAura(EntityUid uid)
    {
        return HasComp<LycantropyCrimsonTreeAuraComponent>(uid) ||
               HasComp<LycantropyProgenitorAuraComponent>(uid);
    }

    public bool IsNearLivingProgenitor(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || !TryComp<TransformComponent>(uid, out var targetXform))
            return false;

        var targetPos = _transform.GetWorldPosition(targetXform);
        var query = EntityQueryEnumerator<LycantropyProgenitorComponent, TransformComponent>();

        while (query.MoveNext(out var progenitorUid, out var comp, out var xform))
        {
            if (progenitorUid == uid ||
                TerminatingOrDeleted(progenitorUid) ||
                !_mobState.IsAlive(progenitorUid) ||
                comp.VoluntaryRoarBuffRadius <= 0f)
            {
                continue;
            }

            if (xform.MapID != targetXform.MapID)
                continue;

            var radiusSq = comp.VoluntaryRoarBuffRadius * comp.VoluntaryRoarBuffRadius;
            if (Vector2.DistanceSquared(targetPos, _transform.GetWorldPosition(xform)) <= radiusSq)
                return true;
        }

        return false;
    }

    public void SyncProgenitorAura(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) ||
            MetaData(uid).EntityPaused ||
            !_mobState.IsAlive(uid) ||
            HasComp<LycantropyProgenitorComponent>(uid))
        {
            return;
        }

        if (!HasComp<LycantropyComponent>(uid) &&
            !HasComp<WerewolfComponent>(uid) &&
            !HasComp<LycantropyProgenitorWolfComponent>(uid))
        {
            return;
        }

        if (IsNearLivingProgenitor(uid))
        {
            EnsureComp<LycantropyProgenitorAuraComponent>(uid);
            if (_inProgenitorAura.Add(uid))
                _alerts.ShowAlert(uid, AlertProgenitorAura);
        }
        else if (_inProgenitorAura.Remove(uid))
        {
            RemComp<LycantropyProgenitorAuraComponent>(uid);
            _alerts.ClearAlert(uid, AlertProgenitorAura);
        }
    }

    public (int Infected, int Uninfected, int Total, float Ratio) GetInfectionStats()
    {
        _roleJoinedLivingPlayers.RemoveWhere(ent => TerminatingOrDeleted(ent) || _mobState.IsDead(ent));

        var infectedCount = 0;
        var uninfectedCount = 0;

        foreach (var candidate in _roleJoinedLivingPlayers)
        {
            if (HasComp<LycantropyProgenitorComponent>(candidate))
                continue;

            if (HasComp<LycantropyComponent>(candidate) ||
                HasComp<WerewolfComponent>(candidate) ||
                HasComp<LycantropyInfectedComponent>(candidate))
            {
                infectedCount++;
            }
            else
            {
                uninfectedCount++;
            }
        }

        var total = infectedCount + uninfectedCount;
        var ratio = total > 0 ? (float) infectedCount / total : 0f;

        return (infectedCount, uninfectedCount, total, ratio);
    }

    public int GetLivingLycanthropeCount()
    {
        _livingLycanUnique.Clear();

        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out _))
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid) || HasComp<LycantropyProgenitorComponent>(uid))
                continue;

            _livingLycanUnique.Add(uid);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent>();
        while (wolfQuery.MoveNext(out var uid, out _))
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid) || HasComp<LycantropyProgenitorComponent>(uid))
                continue;

            if (TryComp<PolymorphedEntityComponent>(uid, out var poly) && poly.Parent is { } parent)
            {
                if (!HasComp<LycantropyProgenitorComponent>(parent))
                    _livingLycanUnique.Add(parent);
            }
            else
            {
                _livingLycanUnique.Add(uid);
            }
        }

        var infectedQuery = EntityQueryEnumerator<LycantropyInfectedComponent>();
        while (infectedQuery.MoveNext(out var uid, out _))
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid) || HasComp<LycantropyProgenitorComponent>(uid))
                continue;

            _livingLycanUnique.Add(uid);
        }

        return _livingLycanUnique.Count;
    }

    public void RaiseInfectionProgressEvent(EntityUid infectedEntity)
    {
        var stats = GetInfectionStats();
        var ev = new LycantropyInfectionProgressEvent(
            infectedEntity,
            stats.Infected,
            stats.Uninfected,
            stats.Total,
            stats.Ratio);
        RaiseLocalEvent(ref ev);
    }

    public float GetPointsMultiplier(EntityUid positionUid)
    {
        var mult = _rule.GetPointsMultiplier();

        if (TerminatingOrDeleted(positionUid) || !TryComp<TransformComponent>(positionUid, out var targetXform))
            return mult;

        var targetPos = _transform.GetWorldPosition(targetXform);
        var progenitorMult = 1f;

        var query = EntityQueryEnumerator<LycantropyProgenitorComponent, TransformComponent>();
        while (query.MoveNext(out var progenitorUid, out var comp, out var xform))
        {
            if (TerminatingOrDeleted(progenitorUid) ||
                !_mobState.IsAlive(progenitorUid) ||
                comp.VoluntaryRoarBuffRadius <= 0f ||
                comp.PointsAuraMultiplier <= 1f)
            {
                continue;
            }

            if (xform.MapID != targetXform.MapID)
                continue;

            var radiusSq = comp.VoluntaryRoarBuffRadius * comp.VoluntaryRoarBuffRadius;
            if (Vector2.DistanceSquared(targetPos, _transform.GetWorldPosition(xform)) <= radiusSq)
            {
                progenitorMult = Math.Max(progenitorMult, comp.PointsAuraMultiplier);
            }
        }

        return mult * progenitorMult;
    }

    public int AddPoints(EntityUid uid, int basePoints)
    {
        if (basePoints <= 0)
            return 0;

        EntityUid targetUid;
        LycantropyComponent? lycan;

        if (TryComp(uid, out lycan))
        {
            targetUid = uid;
        }
        else if (TryComp<PolymorphedEntityComponent>(uid, out var polymorphed) &&
                 polymorphed.Parent is { } parent &&
                 TryComp(parent, out lycan))
        {
            targetUid = parent;
        }
        else
        {
            return 0;
        }

        var scaled = Math.Max(1, (int) Math.Round(basePoints * GetPointsMultiplier(uid)));
        lycan.Points += scaled;
        Dirty(targetUid, lycan);
        return scaled;
    }

    public void ForceMorphAllForBloodMoon()
    {
        if (!MedievalLycantropyRuleSystem.IsBloodMoon)
            return;

        var query = EntityQueryEnumerator<LycantropyComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (TerminatingOrDeleted(uid) ||
                MetaData(uid).EntityPaused ||
                !_mobState.IsAlive(uid) ||
                _morphingEntities.Contains(uid) ||
                IsProtectedFromBloodMoonByCure(uid) ||
                HasEquippedCrossProtection(uid))
            {
                continue;
            }

            Morph(uid, comp);
        }
    }

    public void ApplyVoluntaryRoarBuffs(
        EntityUid caster,
        float radius,
        float speedMultiplier,
        TimeSpan speedDuration,
        float healPerSecond,
        TimeSpan regenDuration)
    {
        var now = _timing.CurTime;
        var casterXform = Transform(caster);
        var casterPos = _transform.GetWorldPosition(casterXform);
        var radiusSq = radius * radius;

        ApplySpeedBuff(caster, speedMultiplier, now + speedDuration);
        ApplyRegenBuff(caster, healPerSecond, now + regenDuration);

        ApplyRoarBuffsToComponent<LycantropyComponent>(caster, casterXform.MapID, casterPos, radiusSq, now, speedMultiplier, speedDuration, healPerSecond, regenDuration);
        ApplyRoarBuffsToComponent<WerewolfComponent>(caster, casterXform.MapID, casterPos, radiusSq, now, speedMultiplier, speedDuration, healPerSecond, regenDuration);
        ApplyRoarBuffsToComponent<LycantropyProgenitorWolfComponent>(caster, casterXform.MapID, casterPos, radiusSq, now, speedMultiplier, speedDuration, healPerSecond, regenDuration);
    }

    private void ApplyRoarBuffsToComponent<TComp>(
        EntityUid caster,
        MapId casterMapId,
        Vector2 casterPos,
        float radiusSq,
        TimeSpan now,
        float speedMultiplier,
        TimeSpan speedDuration,
        float healPerSecond,
        TimeSpan regenDuration)
        where TComp : IComponent
    {
        var query = EntityQueryEnumerator<TComp, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (uid == caster || TerminatingOrDeleted(uid) || MetaData(uid).EntityPaused || !_mobState.IsAlive(uid))
                continue;

            if (xform.MapID != casterMapId)
                continue;

            if (Vector2.DistanceSquared(casterPos, _transform.GetWorldPosition(xform)) > radiusSq)
                continue;

            ApplySpeedBuff(uid, speedMultiplier, now + speedDuration);
            ApplyRegenBuff(uid, healPerSecond, now + regenDuration);
        }
    }

    private void ApplySpeedBuff(EntityUid uid, float multiplier, TimeSpan endTime)
    {
        var comp = EnsureComp<LycantropyRoarSpeedBuffComponent>(uid);
        comp.SpeedMultiplier = Math.Max(comp.SpeedMultiplier, multiplier);
        comp.EndTime = endTime > comp.EndTime ? endTime : comp.EndTime;
        Dirty(uid, comp);

        _movementSpeed.RefreshMovementSpeedModifiers(uid);
        _alerts.ShowAlert(uid, AlertRoarSpeed, cooldown: (_timing.CurTime, comp.EndTime));
    }

    private void ApplyRegenBuff(EntityUid uid, float healPerSecond, TimeSpan endTime)
    {
        var comp = EnsureComp<LycantropyRoarRegenBuffComponent>(uid);
        comp.HealPerSecond = Math.Max(comp.HealPerSecond, healPerSecond);
        comp.EndTime = endTime > comp.EndTime ? endTime : comp.EndTime;
        if (comp.NextTick <= _timing.CurTime)
            comp.NextTick = _timing.CurTime + TimeSpan.FromSeconds(1);
        Dirty(uid, comp);

        _alerts.ShowAlert(uid, AlertRoarRegen, cooldown: (_timing.CurTime, comp.EndTime));
    }

    private void OnRoarSpeedShutdown(Entity<LycantropyRoarSpeedBuffComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent.Owner))
            _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);

        _alerts.ClearAlert(ent.Owner, AlertRoarSpeed);
    }

    private void OnRoarSpeedRefresh(Entity<LycantropyRoarSpeedBuffComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (_timing.CurTime < ent.Comp.EndTime)
            args.ModifySpeed(ent.Comp.SpeedMultiplier);
    }

    private void OnRoarRegenShutdown(Entity<LycantropyRoarRegenBuffComponent> ent, ref ComponentShutdown args)
    {
        _alerts.ClearAlert(ent.Owner, AlertRoarRegen);
    }

    private void OnWolfMorphAction(EntityUid uid, LycantropyComponent comp, LycantropyWolfMorphActionEvent args)
    {
        if (args.Handled)
            return;

        if (TerminatingOrDeleted(uid) || MetaData(uid).EntityPaused || !_mobState.IsAlive(uid))
            return;

        if (HasComp<LycantropyProgenitorWolfComponent>(uid) || _morphingEntities.Contains(uid))
            return;

        if (HasEquippedCrossProtection(uid))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-cross-protected"), uid, uid);
            return;
        }

        if (args.BlockedByCurse &&
            !HasTransformAura(uid) &&
            _rule.IsCurseBlockedForNormalTransforms())
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-curse-blocked"), uid, uid);
            return;
        }

        args.Handled = true;

        CancelCureTreatment(uid, "popup-lycantropy-cure-interrupted-morph");

        if (args.Sound != null)
            _audio.PlayGlobal(args.Sound, uid);

        var duration = args.TransformDuration;
        if (duration <= TimeSpan.Zero)
        {
            _polymorph.PolymorphEntity(uid, ProgenitorGiftWolfPolymorph);
            return;
        }

        var blockedByCurse = args.BlockedByCurse;

        _morphingEntities.Add(uid);
        _stun.TryAddParalyzeDuration(uid, duration);
        _jitter.DoJitter(uid, duration, true);

        Timer.Spawn(duration, () =>
        {
            _morphingEntities.Remove(uid);

            if (TerminatingOrDeleted(uid) ||
                MetaData(uid).EntityPaused ||
                !_mobState.IsAlive(uid) ||
                HasComp<LycantropyProgenitorWolfComponent>(uid) ||
                HasEquippedCrossProtection(uid))
            {
                return;
            }

            if (blockedByCurse &&
                !HasComp<LycantropyCrimsonTreeAuraComponent>(uid) &&
                !IsNearLivingProgenitor(uid) &&
                _rule.IsCurseBlockedForNormalTransforms())
            {
                _popup.PopupEntity(Loc.GetString("popup-lycantropy-curse-blocked"), uid, uid);
                return;
            }

            _polymorph.PolymorphEntity(uid, ProgenitorGiftWolfPolymorph);
        });
    }

    public void BroadcastRoarAcrossSectors(EntityUid roarer, TimeSpan trackDuration, Color arrowColor, string trackId)
    {
        var roarerXform = Transform(roarer);
        var sectorName = _sectors.GetLocalizedSectorName(roarer);
        var message = Loc.GetString("chat-lycantropy-roar-other-sector", ("sector", sectorName));
        var wrappedMessage = $"[color={arrowColor.ToHex()}]{FormattedMessage.EscapeText(message)}[/color]";

        var playerQuery = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (playerQuery.MoveNext(out var uid, out var actor, out var xform))
        {
            if (uid == roarer || TerminatingOrDeleted(uid))
                continue;

            if (xform.MapID == roarerXform.MapID && xform.GridUid == roarerXform.GridUid)
            {
                _targetTracker.StartTrackingEntity(uid, roarer, trackDuration, arrowColor, trackId, crossSector: false);
            }
            else
            {
                _chatManager.ChatMessageToOne(
                    ChatChannel.Local,
                    message,
                    wrappedMessage,
                    roarer,
                    false,
                    actor.PlayerSession.Channel,
                    arrowColor);
            }
        }
    }

    private void OnWerewolfPolymorph(EntityUid uid, LycantropyComponent comp, PolymorphWerewolfActionEvent args)
    {
        if (args.Handled ||
            TerminatingOrDeleted(uid) ||
            MetaData(uid).EntityPaused ||
            !_mobState.IsAlive(uid))
        {
            return;
        }

        args.Handled = true;

        if (HasEquippedCrossProtection(uid))
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-cross-protected"), uid, uid);
            return;
        }

        if (!HasTransformAura(uid) && _rule.IsCurseBlockedForNormalTransforms())
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-curse-blocked"), uid, uid);
            return;
        }

        CancelCureTreatment(uid, "popup-lycantropy-cure-interrupted-morph");

        Morph(uid, comp);
    }

    public void OnNightStarted()
    {
        if (_rule.IsCurseBlockedForNormalTransforms())
            return;

        var ents = EntityManager.AllEntities<LycantropyComponent>();
        _random.Shuffle(ents);

        var totalCount = ents.Length;
        var count = GetWerewolfTransformCount(totalCount);
        for (var i = 0; i < totalCount; i++)
        {
            var entity = ents[i];

            if (TerminatingOrDeleted(entity.Owner) ||
                MetaData(entity.Owner).EntityPaused ||
                !_mobState.IsAlive(entity.Owner) ||
                _morphingEntities.Contains(entity.Owner))
            {
                continue;
            }

            if (IsProtectedByCureTreatment(entity.Owner) || HasEquippedCrossProtection(entity.Owner))
                continue;

            if (i >= count && entity.Comp.NightsSpent < 2)
            {
                entity.Comp.NightsSpent++;
                continue;
            }

            entity.Comp.NightsSpent = 0;
            Morph(entity.Owner, entity.Comp);
        }
    }

    public void OnNightEnded()
    {
        var ents = EntityManager.AllEntities<WerewolfComponent>();
        foreach (var item in ents)
        {
            if (TerminatingOrDeleted(item.Owner) ||
                MetaData(item.Owner).EntityPaused ||
                !_mobState.IsAlive(item.Owner))
            {
                continue;
            }

            if (HasTransformAura(item.Owner))
                continue;

            item.Comp.RevertTime = _timing.CurTime + TimeSpan.FromSeconds(30);
            item.Comp.NextRevertPopup = _timing.CurTime;
            _jitter.DoJitter(item.Owner, TimeSpan.FromSeconds(30), true);
        }
    }

    public bool HasEquippedCrossProtection(EntityUid uid)
        => HasEquippedProtection<LycantropyCrossProtectionComponent>(uid);

    public bool HasEquippedInfectionProtection(EntityUid uid)
        => HasEquippedProtection<LycantropyInfectionProtectionComponent>(uid);

    private bool HasEquippedProtection<TComp>(EntityUid uid) where TComp : IComponent
    {
        var enumerator = _inventory.GetSlotEnumerator(uid);
        while (enumerator.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is { } item && HasComp<TComp>(item))
                return true;
        }

        return false;
    }

    public void Morph(EntityUid uid, LycantropyComponent comp)
    {
        if (HasEquippedCrossProtection(uid))
            return;

        if (!_morphingEntities.Add(uid))
            return;

        var abilities = comp.Abilities;
        var requiresAura = !_rule.IsNight && HasTransformAura(uid);

        _audio.PlayGlobal(new SoundCollectionSpecifier("WerewolfTransform"), uid);
        _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(3));
        _jitter.DoJitter(uid, TimeSpan.FromSeconds(3), true);

        Timer.Spawn(TimeSpan.FromSeconds(3), () =>
        {
            _morphingEntities.Remove(uid);

            if (TerminatingOrDeleted(uid) ||
                MetaData(uid).EntityPaused ||
                !_mobState.IsAlive(uid) ||
                HasEquippedCrossProtection(uid))
            {
                return;
            }

            if (requiresAura &&
                !_rule.IsNight &&
                !HasComp<LycantropyCrimsonTreeAuraComponent>(uid) &&
                !IsNearLivingProgenitor(uid))
            {
                return;
            }

            CancelCureTreatment(uid, "popup-lycantropy-cure-interrupted-morph");

            var targetForm = comp.SelectedForm;
            if (targetForm == null)
            {
                if (comp.AllowedPolymorphs.Count == 0)
                    return;

                targetForm = comp.AllowedPolymorphs.Values.First();
            }

            var mob = _polymorph.PolymorphEntity(uid, targetForm.Value);

            if (!mob.HasValue)
                return;

            WerewolfComponent? werewolfComp = null;
            foreach (var item in abilities)
            {
                var proto = _proto.Index(item);

                if (proto.Event != null)
                    RaiseLocalEvent(mob.Value, proto.Event);

                foreach (var action in proto.WerewolfActions)
                {
                    EntityUid? ent = null;
                    _actions.AddAction(mob.Value, ref ent, action);
                    if (!ent.HasValue || !TryComp<WerewolfComponent>(mob, out var werewolf))
                        continue;

                    werewolf.Actions[action] = ent.Value;
                    werewolfComp = werewolf;
                }
            }

            if (werewolfComp != null)
                Dirty(mob.Value, werewolfComp);
        });
    }

    private float GetWerewolfTransformCount(int count)
    {
        if (MedievalLycantropyRuleSystem.IsBloodMoon)
            return count;

        if (count <= 2 && count > 0)
            return Math.Clamp(count - 1, 1, 2);

        return count / 2;
    }

    public void HealTotalDamage(EntityUid uid, FixedPoint2 healAmount, DamageableComponent? damageable = null)
    {
        if (healAmount <= FixedPoint2.Zero || !Resolve(uid, ref damageable))
            return;

        var currentDamage = damageable.Damage;
        var totalCurrentDamage = currentDamage.GetTotal();

        if (totalCurrentDamage <= FixedPoint2.Zero)
            return;

        var healSpec = new DamageSpecifier();

        if (healAmount >= totalCurrentDamage)
        {
            foreach (var (type, amount) in currentDamage.DamageDict)
            {
                if (amount > FixedPoint2.Zero)
                    healSpec.DamageDict.Add(type, -amount);
            }
        }
        else
        {
            var remainingHeal = healAmount;
            var remainingDamage = totalCurrentDamage;

            foreach (var (type, amount) in currentDamage.DamageDict)
            {
                if (amount <= FixedPoint2.Zero)
                    continue;

                var healForType = FixedPoint2.Min(amount, remainingHeal * amount / remainingDamage);

                if (healForType > FixedPoint2.Zero)
                {
                    healSpec.DamageDict.Add(type, -healForType);
                    remainingHeal -= healForType;
                    remainingDamage -= amount;
                }
            }
        }

        if (healSpec.DamageDict.Count > 0)
            _damage.TryChangeDamage(uid, healSpec);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;

        UpdateRegen();
        UpdateRoarBuffs(curTime);
        UpdateProgenitorAuraAlerts(curTime);
        UpdateWerewolves();
        UpdateInfected();
        UpdateBloom();
        UpdateCure(curTime);
        UpdateHostile(curTime);
    }

    private void UpdateProgenitorAuraAlerts(TimeSpan curTime)
    {
        if (curTime < _nextProgenitorAuraCheck)
            return;

        _nextProgenitorAuraCheck = curTime + ProgenitorAuraCheckInterval;

        if (Count<LycantropyProgenitorComponent>() == 0 && _inProgenitorAura.Count == 0)
            return;

        _livingProgenitorsCache.Clear();
        var progenitorQuery = EntityQueryEnumerator<LycantropyProgenitorComponent, TransformComponent>();
        while (progenitorQuery.MoveNext(out var progenitorUid, out var comp, out var xform))
        {
            if (TerminatingOrDeleted(progenitorUid) ||
                !_mobState.IsAlive(progenitorUid) ||
                comp.VoluntaryRoarBuffRadius <= 0f)
            {
                continue;
            }

            _livingProgenitorsCache.Add((
                xform.MapID,
                _transform.GetWorldPosition(xform),
                comp.VoluntaryRoarBuffRadius * comp.VoluntaryRoarBuffRadius));
        }

        _currentInProgenitorAura.Clear();

        if (_livingProgenitorsCache.Count > 0)
        {
            CollectEntitiesInProgenitorAura<LycantropyComponent>();
            CollectEntitiesInProgenitorAura<WerewolfComponent>();
            CollectEntitiesInProgenitorAura<LycantropyProgenitorWolfComponent>();
        }

        var auraChanged = false;

        foreach (var uid in _currentInProgenitorAura)
        {
            if (_inProgenitorAura.Add(uid))
            {
                EnsureComp<LycantropyProgenitorAuraComponent>(uid);
                _alerts.ShowAlert(uid, AlertProgenitorAura);
                auraChanged = true;
            }
        }

        _progenitorAuraToRemove.Clear();
        foreach (var uid in _inProgenitorAura)
        {
            if (!_currentInProgenitorAura.Contains(uid))
                _progenitorAuraToRemove.Add(uid);
        }

        foreach (var uid in _progenitorAuraToRemove)
        {
            _inProgenitorAura.Remove(uid);
            if (TerminatingOrDeleted(uid))
                continue;

            RemComp<LycantropyProgenitorAuraComponent>(uid);
            _alerts.ClearAlert(uid, AlertProgenitorAura);
            auraChanged = true;

            if (!MetaData(uid).EntityPaused)
                ScheduleAuraExitRevert(uid);
        }

        if (auraChanged)
            _rule.UpdateAllAlerts();
    }

    public void ScheduleAuraExitRevert(EntityUid uid, WerewolfComponent? comp = null)
    {
        if (TerminatingOrDeleted(uid) ||
            MetaData(uid).EntityPaused ||
            _rule.IsNight ||
            _mobState.IsDead(uid) ||
            HasTransformAura(uid) ||
            !Resolve(uid, ref comp))
        {
            return;
        }

        var delay = comp.AuraExitRevertDelay;
        var revertAt = _timing.CurTime + delay;

        if (comp.RevertTime.HasValue && comp.RevertTime <= revertAt)
            return;

        comp.RevertTime = revertAt;
        comp.NextRevertPopup = _timing.CurTime;
        _jitter.DoJitter(uid, delay, true);
    }

    private void CollectEntitiesInProgenitorAura<TComp>() where TComp : IComponent
    {
        var query = EntityQueryEnumerator<TComp, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (TerminatingOrDeleted(uid) ||
                MetaData(uid).EntityPaused ||
                !_mobState.IsAlive(uid) ||
                HasComp<LycantropyProgenitorComponent>(uid))
            {
                continue;
            }

            if (IsInLivingProgenitorAura(xform))
                _currentInProgenitorAura.Add(uid);
        }
    }

    private bool IsInLivingProgenitorAura(TransformComponent xform)
    {
        var pos = _transform.GetWorldPosition(xform);

        foreach (var progenitor in _livingProgenitorsCache)
        {
            if (xform.MapID != progenitor.MapId)
                continue;

            if (Vector2.DistanceSquared(pos, progenitor.Pos) <= progenitor.RadiusSq)
                return true;
        }

        return false;
    }

    private void UpdateRoarBuffs(TimeSpan curTime)
    {
        _roarSpeedToRemove.Clear();
        var speedQuery = EntityQueryEnumerator<LycantropyRoarSpeedBuffComponent>();
        while (speedQuery.MoveNext(out var uid, out var comp))
        {
            if (curTime >= comp.EndTime || TerminatingOrDeleted(uid))
                _roarSpeedToRemove.Add(uid);
        }

        foreach (var uid in _roarSpeedToRemove)
        {
            RemComp<LycantropyRoarSpeedBuffComponent>(uid);
        }

        _roarRegenToRemove.Clear();
        var regenQuery = EntityQueryEnumerator<LycantropyRoarRegenBuffComponent>();
        while (regenQuery.MoveNext(out var uid, out var comp))
        {
            if (curTime >= comp.EndTime || TerminatingOrDeleted(uid))
            {
                _roarRegenToRemove.Add(uid);
                continue;
            }

            if (curTime >= comp.NextTick && _mobState.IsAlive(uid))
            {
                comp.NextTick = curTime + TimeSpan.FromSeconds(1);
                HealTotalDamage(uid, FixedPoint2.New(comp.HealPerSecond));
            }
        }

        foreach (var uid in _roarRegenToRemove)
        {
            RemComp<LycantropyRoarRegenBuffComponent>(uid);
        }
    }

    private void UpdateRegen()
    {
        var query = EntityQueryEnumerator<WerewolfRegenComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.NextUpdate > _timing.CurTime)
                continue;

            comp.NextUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
            HealTotalDamage(uid, _regenAmount);
        }
    }

    private void UpdateWerewolves()
    {
        var wolfQuery = EntityQueryEnumerator<WerewolfComponent>();
        while (wolfQuery.MoveNext(out var uid, out var comp))
        {
            _expiredCrittedKeys.Clear();
            foreach (var (target, expiresAt) in comp.Critted)
            {
                if (expiresAt <= _timing.CurTime)
                    _expiredCrittedKeys.Add(target);
            }

            foreach (var key in _expiredCrittedKeys)
            {
                comp.Critted.Remove(key);
            }

            if (HasTransformAura(uid))
            {
                comp.RevertTime = null;
                comp.NextRevertPopup = null;
                continue;
            }

            if (comp.RevertTime.HasValue && comp.RevertTime <= _timing.CurTime)
            {
                comp.RevertTime = null;
                comp.NextRevertPopup = null;
                var ent = _polymorph.Revert(uid);
                if (ent.HasValue && _mobState.IsAlive(ent.Value))
                    AddPoints(ent.Value, PointsPerNight);

                continue;
            }

            if (comp.NextRevertPopup.HasValue && comp.NextRevertPopup <= _timing.CurTime)
            {
                comp.NextRevertPopup = _timing.CurTime + TimeSpan.FromSeconds(10);
                _popup.PopupEntity(Loc.GetString("popup-werewolf-revert-soon"), uid, uid);
            }
        }
    }

    [AdminCommand(AdminFlags.Fun)]
    private void SetNightCommand(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1)
        {
            shell.WriteError("Missing argument: expected true or false.");
            return;
        }

        if (!bool.TryParse(args[0], out var night))
            return;

        if (night)
            OnNightStarted();
        else
            OnNightEnded();
    }

    private CompletionResult CommandCompletion(IConsoleShell shell, string[] args)
    {
        return CompletionResult.FromHintOptions(new List<string> { "true", "false" }, "night state");
    }
}
