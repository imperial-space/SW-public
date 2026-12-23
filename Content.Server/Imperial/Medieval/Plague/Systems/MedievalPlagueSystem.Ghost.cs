using System.Linq;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Plague;
using Content.Shared.Imperial.Medieval.Sleep;
using Content.Shared.Mobs.Components;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    private void InitializeGhost()
    {
        SubscribeLocalEvent<MedievalPlagueGhostComponent, ComponentInit>(OnGhostInit);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueInitialInfectionActionEvent>(OnInitialInfectionAction);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueForcedVomitActionEvent>(OnTargetAbility);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueAsthmaticActionEvent>(OnTargetAbility);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueDizzinessActionEvent>(OnTargetAbility);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueSleepyActionEvent>(OnTargetAbility);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueInjuryActionEvent>(OnTargetAbility);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueCataractActionEvent>(OnTargetAbility);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlaguePolymorphMouseActionEvent>(OnMousuePolymorphAction);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueTeleportInfectedActionEvent>(OnTeleportInfectedAction);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueTeleportNotInfectedActionEvent>(OnTeleportNotInfectedAction);
        SubscribeLocalEvent<MedievalPlagueGhostComponent, PlagueSpawnEntityActionEvent>(OnSpawnEntityAction);
    }
    private void OnGhostInit(EntityUid uid, MedievalPlagueGhostComponent comp, ComponentInit args)
    {
        _actions.AddAction(uid, "OpenPlagueMenuAction");
        if (!comp.InitialInfectionUsed)
            _actions.AddAction(uid, ref comp.InitialInfectionAction, comp.InitialInfectionActionPrototype);

        _alerts.ShowAlert(uid, comp.AlertId);

        foreach (var item in GetState().Symptoms.Where(x => x.Value.Unlocked))
        {
            AddPrototypeActions(uid, item.Key);
        }
    }

    private void OnInitialInfectionAction(EntityUid uid, MedievalPlagueGhostComponent comp, PlagueInitialInfectionActionEvent args)
    {
        if (args.Handled || comp.InitialInfectionUsed)
            return;

        var targets = new List<EntityUid>();
        var query = EntityQueryEnumerator<MedievalCanBeInfectedComponent, MobStateComponent>();
        while (query.MoveNext(out var target, out _, out var mobState))
        {
            if (_mobState.IsDead(target, mobState) ||
                HasComp<MedievalPlagueInfectedComponent>(target))
                continue;

            targets.Add(target);
        }

        var count = Math.Min(comp.InitialInfectionTargetCount, targets.Count);
        if (count <= 0)
        {
            _popup.PopupEntity(Loc.GetString("medieval-plague-initial-infection-no-targets"), uid, uid);
            return;
        }

        args.Handled = true;
        comp.InitialInfectionUsed = true;
        _actions.RemoveAction(uid, comp.InitialInfectionAction);
        comp.InitialInfectionAction = null;

        for (var i = 0; i < count; i++)
            Infect(_random.PickAndTake(targets));

        _popup.PopupEntity(Loc.GetString("medieval-plague-initial-infection-complete", ("count", count)), uid, uid);
    }

    private void OnMousuePolymorphAction(EntityUid uid, MedievalPlagueGhostComponent comp, PlaguePolymorphMouseActionEvent args)
    {
        if (args.Handled)
            return;

        var xform = Transform(uid);

        if (_lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(xform.Coordinates, 8f).Any())
        {
            _popup.PopupEntity(Loc.GetString("medieval-plague-mouse-polymorph-nearby-popup"), uid, uid);
            return;
        }

        if (!TryUseUtility(uid, args.Cost))
            return;

        args.Handled = true;

        if (IsSymptomUnlocked("MorphRatsAction"))
        {
            for (var i = 0; i < 2; i++)
                Spawn("MedievalMobPlagueMouse", xform.Coordinates);
        }

        _polymorph.PolymorphEntity(uid, "MedievalPlagueMousePolymorph");
    }

    private void OnTeleportInfectedAction(EntityUid uid, MedievalPlagueGhostComponent comp, PlagueTeleportInfectedActionEvent args)
    {
        if (args.Handled)
            return;

        var targets = EntityManager.AllEntities<MedievalPlagueInfectedComponent>().Where(x => _mobState.IsAlive(x.Owner));
        if (!targets.Any())
        {
            _popup.PopupEntity(Loc.GetString("medieval-plague-teleport-infected-none-popup"), uid, uid);
            return;
        }

        args.Handled = true;

        _audio.PlayGlobal(new SoundPathSpecifier("/Audio/Imperial/Medieval/Plague/teleport.ogg"), Filter.Empty().FromEntities(uid), false);
        _transform.SetCoordinates(uid, Transform(_random.Pick(targets.ToList())).Coordinates);
    }

    private void OnTeleportNotInfectedAction(EntityUid uid, MedievalPlagueGhostComponent comp, PlagueTeleportNotInfectedActionEvent args)
    {
        if (args.Handled)
            return;

        var targets = EntityManager.AllEntities<MedievalCanBeInfectedComponent>().Where(x => !HasComp<MedievalPlagueInfectedComponent>(x.Owner) && _mobState.IsAlive(x.Owner));
        if (!targets.Any())
        {
            _popup.PopupEntity(Loc.GetString("medieval-plague-teleport-not-infected-none-popup"), uid, uid);
            return;
        }

        args.Handled = true;

        _audio.PlayGlobal(new SoundPathSpecifier("/Audio/Imperial/Medieval/Plague/teleport.ogg"), Filter.Empty().FromEntities(uid), false);
        _transform.SetCoordinates(uid, Transform(_random.Pick(targets.ToList())).Coordinates);
    }

    private void OnSpawnEntityAction(EntityUid uid, MedievalPlagueGhostComponent comp, PlagueSpawnEntityActionEvent args)
    {
        if (args.Handled)
            return;

        if (!TryUseUtility(uid, args.Cost))
            return;

        args.Handled = true;
        Spawn(args.Prototype, args.Target);
    }


    private bool TryUseUtility(EntityUid uid, int cost)
    {
        if (TryChangePoints(uid, -cost)) return true;
        _popup.PopupEntity(Loc.GetString("medieval-plague-not-enough-points-popup"), uid, uid);
        return false;
    }

    private bool IsSymptomUnlocked(string id)
        => GetState().Symptoms.TryGetValue(id, out var symptom) && symptom.Unlocked;

    private void OnTargetAbility(EntityUid uid, MedievalPlagueGhostComponent comp, BasePlagueActionEvent args)
    {
        if (args.Handled) return;
        if (!_proto.TryIndex(args.Symptom, out var proto) || !IsSymptomUnlocked(proto.ID) || !proto.Available ||
            !TryComp<MedievalPlagueInfectedComponent>(args.Target, out var infected) ||
            !TryComp<MedievalPlaguePatientComponent>(args.Target, out var patient) || !IsEligible(infected, proto) ||
            !CanApplyAbility(args.Target, patient, proto.ID) || patient.PendingAbilities.Count > 0)
        {
            _popup.PopupEntity(Loc.GetString("medieval-plague-ability-unavailable"), args.Target, uid);
            return;
        }
        if (comp.Points < args.Cost)
        {
            _popup.PopupEntity(Loc.GetString("medieval-plague-not-enough-points-popup"), uid, uid);
            return;
        }
        patient.PendingAbilities.Add(new MedievalPlaguePendingAbility
        {
            User = uid,
            Action = args.Action.Owner,
            Cost = args.Cost,
            Symptom = args.Symptom,
            StartsAt = patient.Elapsed + proto.WarningDuration,
        });
        _popup.PopupEntity(Loc.GetString("medieval-plague-symptom-warning", ("symptom", Loc.GetString(proto.Name))), args.Target, args.Target);
        args.Handled = true;
    }

    private bool CanApplyAbility(EntityUid target, MedievalPlaguePatientComponent patient, string id)
    {
        if (_mobState.IsDead(target)) return false;
        var state = GetState();
        return id switch
        {
            "VomitAction" => true,
            "AsthmaticAction" => CanRestrict(target, patient) && patient.Elapsed >= patient.NextBreathing &&
                CanUseBudget(patient.BreathingUses, patient, state.AsthmaActionDuration, state.BreathingBudget),
            "SleepyAction" => CanRestrict(target, patient) && patient.Elapsed >= patient.NextSleep && !HasComp<SleepingComponent>(target) &&
                !HasComp<ForcedSleepImmuneComponent>(target) && _status.CanAddStatusEffect(target, GetState().SleepEffect),
            "WoundAction" => CanRestrict(target, patient) && patient.Elapsed >= patient.NextInjury &&
                TryComp<BloodstreamComponent>(target, out var blood) && blood.BleedAmount < state.MaximumPlagueBleeding,
            "DizzinessAction" or "CataractAction" => CanRestrict(target, patient),
            _ => false,
        };
    }

    private void CancelPendingAbility(MedievalPlaguePendingAbility pending)
    {
        if (Exists(pending.Action)) _actions.RemoveCooldown(pending.Action);
    }

    private void UpdatePendingAbilities(EntityUid target, MedievalPlagueInfectedComponent infected, MedievalPlaguePatientComponent patient)
    {
        foreach (var pending in patient.PendingAbilities.ToArray())
        {
            if (patient.Elapsed < pending.StartsAt) continue;
            patient.PendingAbilities.Remove(pending);
            if (!_proto.TryIndex(pending.Symptom, out var proto) || !IsEligible(infected, proto) ||
                !CanApplyAbility(target, patient, proto.ID) || !TryComp<MedievalPlagueGhostComponent>(pending.User, out var ghost) ||
                ghost.Points < pending.Cost || !TryApplyAbility(target, infected, patient, proto.ID))
            {
                CancelPendingAbility(pending);
                continue;
            }
            TryChangePoints(pending.User, -pending.Cost, ghost);
        }
    }

    private bool TryApplyAbility(EntityUid target, MedievalPlagueInfectedComponent infected, MedievalPlaguePatientComponent patient, string id)
    {
        var state = GetState();
        switch (id)
        {
            case "VomitAction":
                var bloody = IsSymptomUnlocked("BloodVomit") && IsEligible(infected, _proto.Index<MedievalPlagueSymptomPrototype>("BloodVomit"));
                return PlagueVomit(target, patient, bloody, id);
            case "AsthmaticAction":
                return TryStartBreathingBlock(target, patient, state.AsthmaActionDuration, id);
            case "DizzinessAction":
                patient.TemporaryEffects.Add(new MedievalPlagueTemporaryEffect
                {
                    Source = id,
                    Speed = state.DizzinessSpeedModifier,
                    Vision = state.DizzinessVision,
                    EndsAt = patient.Elapsed + state.DizzinessDuration,
                });
                UpdateTemporaryEffects(target, patient);
                return true;
            case "SleepyAction":
                if (!_status.TryAddStatusEffectDuration(target, state.SleepEffect, state.SleepActionDuration)) return false;
                patient.SleepUntil = patient.Elapsed + state.SleepActionDuration;
                patient.NextSleep = patient.SleepUntil + state.SleepActionCooldown;
                return true;
            case "CataractAction":
                ApplyVision(target, patient, id, state.CataractVision, state.CataractDuration);
                return true;
            case "WoundAction":
                if (!AddPlagueBleeding(target, state.MaximumPlagueBleeding)) return false;
                patient.NextInjury = patient.Elapsed + state.InjuryActionCooldown;
                return true;
            default:
                return false;
        }
    }
}
