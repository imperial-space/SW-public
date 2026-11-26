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
using Content.Server.Imperial.Medieval.Tracker;
using Content.Server.Jittering;
using Content.Server.Mind;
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
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IConsoleHost _console = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly MedievalLycantropyRuleSystem _rule = default!;

    private static readonly ProtoId<AlertPrototype> AlertRoarSpeed = "MedievalLycantropyRoarSpeed";
    private static readonly ProtoId<AlertPrototype> AlertRoarRegen = "MedievalLycantropyRoarRegen";
    private static readonly ProtoId<PolymorphPrototype> ProgenitorGiftWolfPolymorph = "LycantropyProgenitorWolf";

    private static readonly EntProtoId SelectWerewolfFormActionId = "SelectWerewolfFormAction";
    private static readonly EntProtoId LycantropyProgressMenuActionId = "LycantropyProgressMenuAction";

    private const int PointsPerNight = 0;
    private const int PointsPerInfect = 4;
    private const int PointsPerCrit = 1;
    private const float PointsRewardRadius = 15f;

    private readonly FixedPoint2 _regenAmount = 3f;
    private readonly HashSet<EntityUid> _roleJoinedLivingPlayers = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LycantropyComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<LycantropyComponent, PolymorphWerewolfActionEvent>(OnWerewolfPolymorph);

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundCleanup);

        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, ComponentStartup>(OnProgenitorWolfStartup);
        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, ComponentShutdown>(OnProgenitorWolfShutdown);
        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, RefreshMovementSpeedModifiersEvent>(OnProgenitorWolfSpeed);

        SubscribeLocalEvent<LycantropyRoarSpeedBuffComponent, ComponentShutdown>(OnRoarSpeedShutdown);
        SubscribeLocalEvent<LycantropyRoarSpeedBuffComponent, RefreshMovementSpeedModifiersEvent>(OnRoarSpeedRefresh);
        SubscribeLocalEvent<LycantropyRoarRegenBuffComponent, ComponentShutdown>(OnRoarRegenShutdown);

        SubscribeLocalEvent<LycantropyComponent, LycantropyWolfMorphActionEvent>(OnWolfMorphAction);
        SubscribeLocalEvent<LycantropyProgenitorWolfComponent, LycantropyWolfRevertActionEvent>(OnWolfRevertAction);

        InitializeAbilities();
        InitializeInfection();
        InitializeBloom();

        _console.RegisterCommand("setlycantropynight",
            Loc.GetString("cmd-weather-desc"),
            Loc.GetString("cmd-weather-help"),
            SetNightCommand,
            CommandCompletion);
    }

    private void OnRoundCleanup(RoundRestartCleanupEvent args)
    {
        _roleJoinedLivingPlayers.Clear();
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
        if (_actions.AddAction(uid, ref formEntity, SelectWerewolfFormActionId))
            comp.Actions.Add("Form", formEntity.Value);

        EntityUid? shopEntity = null;
        if (_actions.AddAction(uid, ref shopEntity, LycantropyProgressMenuActionId))
            comp.Actions.Add("Menu", shopEntity.Value);
    }

    public void RaiseInfectionProgressEvent(EntityUid infectedEntity)
    {
        _roleJoinedLivingPlayers.RemoveWhere(ent => TerminatingOrDeleted(ent) || _mobState.IsDead(ent));

        var infectedCount = 0;
        var uninfectedCount = 0;

        foreach (var candidate in _roleJoinedLivingPlayers)
        {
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

        if (infectedCount == 0 && HasComp<LycantropyComponent>(infectedEntity))
            infectedCount = 1;

        var total = Math.Max(1, infectedCount + uninfectedCount);
        var ratio = (float) infectedCount / total;

        var ev = new LycantropyInfectionProgressEvent(
            infectedEntity,
            infectedCount,
            uninfectedCount,
            total,
            ratio);
        RaiseLocalEvent(ref ev);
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

        var humanQuery = EntityQueryEnumerator<LycantropyComponent, TransformComponent>();
        while (humanQuery.MoveNext(out var uid, out _, out var xform))
        {
            if (uid == caster || TerminatingOrDeleted(uid) || !_mobState.IsAlive(uid))
                continue;

            if (xform.GridUid != casterXform.GridUid || xform.MapID != casterXform.MapID)
                continue;

            if (Vector2.DistanceSquared(casterPos, _transform.GetWorldPosition(xform)) > radiusSq)
                continue;

            ApplySpeedBuff(uid, speedMultiplier, now + speedDuration);
            ApplyRegenBuff(uid, healPerSecond, now + regenDuration);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent, TransformComponent>();
        while (wolfQuery.MoveNext(out var uid, out _, out var xform))
        {
            if (uid == caster || TerminatingOrDeleted(uid) || !_mobState.IsAlive(uid))
                continue;

            if (xform.GridUid != casterXform.GridUid || xform.MapID != casterXform.MapID)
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

    private void OnProgenitorWolfStartup(Entity<LycantropyProgenitorWolfComponent> ent, ref ComponentStartup args)
    {
        _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);
        _actions.AddAction(ent.Owner, ent.Comp.RevertAction);
    }

    private void OnProgenitorWolfShutdown(Entity<LycantropyProgenitorWolfComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent.Owner))
            _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnProgenitorWolfSpeed(Entity<LycantropyProgenitorWolfComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedMultiplier);
    }

    private void OnWolfMorphAction(EntityUid uid, LycantropyComponent comp, LycantropyWolfMorphActionEvent args)
    {
        if (args.Handled)
            return;

        if (TerminatingOrDeleted(uid) || !_mobState.IsAlive(uid))
            return;

        if (HasComp<LycantropyProgenitorWolfComponent>(uid))
            return;

        if (args.BlockedByCurse &&
            !HasComp<LycantropyCrimsonTreeAuraComponent>(uid) &&
            _rule.IsCurseBlockedForNormalTransforms())
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-curse-blocked"), uid, uid);
            return;
        }

        args.Handled = true;

        if (args.Sound != null)
            _audio.PlayGlobal(args.Sound, uid);

        var duration = args.TransformDuration;
        if (duration <= TimeSpan.Zero)
        {
            _polymorph.PolymorphEntity(uid, ProgenitorGiftWolfPolymorph);
            return;
        }

        var blockedByCurse = args.BlockedByCurse;

        _stun.TryAddParalyzeDuration(uid, duration);
        _jitter.DoJitter(uid, duration, true);

        Timer.Spawn(duration, () =>
        {
            if (TerminatingOrDeleted(uid) || MetaData(uid).EntityPaused || !_mobState.IsAlive(uid))
                return;

            if (HasComp<LycantropyProgenitorWolfComponent>(uid))
                return;

            if (blockedByCurse &&
                !HasComp<LycantropyCrimsonTreeAuraComponent>(uid) &&
                _rule.IsCurseBlockedForNormalTransforms())
            {
                _popup.PopupEntity(Loc.GetString("popup-lycantropy-curse-blocked"), uid, uid);
                return;
            }

            _polymorph.PolymorphEntity(uid, ProgenitorGiftWolfPolymorph);
        });
    }

    private void OnWolfRevertAction(EntityUid uid, LycantropyProgenitorWolfComponent comp, LycantropyWolfRevertActionEvent args)
    {
        if (args.Handled)
            return;

        if (!_mobState.IsAlive(uid))
            return;

        args.Handled = true;
        _polymorph.Revert(uid);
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
        if (!HasComp<LycantropyCrimsonTreeAuraComponent>(uid) && _rule.IsCurseBlockedForNormalTransforms())
        {
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-curse-blocked"), uid, uid);
            return;
        }

        Morph(uid, comp);
    }

    public void OnNightStarted()
    {
        if (_rule.IsCurseBlockedForNormalTransforms())
            return;

        var ents = EntityManager.AllEntities<LycantropyComponent>();
        _random.Shuffle(ents);

        var count = GetWerewolfTransformCount(ents.Count());
        for (var i = 0; i < ents.Count(); i++)
        {
            var entity = ents[i];

            if (i >= count && entity.Comp.NightsSpent < 2)
            {
                entity.Comp.NightsSpent++;
                continue;
            }

            Morph(entity.Owner, entity.Comp);
        }
    }

    public void OnNightEnded()
    {
        var ents = EntityManager.AllEntities<WerewolfComponent>();
        foreach (var item in ents)
        {
            if (HasComp<LycantropyCrimsonTreeAuraComponent>(item.Owner))
                continue;

            item.Comp.RevertTime = _timing.CurTime + TimeSpan.FromSeconds(30);
            item.Comp.NextRevertPopup = _timing.CurTime;
            _jitter.DoJitter(item.Owner, TimeSpan.FromSeconds(30), true);
        }
    }

    public void Morph(EntityUid uid, LycantropyComponent comp)
    {
        var abilities = comp.Abilities;
        var requiresTreeAura = !_rule.IsNight && HasComp<LycantropyCrimsonTreeAuraComponent>(uid);

        _audio.PlayGlobal(new SoundCollectionSpecifier("WerewolfTransform"), uid);
        _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(3));
        _jitter.DoJitter(uid, TimeSpan.FromSeconds(3), true);

        Timer.Spawn(TimeSpan.FromSeconds(3), () =>
        {
            if (TerminatingOrDeleted(uid) || !_mobState.IsAlive(uid))
                return;

            if (requiresTreeAura && !_rule.IsNight && !HasComp<LycantropyCrimsonTreeAuraComponent>(uid))
                return;

            var mob = _polymorph.PolymorphEntity(uid, comp.SelectedForm ?? comp.AllowedPolymorphs.First().Value);

            if (!mob.HasValue)
                return;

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

                    werewolf.Actions.Add(action, ent.Value);
                }
            }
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
        UpdateWerewolves();
        UpdateInfected();
        UpdateBloom();
    }

    private void UpdateRoarBuffs(TimeSpan curTime)
    {
        var speedQuery = EntityQueryEnumerator<LycantropyRoarSpeedBuffComponent>();
        var toRemoveSpeed = new List<EntityUid>();
        while (speedQuery.MoveNext(out var uid, out var comp))
        {
            if (curTime >= comp.EndTime || TerminatingOrDeleted(uid))
                toRemoveSpeed.Add(uid);
        }

        foreach (var uid in toRemoveSpeed)
        {
            RemComp<LycantropyRoarSpeedBuffComponent>(uid);
        }

        var regenQuery = EntityQueryEnumerator<LycantropyRoarRegenBuffComponent>();
        var toRemoveRegen = new List<EntityUid>();
        while (regenQuery.MoveNext(out var uid, out var comp))
        {
            if (curTime >= comp.EndTime || TerminatingOrDeleted(uid))
            {
                toRemoveRegen.Add(uid);
                continue;
            }

            if (curTime >= comp.NextTick && _mobState.IsAlive(uid))
            {
                comp.NextTick = curTime + TimeSpan.FromSeconds(1);
                HealTotalDamage(uid, FixedPoint2.New(comp.HealPerSecond));
            }
        }

        foreach (var uid in toRemoveRegen)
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
            foreach (var item in new Dictionary<EntityUid, TimeSpan>(comp.Critted))
            {
                if (item.Value <= _timing.CurTime)
                    comp.Critted.Remove(item.Key);
            }

            if (HasComp<LycantropyCrimsonTreeAuraComponent>(uid))
            {
                comp.RevertTime = null;
                comp.NextRevertPopup = null;
                continue;
            }

            if (comp.RevertTime.HasValue && comp.RevertTime <= _timing.CurTime)
            {
                comp.RevertTime = null;
                var ent = _polymorph.Revert(uid);
                if (TryComp<LycantropyComponent>(ent, out var lycantropy) && _mobState.IsAlive(ent.Value))
                {
                    lycantropy.Points += PointsPerNight;
                    Dirty(ent.Value, lycantropy);
                }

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
            shell.WriteError(Loc.GetString("cmd-weather-error-no-arguments"));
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
        return CompletionResult.FromHintOptions(new List<string> { "true", "false" }, Loc.GetString("night state"));
    }
}
