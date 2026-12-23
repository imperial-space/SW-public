using System.Linq;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Imperial.Medieval.Plague;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    public void ApplySlowdown(EntityUid uid, float duration, float modifier, ProtoId<MedievalPlagueSymptomPrototype>? source = null)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient) || _mobState.IsDead(uid)) return;
        source ??= patient.ApplyingSymptom;
        if (source == null) return;
        patient.TemporaryEffects.Add(new MedievalPlagueTemporaryEffect
        {
            Source = source.Value,
            Speed = modifier,
            EndsAt = patient.Elapsed + TimeSpan.FromSeconds(duration),
        });
        UpdateTemporaryEffects(uid, patient);
    }

    private void ApplyVision(EntityUid uid, MedievalPlaguePatientComponent patient, ProtoId<MedievalPlagueSymptomPrototype> source, float strength, TimeSpan duration)
    {
        patient.TemporaryEffects.Add(new MedievalPlagueTemporaryEffect
        {
            Source = source,
            Vision = strength,
            VisionIsImpairment = true,
            EndsAt = patient.Elapsed + duration,
        });
        UpdateTemporaryEffects(uid, patient);
    }

    private void UpdateTemporaryEffects(EntityUid uid, MedievalPlaguePatientComponent patient)
    {
        foreach (var effect in patient.TemporaryEffects.ToArray())
        {
            var invalid = TryComp<MedievalPlagueInfectedComponent>(uid, out var infected) &&
                _proto.TryIndex(effect.Source, out var proto) &&
                !IsEligible(infected, proto, true);
            if (effect.EndsAt <= patient.Elapsed || invalid) patient.TemporaryEffects.Remove(effect);
        }
        if (patient.TemporaryEffects.Count == 0)
        {
            RemComp<MedievalPlagueModifierComponent>(uid);
            return;
        }
        var comp = EnsureComp<MedievalPlagueModifierComponent>(uid);
        var speed = patient.TemporaryEffects.Select(e => e.Speed).DefaultIfEmpty(1f).Min();
        var vision = patient.TemporaryEffects.Select(e => e.Vision).DefaultIfEmpty(0f).Max();
        var impairment = patient.TemporaryEffects.Any(e => e.VisionIsImpairment && e.Vision > 0f);
        if (comp.Speed == speed && comp.Vision == vision && comp.VisionIsImpairment == impairment) return;
        comp.Speed = speed;
        comp.Vision = vision;
        comp.VisionIsImpairment = impairment;
        Dirty(uid, comp);
        EntityManager.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(uid);
    }

    public void ChangePlagueDamage(EntityUid uid, Content.Shared.Damage.DamageSpecifier damage)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient) || _mobState.IsDead(uid)) return;
        if (damage.DamageDict.ContainsKey("Asphyxiation") && HasActiveControl(uid, patient)) return;
        patient.ApplyingDamage = true;
        try { _damageable.TryChangeDamage(uid, damage, true); }
        finally { patient.ApplyingDamage = false; }
    }

    public bool AddPlagueBleeding(EntityUid uid, float amount)
    {
        if (!TryComp<MedievalPlaguePatientComponent>(uid, out var patient) || _mobState.IsDead(uid) ||
            !TryComp<BloodstreamComponent>(uid, out var blood)) return false;
        var limit = GetState().MaximumPlagueBleeding;
        var addition = Math.Min(Math.Max(0f, amount), Math.Max(0f, limit - blood.BleedAmount));
        if (addition <= 0f) return false;
        _blood.TryModifyBleedAmount(uid, addition);
        return true;
    }

    private bool PlagueVomit(EntityUid uid, MedievalPlaguePatientComponent patient, bool bloody, ProtoId<MedievalPlagueSymptomPrototype> source)
    {
        var state = GetState();
        patient.NutritionUses.RemoveAll(e => e.ExpiresAt <= patient.Elapsed);
        var hungerLoss = Math.Min(state.VomitNutritionLoss,
            Math.Max(0f, state.MaximumNutritionLoss - patient.NutritionUses.Sum(e => e.HungerLoss)));
        var thirstLoss = Math.Min(state.VomitNutritionLoss,
            Math.Max(0f, state.MaximumNutritionLoss - patient.NutritionUses.Sum(e => e.ThirstLoss)));
        if (hungerLoss > 0f && TryComp<HungerComponent>(uid, out var hunger))
            _hunger.ModifyHunger(uid, -hungerLoss, hunger);
        if (thirstLoss > 0f && TryComp<ThirstComponent>(uid, out var thirst))
            EntityManager.System<ThirstSystem>().ModifyThirst(uid, thirst, -thirstLoss);
        if (hungerLoss > 0f || thirstLoss > 0f)
        {
            patient.NutritionUses.Add(new MedievalPlagueNutritionUse
            {
                HungerLoss = hungerLoss,
                ThirstLoss = thirstLoss,
                ExpiresAt = patient.Elapsed + state.BudgetWindow,
            });
        }
        ApplySlowdown(uid, state.VomitSlowdownDuration, state.VomitSpeedModifier, source);
        var solution = new Solution();
        if (bloody && TryComp<BloodstreamComponent>(uid, out var blood)) solution.AddReagent(blood.BloodReagent, state.BloodVomitAmount);
        else solution.AddReagent("Vomit", state.VomitAmount);
        _puddle.TrySpillAt(Transform(uid).Coordinates, solution, out _, false);
        _popup.PopupEntity(Loc.GetString("medieval-plague-vomit-target-popup"), uid, uid);
        return true;
    }

    private bool HasActiveControl(EntityUid uid, MedievalPlaguePatientComponent patient)
    {
        return (TryComp<PlagueBlockBreathingComponent>(uid, out var breathing) && breathing.EndTime > patient.Elapsed) ||
            (TryComp<PlagueBlockSpeechComponent>(uid, out var speech) && speech.BlockUntil > patient.Elapsed) ||
            patient.SleepUntil > patient.Elapsed || patient.TemporaryEffects.Any(e => e.EndsAt > patient.Elapsed && (e.Speed < GetState().StrongSlowdownThreshold || e.Vision >= GetState().CataractVision));
    }

    private bool CanRestrict(EntityUid uid, MedievalPlaguePatientComponent patient)
        => !_mobState.IsDead(uid) && !_mobState.IsCritical(uid) && !HasActiveControl(uid, patient);

    private bool CanUseBudget(List<MedievalPlagueBudgetUse> uses, MedievalPlaguePatientComponent patient, TimeSpan duration, TimeSpan maximum)
    {
        var cutoff = patient.Elapsed - GetState().BudgetWindow;
        uses.RemoveAll(e => e.EndsAt <= cutoff);
        var used = uses.Sum(e => Math.Max(0, (e.EndsAt - (e.StartsAt > cutoff ? e.StartsAt : cutoff)).TotalSeconds));
        return used + duration.TotalSeconds <= maximum.TotalSeconds;
    }

    private bool TryStartBreathingBlock(EntityUid uid, MedievalPlaguePatientComponent patient, TimeSpan duration, string source)
    {
        var state = GetState();
        if (!CanRestrict(uid, patient) || patient.Elapsed < patient.NextBreathing ||
            !CanUseBudget(patient.BreathingUses, patient, duration, state.BreathingBudget)) return false;
        var comp = EnsureComp<PlagueBlockBreathingComponent>(uid);
        comp.Source = source;
        comp.EndTime = patient.Elapsed + duration;
        patient.NextBreathing = comp.EndTime + state.BreathingCooldown;
        patient.BreathingUses.Add(new MedievalPlagueBudgetUse { StartsAt = patient.Elapsed, EndsAt = comp.EndTime });
        return true;
    }
}
