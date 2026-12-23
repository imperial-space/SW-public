using System.Linq;

namespace Content.Server.Imperial.Medieval.Plague;

public sealed partial class MedievalPlagueSystem
{
    private static float GetTreatmentRate(MedievalPlaguePatientComponent patient, MedievalPlagueStateComponent state, TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero || patient.Treatments.Count == 0)
            return 0f;

        var start = patient.Elapsed - elapsed;
        var boundaries = new List<TimeSpan> { start, patient.Elapsed };
        foreach (var treatment in patient.Treatments)
        {
            if (treatment.StartedAt > start && treatment.StartedAt < patient.Elapsed)
                boundaries.Add(treatment.StartedAt);
            if (treatment.ExpiresAt > start && treatment.ExpiresAt < patient.Elapsed)
                boundaries.Add(treatment.ExpiresAt);
        }
        boundaries.Sort();

        var total = 0d;
        for (var i = 1; i < boundaries.Count; i++)
        {
            var from = boundaries[i - 1];
            var duration = boundaries[i] - from;
            if (duration <= TimeSpan.Zero)
                continue;

            var rate = patient.Treatments
                .Where(t => t.StartedAt <= from && t.ExpiresAt > from)
                .GroupBy(t => t.Reagent)
                .Select(group => group.Sum(t => t.Rate * (t.Power <= state.CureResistance ? state.CureEfficiency : 1f)))
                .DefaultIfEmpty(0f).Max();
            total += Math.Min(rate, state.MaximumTreatmentRate) * duration.TotalSeconds;
        }

        return (float) (total / elapsed.TotalSeconds);
    }
}
