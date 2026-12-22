using System;
using System.Collections.Generic;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Server.Polymorph.Components;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Mobs;
using Content.Shared.Rejuvenate;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed partial class LycantropySystem
{
    private void InitializeInfection()
    {
        SubscribeLocalEvent<LycantropyInfectedComponent, MobStateChangedEvent>(OnInfectedMobStateChanged);
        SubscribeLocalEvent<WerewolfComponent, ToggleLycantropyInfectActionEvent>(OnWerewolfInfect);
        SubscribeLocalEvent<WerewolfComponent, MeleeHitEvent>(OnWerewolfHit);
        SubscribeLocalEvent<WerewolfComponent, MeleeDamageDealtEvent>(OnWerewolfDamageDealt);

        SubscribeLocalEvent<LycantropyProgenitorComponent, ToggleLycantropyInfectActionEvent>(OnProgenitorInfect);
        SubscribeLocalEvent<LycantropyProgenitorComponent, MeleeHitEvent>(OnProgenitorHit);
    }

    private void OnWerewolfInfect(EntityUid uid, WerewolfComponent comp, ToggleLycantropyInfectActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        _audio.PlayGlobal(args.Sound, uid);
        comp.InfectOn = !comp.InfectOn;
        _actions.SetToggled(comp.InfectAction, comp.InfectOn);
    }

    private void OnProgenitorInfect(EntityUid uid, LycantropyProgenitorComponent comp, ToggleLycantropyInfectActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        _audio.PlayGlobal(args.Sound, uid);
        comp.InfectOn = !comp.InfectOn;
        comp.InfectAction = args.Action.Owner;
        _actions.SetToggled(comp.InfectAction, comp.InfectOn);
    }

    private void OnWerewolfHit(EntityUid uid, WerewolfComponent comp, MeleeHitEvent args)
    {
        if (!comp.InfectOn)
            return;

        InfectCriticalHitEntities(uid, args.HitEntities);
    }

    private void OnProgenitorHit(EntityUid uid, LycantropyProgenitorComponent comp, MeleeHitEvent args)
    {
        if (!comp.InfectOn)
            return;

        InfectCriticalHitEntities(uid, args.HitEntities);
    }

    private void InfectCriticalHitEntities(EntityUid attacker, IReadOnlyList<EntityUid> hitEntities)
    {
        foreach (var item in hitEntities)
        {
            if (!HasComp<HumanoidAppearanceComponent>(item) || !_mobState.IsCritical(item))
                continue;

            if (HasComp<LycantropyComponent>(item) ||
                HasComp<WerewolfComponent>(item) ||
                HasComp<LycantropyProgenitorComponent>(item) ||
                HasComp<LycantropyProgenitorWolfComponent>(item))
            {
                continue;
            }

            if (!HasComp<LycantropyInfectedComponent>(item))
                RaiseLocalEvent(new LycantropyInfectionAttemptEvent(attacker, item));

            if (HasEquippedInfectionProtection(item))
            {
                _popup.PopupEntity(Loc.GetString("popup-lycantropy-infection-blocked-medallion"), item, attacker);
                continue;
            }

            _blood.TryModifyBleedAmount(item, -10);
            _jitter.DoJitter(item, TimeSpan.FromSeconds(3), true);

            RemComp<LycantropyRevealSightComponent>(item);
            EnsureComp<LycantropyComponent>(item);

            var infect = EnsureComp<LycantropyInfectedComponent>(item);
            infect.NextUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        }
    }

    private void OnWerewolfDamageDealt(EntityUid uid, WerewolfComponent comp, MeleeDamageDealtEvent args)
    {
        if (!_mobState.IsCritical(args.Target) || comp.Critted.ContainsKey(args.Target))
            return;

        comp.Critted.Add(args.Target, _timing.CurTime + TimeSpan.FromSeconds(60));
        AddPoints(uid, PointsPerCrit);
    }

    private void OnInfectedMobStateChanged(EntityUid uid, LycantropyInfectedComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Alive)
        {
            var xform = Transform(uid);
            var nearbyEntities = _lookup.GetEntitiesInRange(xform.Coordinates, PointsRewardRadius);
            var rewarded = new HashSet<EntityUid>();

            foreach (var entity in nearbyEntities)
            {
                if (entity == uid)
                    continue;

                EntityUid? parentKey = null;
                if (HasComp<LycantropyComponent>(entity))
                {
                    parentKey = entity;
                }
                else if (TryComp<PolymorphedEntityComponent>(entity, out var polymorphed) &&
                         polymorphed.Parent is { } parent &&
                         HasComp<LycantropyComponent>(parent))
                {
                    parentKey = parent;
                }

                if (parentKey == null || parentKey == uid || !rewarded.Add(parentKey.Value))
                    continue;

                AddPoints(entity, PointsPerInfect);
            }

            if (_mind.TryGetMind(uid, out var mindId, out _) && !_role.MindHasRole<LycantropyBriefingRoleComponent>(mindId))
                _role.MindAddRole(mindId, "MindRoleWerewolf");

            RemComp(uid, comp);

            if (MedievalLycantropyRuleSystem.IsBloodMoon &&
                !IsProtectedFromBloodMoonByCure(uid) &&
                !HasEquippedCrossProtection(uid))
            {
                RaiseLocalEvent(uid, new RejuvenateEvent());
                Morph(uid, EnsureComp<LycantropyComponent>(uid));
            }
        }
        else if (args.NewMobState == MobState.Dead)
        {
            RemComp(uid, comp);
            RemComp<LycantropyComponent>(uid);
        }
    }

    private void UpdateInfected()
    {
        var curTime = _timing.CurTime;
        var infectedQuery = EntityQueryEnumerator<LycantropyInfectedComponent>();
        while (infectedQuery.MoveNext(out var uid, out var comp))
        {
            if (curTime < comp.NextUpdate)
                continue;

            comp.NextUpdate = curTime + TimeSpan.FromSeconds(1);
            HealTotalDamage(uid, _regenAmount);
            _blood.TryModifyBleedAmount(uid, -1);
        }
    }
}
