using System.Linq;
using Content.Server.Imperial.Medieval.Skills;
using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Plague;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.Imperial.Medieval.Sprint;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Speech;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    private void InitializeSymptoms()
    {
        SubscribeLocalEvent<VomitSicknessComponent, ComponentInit>(OnSickInit);
        SubscribeLocalEvent<AsthmaComponent, CanBreatheEvent>(OnAsthmaCanBreathe);
        SubscribeLocalEvent<PlagueBlockBreathingComponent, CanBreatheEvent>(OnBlockerCanBreathe);
        SubscribeLocalEvent<PlagueBlockSpeechComponent, SpeakAttemptEvent>(OnSpeechAttempt);
        SubscribeLocalEvent<WeakSkinComponent, DamageModifyEvent>(OnDamageModify);
        SubscribeLocalEvent<LoweredSkillsComponent, ComponentStartup>(OnSkillsStartup);
        SubscribeLocalEvent<LoweredSkillsComponent, ComponentShutdown>(OnSkillsShutdown);
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, AddSymptomEffectsEvent>(OnAddEffects);
        SubscribeLocalEvent<MedievalPlagueInfectedComponent, PlagueAddComponentsEvent>(OnAddComponents);
    }

    private void OnSickInit(EntityUid uid, VomitSicknessComponent comp, ComponentInit args)
    {
        comp.StartTime = _timing.CurTime;
        comp.EndTime = _timing.CurTime + TimeSpan.FromSeconds(comp.Duration);
    }

    private void OnAsthmaCanBreathe(EntityUid uid, AsthmaComponent comp, ref CanBreatheEvent args)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient) || patient.Elapsed < comp.NextEffect ||
            comp.PendingAt != null || !TryComp<MedievalSprintComponent>(uid, out var sprint) || !sprint.Sprinting ||
            !CanRestrict(uid, patient)) return;
        comp.PendingAt = patient.Elapsed + comp.WarningDuration;
        _popup.PopupEntity(Loc.GetString("medieval-plague-breathing-warning"), uid, uid);
    }

    private void OnBlockerCanBreathe(EntityUid uid, PlagueBlockBreathingComponent comp, ref CanBreatheEvent args)
    {
        if (TryComp<MedievalPlaguePatientComponent>(uid, out var patient) && !_mobState.IsDead(uid) &&
            !_mobState.IsCritical(uid) && patient.Elapsed < comp.EndTime) args.Cancelled = true;
    }

    private void OnSpeechAttempt(EntityUid uid, PlagueBlockSpeechComponent comp, SpeakAttemptEvent args)
    {
        if (!IsSpeechBlocked(uid, comp)) return;
        args.Cancel();
        _popup.PopupEntity(Loc.GetString("plague-pantomime-speech-blocked-popup"), uid, uid);
    }

    private void OnDamageModify(EntityUid uid, WeakSkinComponent comp, DamageModifyEvent args)
    {
        if (TryComp<MedievalPlaguePatientComponent>(uid, out var patient) && patient.ApplyingDamage) return;
        foreach (var (type, modifier) in comp.TypeModifiers)
        {
            if (args.Damage.DamageDict.ContainsKey(type)) args.Damage.DamageDict[type] *= modifier;
        }
    }

    private void OnSkillsStartup(EntityUid uid, LoweredSkillsComponent comp, ComponentStartup args)
        => RefreshLoweredSkills(uid, comp, false);

    private void OnSkillsShutdown(EntityUid uid, LoweredSkillsComponent comp, ComponentShutdown args)
        => RefreshLoweredSkills(uid, comp, true);

    private void RefreshLoweredSkills(EntityUid uid, LoweredSkillsComponent comp, bool removing)
    {
        if (!TryComp<SkillsComponent>(uid, out var skills)) return;
        var amount = comp.LoweredBy;
        if (removing) comp.LoweredBy = 0;
        foreach (var skill in comp.AffectedSkills)
        {
            if (!skills.Levels.TryGetValue(skill, out var raw)) continue;
            var reduced = Math.Max(1, raw - amount);
            var ev = new SkillLevelChangedEvent(skill, removing ? raw : reduced, removing ? reduced : raw);
            RaiseLocalEvent(uid, ref ev);
        }
    }

    private void UpdateSymptomComponents()
    {
        var query = EntityQueryEnumerator<MedievalPlagueInfectedComponent, MedievalPlaguePatientComponent>();
        while (query.MoveNext(out var uid, out _, out var patient))
        {
            if (_mobState.IsDead(uid)) continue;
            if (TryComp<VomitSicknessComponent>(uid, out var sickness))
            {
                if (_timing.CurTime >= sickness.EndTime) RemComp(uid, sickness);
                else if (!sickness.Performed && _timing.CurTime >= sickness.StartTime + TimeSpan.FromSeconds(sickness.Duration / 2))
                {
                    sickness.Performed = true;
                    if (sickness.Level >= PlagueVomitLevel.Vomit)
                    {
                        var bloody = sickness.Level >= PlagueVomitLevel.Blood;
                        PlagueVomit(uid, patient, bloody, bloody ? "BloodVomit" : "Vomit");
                    }
                }
            }
            if (TryComp<PlagueBlockBreathingComponent>(uid, out var breathing) &&
                (patient.Elapsed >= breathing.EndTime || (_proto.TryIndex<MedievalPlagueSymptomPrototype>(breathing.Source, out var breathingProto) &&
                TryComp<MedievalPlagueInfectedComponent>(uid, out var infected) && !IsEligible(infected, breathingProto, true))))
                RemComp(uid, breathing);
            if (patient.SleepUntil > patient.Elapsed && TryComp<MedievalPlagueInfectedComponent>(uid, out var sleepingInfected) &&
                (_mobState.IsCritical(uid) || !IsEligible(sleepingInfected, _proto.Index<MedievalPlagueSymptomPrototype>("SleepyAction"), true)))
            {
                _status.TryRemoveStatusEffect(uid, GetState().SleepEffect);
                patient.SleepUntil = patient.Elapsed;
            }
            if (TryComp<AsthmaComponent>(uid, out var asthma) && asthma.PendingAt is { } asthmaAt && patient.Elapsed >= asthmaAt)
            {
                if (TryComp<MedievalSprintComponent>(uid, out var sprint) && sprint.Sprinting)
                    TryStartBreathingBlock(uid, patient, asthma.Duration, "Asthma");
                asthma.PendingAt = null;
                asthma.NextEffect = patient.Elapsed + asthma.Cooldown;
            }
            if (TryComp<LungsCancerComponent>(uid, out var lungs))
            {
                if (lungs.PendingAt is { } at && patient.Elapsed >= at)
                {
                    TryStartBreathingBlock(uid, patient, TimeSpan.FromSeconds(_random.Next(lungs.Duration.Min, lungs.Duration.Max)), "LungsCancer");
                    lungs.PendingAt = null;
                    lungs.NextEffect = patient.Elapsed + TimeSpan.FromSeconds(_random.Next(lungs.Delay.Min, lungs.Delay.Max));
                }
                else if (lungs.PendingAt == null && patient.Elapsed >= lungs.NextEffect && CanRestrict(uid, patient))
                {
                    lungs.PendingAt = patient.Elapsed + lungs.WarningDuration;
                    _popup.PopupEntity(Loc.GetString("medieval-plague-breathing-warning"), uid, uid);
                }
            }
            if (TryComp<MedievalPlagueClumsinessComponent>(uid, out var clumsy) && patient.Elapsed >= clumsy.NextEffect &&
                CanRestrict(uid, patient) && TryComp<InputMoverComponent>(uid, out var input) && input.HeldMoveButtons != MoveButtons.None)
            {
                clumsy.NextEffect = patient.Elapsed + TimeSpan.FromSeconds(_random.Next(clumsy.Delay.Min, clumsy.Delay.Max));
                ApplySlowdown(uid, clumsy.SlowdownDuration, clumsy.SpeedModifier, "Clumsiness");
            }
            if (TryComp<PlagueBlockSpeechComponent>(uid, out var speech) && patient.Elapsed >= speech.NextEffect)
            {
                speech.NextEffect = patient.Elapsed + speech.Interval;
                if (CanRestrict(uid, patient) && CanUseBudget(patient.SpeechUses, patient, speech.Duration, GetState().SpeechBudget))
                {
                    speech.BlockUntil = patient.Elapsed + speech.Duration;
                    patient.SpeechUses.Add(new MedievalPlagueBudgetUse { StartsAt = patient.Elapsed, EndsAt = speech.BlockUntil });
                    _popup.PopupEntity(Loc.GetString("medieval-plague-speech-warning"), uid, uid);
                }
            }
        }
    }
}
