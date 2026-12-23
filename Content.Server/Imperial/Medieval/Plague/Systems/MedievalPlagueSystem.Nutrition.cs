using System.Linq;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    [Dependency]
    private readonly HungerSystem _hunger = default!;

    private void UpdateHungerDecay(EntityUid uid, MedievalPlaguePatientComponent patient, TimeSpan elapsed)
    {
        if (!TryComp<HungerComponent>(uid, out var hunger) || hunger.ActualDecayRate <= 0f)
            return;

        var multiplier = 1f;
        if (TryComp<GastriteComponent>(uid, out var gastrite))
            multiplier = Math.Max(multiplier, gastrite.HungerDecayMultiplier);
        if (TryComp<StomachCancerComponent>(uid, out var cancer))
            multiplier = Math.Max(multiplier, cancer.HungerDecayMultiplier);
        if (multiplier <= 1f)
            return;

        var state = GetState();
        patient.NutritionUses.RemoveAll(use => use.ExpiresAt <= patient.Elapsed);
        var available = Math.Max(0f, state.MaximumNutritionLoss - patient.NutritionUses.Sum(use => use.HungerLoss));
        var loss = Math.Min(hunger.ActualDecayRate * (multiplier - 1f) * (float) elapsed.TotalSeconds, available);
        if (loss <= 0f)
            return;

        _hunger.ModifyHunger(uid, -loss, hunger);
        patient.NutritionUses.Add(new MedievalPlagueNutritionUse
        {
            HungerLoss = loss,
            ExpiresAt = patient.Elapsed + state.BudgetWindow,
        });
    }
}
