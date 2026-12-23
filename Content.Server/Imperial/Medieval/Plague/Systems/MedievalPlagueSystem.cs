using System.Linq;
using Content.Server.Actions;
using Content.Server.Body.Systems;
using Content.Server.Chat.Managers;
using Content.Server.DoAfter;
using Content.Server.Fluids.EntitySystems;
using Content.Server.GameTicking.Events;
using Content.Server.Imperial.Medieval.Immunity;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Shared.Alert;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Plague;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.StatusEffectNew;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem : SharedMedievalPlagueSystem
{
    [Dependency]
    private readonly IRobustRandom _random = default!;
    [Dependency]
    private readonly IPrototypeManager _proto = default!;
    [Dependency]
    private readonly ActionsSystem _actions = default!;
    [Dependency]
    private readonly PopupSystem _popup = default!;
    [Dependency]
    private readonly IPlayerManager _player = default!;
    [Dependency]
    private readonly IGameTiming _timing = default!;
    [Dependency]
    private readonly MedievalImmunitySystem _immunity = default!;
    [Dependency]
    private readonly PuddleSystem _puddle = default!;
    [Dependency]
    private readonly DamageableSystem _damageable = default!;
    [Dependency]
    private readonly EntityLookupSystem _lookup = default!;
    [Dependency]
    private readonly TransformSystem _transform = default!;
    [Dependency]
    private readonly MobStateSystem _mobState = default!;
    [Dependency]
    private readonly BloodstreamSystem _blood = default!;
    [Dependency]
    private readonly AlertsSystem _alerts = default!;
    [Dependency]
    private readonly StatusEffectsSystem _status = default!;
    [Dependency]
    private readonly PolymorphSystem _polymorph = default!;
    [Dependency]
    private readonly AudioSystem _audio = default!;
    [Dependency]
    private readonly IChatManager _chat = default!;
    [Dependency]
    private readonly DoAfterSystem _doAfter = default!;
    [Dependency]
    private readonly AppearanceSystem _appearance = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundStartingEvent>(OnRoundStarting);
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, ComponentInit>(OnInfectedInit);
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, ComponentShutdown>(OnInfectedShutdown);
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, EntityUnpausedEvent>(OnInfectedUnpaused);
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, MobStateChangedEvent>(OnMobStateChanged);
        InitializeGhost();
        InitializeSpread();
        InitializeUi();
        InitializeSymptoms();
        InitializeSpeech();
    }

    private void OnRoundStarting(RoundStartingEvent args)
    {
        var query = EntityQueryEnumerator<MedievalPlagueStateComponent>();
        while (query.MoveNext(out var uid, out _)) QueueDel(uid);
        var state = GetState();
        state.NextPointsUpdate = _timing.CurTime + TimeSpan.FromSeconds(state.PointsUpdateInterval);
    }

    private MedievalPlagueStateComponent GetState()
    {
        var query = EntityQueryEnumerator<MedievalPlagueStateComponent>();
        while (query.MoveNext(out var uid, out var state))
        {
            if (!TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid)) return state;
        }
        var component = AddComp<MedievalPlagueStateComponent>(Spawn(null, MapCoordinates.Nullspace));
        component.NextPointsUpdate = _timing.CurTime + TimeSpan.FromSeconds(component.PointsUpdateInterval);
        return component;
    }

    private void OnInfectedInit(EntityUid uid, MedievalPlagueInfectedComponent comp, ComponentInit args)
    {
        comp.LastUpdate = _timing.CurTime;
        comp.NextUpdate = _timing.CurTime + GetState().UpdateInterval;
        EnsureComp<MedievalPlaguePatientComponent>(uid);
        var immunity = EnsureComp<MedievalImmunityComponent>(uid);
        _immunity.Refresh(uid, immunity);
    }

    private void OnInfectedUnpaused(Entity<MedievalPlagueInfectedComponent> ent, ref EntityUnpausedEvent args)
    {
        ent.Comp.LastUpdate += args.PausedTime;
        ent.Comp.NextUpdate += args.PausedTime;
        ent.Comp.NextCollideSpread += args.PausedTime;
        if (TryComp<VomitSicknessComponent>(ent, out var sickness))
        {
            sickness.StartTime += args.PausedTime;
            sickness.EndTime += args.PausedTime;
            Dirty(ent.Owner, sickness);
        }
    }

    private void OnMobStateChanged(EntityUid uid, MedievalPlagueInfectedComponent comp, MobStateChangedEvent args)
    {
        comp.LastUpdate = _timing.CurTime;
        if (args.NewMobState == MobState.Dead && TryComp<MedievalPlaguePatientComponent>(uid, out var patient))
            ClearPatientEffects(uid, patient);
    }

    private void OnInfectedShutdown(EntityUid uid, MedievalPlagueInfectedComponent comp, ComponentShutdown args)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient)) return;
        ClearPatientEffects(uid, patient);
        RemComp(uid, patient);
    }

    public bool TryInfect(EntityUid uid, float additionalMod = 1f)
    {
        if (!HasComp<MedievalCanBeInfectedComponent>(uid) || HasComp<MedievalPlagueInfectedComponent>(uid)) return false;
        var ev = new MedievalPlagueInfectionAttemptEvent();
        RaiseLocalEvent(uid, ref ev);
        if (!_random.Prob(Math.Clamp(ev.Probability * additionalMod, 0f, 1f))) return false;
        Infect(uid);
        return true;
    }

    public void Infect(EntityUid uid)
    {
        if (HasComp<MedievalPlagueInfectedComponent>(uid)) return;
        AddComp<MedievalPlagueInfectedComponent>(uid);
        if (!_mobState.IsDead(uid)) AddPoints();
        UpdateUi();
    }

    public void TryProgressInfection(EntityUid uid, float amount, MedievalPlagueInfectedComponent? comp = null)
    {
        if (!Resolve(uid, ref comp) || _mobState.IsDead(uid)) return;
        comp.Burden = Math.Clamp(comp.Burden + amount, 0f, comp.MaximumBurden);
        if (comp.Burden <= 0f)
        {
            RemComp(uid, comp);
            UpdateUi();
        }
    }

    private void DoPrototypeEffects(ProtoId<MedievalPlagueSymptomPrototype> protoId)
    {
        var proto = _proto.Index(protoId);
        GetState().UnlockedSymptoms[protoId] = proto;
        foreach (var target in EntityManager.AllEntities<MedievalPlagueInfectedComponent>())
        {
            if (TryComp<MedievalPlaguePatientComponent>(target, out var patient))
                ReconcileSymptoms(target, target.Comp, patient);
        }
        foreach (var ghost in EntityManager.AllEntities<MedievalPlagueGhostComponent>()) AddPrototypeActions(ghost, protoId);
        if (proto.BroadcastEvent != null) RaiseLocalEvent(proto.BroadcastEvent);
    }
    private void AddPrototypeActions(EntityUid uid, ProtoId<MedievalPlagueSymptomPrototype> protoId, MedievalPlagueGhostComponent? comp = null)
    {
        if (!Resolve(uid, ref comp))
            return;

        var proto = _proto.Index(protoId);
        if (proto.Actions.Count() <= 0)
            return;

        foreach (var act in proto.Actions)
        {
            var actionEnt = _actions.AddAction(uid, act);
            if (actionEnt.HasValue)
                comp.Actions.Add(actionEnt.Value);
        }
    }

    internal bool TryChangePoints(EntityUid uid, int points, MedievalPlagueGhostComponent? comp = null)
    {
        if (points == 0)
            return true;

        if (!Resolve(uid, ref comp))
            return false;

        var total = (long) comp.Points + points;
        if (total < 0 || total > int.MaxValue)
            return false;

        comp.Points = (int) total;
        Dirty(uid, comp);
        UpdateUi(uid);
        _alerts.ShowAlert(uid, comp.AlertId);

        return true;
    }

    private void AddPoints()
    {
        var ghosts = EntityManager.AllEntities<MedievalPlagueGhostComponent>();
        foreach (var item in ghosts)
        {
            item.Comp.Points++;
            Dirty(item);
            _alerts.ShowAlert(item.Owner, item.Comp.AlertId);
        }

        UpdateUi();
    }


    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateInfected();
        UpdateSymptomComponents();
        UpdatePoints();
    }

    private void UpdateInfected()
    {
        var state = GetState();
        var query = EntityQueryEnumerator<MedievalPlagueInfectedComponent, MedievalPlaguePatientComponent>();
        while (query.MoveNext(out var uid, out var comp, out var patient))
        {
            if (_timing.CurTime < comp.NextUpdate) continue;
            var elapsed = _timing.CurTime - comp.LastUpdate;
            comp.LastUpdate = _timing.CurTime;
            comp.NextUpdate = _timing.CurTime + state.UpdateInterval;
            if (_mobState.IsDead(uid)) continue;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            if (elapsed > state.MaximumUpdateStep) elapsed = state.MaximumUpdateStep;
            patient.Elapsed += elapsed;
            var activeElapsed = elapsed;
            if (comp.Incubation)
            {
                var incubating = comp.IncubationRemaining < elapsed ? comp.IncubationRemaining : elapsed;
                comp.IncubationRemaining -= incubating;
                activeElapsed -= incubating;
                if (comp.IncubationRemaining <= TimeSpan.Zero)
                {
                    comp.Incubation = false;
                    Dirty(uid, comp);
                }
            }
            if (!comp.Incubation) comp.ActiveDiseaseTime += activeElapsed;
            UpdateHungerDecay(uid, patient, elapsed);
            patient.EffectiveImmunity = EffectiveImmunity(uid, state);
            var naturalRate = Math.Clamp((state.PathogenPressure - patient.EffectiveImmunity) / state.ImmunityScale,
                -state.MaximumRecoveryRate, state.MaximumGrowthRate);
            patient.BurdenRate = naturalRate - GetTreatmentRate(patient, state, elapsed);
            patient.Treatments.RemoveAll(t => t.ExpiresAt <= patient.Elapsed);
            TryProgressInfection(uid, patient.BurdenRate * (float) elapsed.TotalMinutes, comp);
            if (comp.Deleted) continue;
            ReconcileSymptoms(uid, comp, patient);
            UpdateTemporaryEffects(uid, patient);
            UpdatePendingAbilities(uid, comp, patient);
            DoEffects(uid, patient);
        }
    }

    private float EffectiveImmunity(EntityUid uid, MedievalPlagueStateComponent state)
    {
        if (!TryComp<MedievalImmunityComponent>(uid, out var immunity)) return state.DefaultImmunity;
        _immunity.Refresh(uid, immunity);
        return Math.Max(0f, immunity.Immunity - (1f - state.CleanlinessEfficiency) * immunity.CleanlinessImmunity
            - (1f - state.RestEfficiency) * immunity.RestImmunity);
    }
    private void UpdatePoints()
    {
        var state = GetState();
        if (_timing.CurTime < state.NextPointsUpdate)
            return;
        state.NextPointsUpdate = _timing.CurTime + TimeSpan.FromSeconds(state.PointsUpdateInterval);

        var infected = EntityManager.AllEntities<MedievalPlagueInfectedComponent>();
        var points = 0;

        for (var i = 0; i < infected.Count(); i++)
        {
            var item = infected[i];
            if (_mobState.IsDead(item.Owner))
                continue;

            if (item.Comp.Incubation)
                points++;
            else
                points += 2;
        }

        points /= 8;
        var ghosts = EntityManager.AllEntities<MedievalPlagueGhostComponent>();
        foreach (var item in ghosts)
            TryChangePoints(item, points, item.Comp);
    }


    public override void TryProgressInfection(EntityUid uid, float amount, string? reagent, int? curePower, float quantity = 1f)
    {
        if (!TryComp<MedievalPlagueInfectedComponent>(uid, out var comp) ||
            !TryComp<MedievalPlaguePatientComponent>(uid, out var patient) || _mobState.IsDead(uid)) return;
        if (amount >= 0f || reagent == null)
        {
            TryProgressInfection(uid, amount, comp);
            return;
        }
        var state = GetState();
        if (!float.IsFinite(quantity) || quantity <= 0f || state.TreatmentReferenceDose <= 0f) return;
        var power = Math.Max(1, (int) ((curePower ?? 1) / state.LegacyCurePowerScale));
        var rate = Math.Min(state.MaximumTreatmentRate, state.TreatmentRates.GetValueOrDefault(power, state.MaximumTreatmentRate));
        var sinceUpdate = _timing.CurTime - comp.LastUpdate;
        if (sinceUpdate < TimeSpan.Zero) sinceUpdate = TimeSpan.Zero;
        if (sinceUpdate > state.MaximumUpdateStep) sinceUpdate = state.MaximumUpdateStep;
        var startedAt = patient.Elapsed + sinceUpdate;
        patient.Treatments.Add(new MedievalPlagueTreatment
        {
            Reagent = reagent,
            Rate = rate * quantity / state.TreatmentReferenceDose,
            Power = power,
            StartedAt = startedAt,
            ExpiresAt = startedAt + state.TreatmentDuration,
        });
    }
}
