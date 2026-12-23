using System.Linq;
using Content.Shared.Imperial.Medieval.Plague;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    private bool IsEligible(MedievalPlagueInfectedComponent infected, MedievalPlagueSymptomPrototype proto, bool active = false)
    {
        if (!proto.Available || infected.Incubation || infected.ActiveDiseaseTime.TotalMinutes < proto.MinimumActiveMinutes)
            return false;
        return active && proto.MinimumBurden > 0f
            ? infected.Burden > proto.MinimumBurden - proto.BurdenHysteresis
            : infected.Burden > 0f && infected.Burden >= proto.MinimumBurden;
    }

    private void ReconcileSymptoms(EntityUid uid, MedievalPlagueInfectedComponent infected, MedievalPlaguePatientComponent patient)
    {
        if (_mobState.IsDead(uid)) return;
        var selected = new Dictionary<string, MedievalPlagueSymptomPrototype>();
        foreach (var (id, proto) in GetState().UnlockedSymptoms)
        {
            if (proto.Category != SymptomCategory.Symptom || !IsEligible(infected, proto, patient.Symptoms.TryGetValue(id, out var current) && current.Applied)) continue;
            var family = proto.Family ?? proto.ID;
            if (!selected.TryGetValue(family, out var other) || proto.SymptomRank > other.SymptomRank)
                selected[family] = proto;
        }
        var desired = selected.Values.Select(p => (ProtoId<MedievalPlagueSymptomPrototype>) p.ID).ToHashSet();
        foreach (var (id, runtime) in patient.Symptoms.ToArray())
        {
            if (desired.Contains(id)) continue;
            ClearRuntime(uid, patient, id, runtime);
            patient.Symptoms.Remove(id);
        }
        foreach (var proto in selected.Values)
        {
            ProtoId<MedievalPlagueSymptomPrototype> id = proto.ID;
            if (!patient.Symptoms.TryGetValue(id, out var runtime))
            {
                runtime = new MedievalPlagueSymptomRuntime { StartsAt = patient.Elapsed + proto.WarningDuration };
                patient.Symptoms.Add(id, runtime);
                if (proto.WarningDuration > TimeSpan.Zero)
                    _popup.PopupEntity(Loc.GetString("medieval-plague-symptom-warning", ("symptom", Loc.GetString(proto.Name))), uid, uid);
            }
            if (runtime.Applied || patient.Elapsed < runtime.StartsAt) continue;
            runtime.Applied = true;
            patient.ApplyingSymptom = id;
            try
            {
                if (proto.TargetEvent != null) RaiseLocalEvent(uid, proto.TargetEvent);
            }
            finally { patient.ApplyingSymptom = null; }
        }
    }

    private void ClearRuntime(EntityUid uid, MedievalPlaguePatientComponent patient,
        ProtoId<MedievalPlagueSymptomPrototype> id, MedievalPlagueSymptomRuntime runtime)
    {
        if (TryComp<PlagueBlockBreathingComponent>(uid, out var breathing) && breathing.Source == id.ToString())
            RemComp(uid, breathing);
        runtime.Effects.Clear();
        foreach (var component in runtime.Components.ToArray())
        {
            if (!component.Deleted) RemComp(uid, component);
        }
        runtime.Components.Clear();
        patient.TemporaryEffects.RemoveAll(effect => effect.Source == id);
        if (id == "Vomit" || id == "BloodVomit" || id == "Nausea") RemComp<VomitSicknessComponent>(uid);
        UpdateTemporaryEffects(uid, patient);
    }

    private void ClearPatientEffects(EntityUid uid, MedievalPlaguePatientComponent patient)
    {
        foreach (var (id, runtime) in patient.Symptoms.ToArray()) ClearRuntime(uid, patient, id, runtime);
        patient.Symptoms.Clear();
        foreach (var pending in patient.PendingAbilities) CancelPendingAbility(pending);
        patient.PendingAbilities.Clear();
        _status.TryRemoveStatusEffect(uid, GetState().SleepEffect);
        patient.SleepUntil = TimeSpan.Zero;
        patient.TemporaryEffects.Clear();
        RemComp<PlagueBlockBreathingComponent>(uid);
        RemComp<VomitSicknessComponent>(uid);
        UpdateTemporaryEffects(uid, patient);
    }

    private void OnAddEffects(EntityUid uid, MedievalPlagueInfectedComponent comp, AddSymptomEffectsEvent args)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient) ||
            patient.ApplyingSymptom is not { } id || !patient.Symptoms.TryGetValue(id, out var runtime)) return;
        if (runtime.Effects.TryGetValue(args.Id, out var old) && old.Priority > args.Effect.Priority) return;
        var effect = args.Effect.CreateInstance();
        effect.Priority = args.Effect.Priority;
        effect.PerformChance = args.Effect.PerformChance;
        effect.NextEffect = patient.Elapsed;
        runtime.Effects[args.Id] = effect;
    }

    private void OnAddComponents(EntityUid uid, MedievalPlagueInfectedComponent comp, PlagueAddComponentsEvent args)
        => AddSymptomComponents(uid, args.Components);

    public void AddSymptomComponents(EntityUid uid, ComponentRegistry registry)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient) || patient.ApplyingSymptom is not { } id ||
            !patient.Symptoms.TryGetValue(id, out var runtime)) return;
        var added = new ComponentRegistry();
        foreach (var (name, entry) in registry)
        {
            if (!EntityManager.HasComponent(uid, entry.Component.GetType())) added.Add(name, entry);
        }
        EntityManager.AddComponents(uid, added);
        runtime.Components.RemoveAll(c => c.Deleted);
        foreach (var entry in added.Values)
        {
            if (EntityManager.TryGetComponent(uid, entry.Component.GetType(), out var component)) runtime.Components.Add(component);
        }
    }

    private void DoEffects(EntityUid uid, MedievalPlaguePatientComponent patient)
    {
        foreach (var (id, runtime) in patient.Symptoms.ToArray())
        {
            if (_mobState.IsDead(uid) || !HasComp<MedievalPlagueInfectedComponent>(uid)) return;
            if (!runtime.Applied) continue;
            patient.ApplyingSymptom = id;
            try
            {
                foreach (var effect in runtime.Effects.Values.ToArray())
                {
                    if (_mobState.IsDead(uid)) return;
                    if (effect.CanPerform(patient.Elapsed)) effect.DoEffects(uid, EntityManager, patient.Elapsed);
                }
            }
            finally { patient.ApplyingSymptom = null; }
        }
    }
}
