using System.Linq;
using Content.Shared.Imperial.Medieval.Factions;

namespace Content.Server.Imperial.Medieval.Factions;

/// <summary>Completes when any one of the configured approaches succeeds.</summary>
public sealed partial class AnyFactionGoal : FactionGoalCompleter
{
    [DataField(required: true)]
    public List<FactionGoalCompleter> Alternatives = new();

    public override FactionGoalCompleter CreateInstance()
    {
        return new AnyFactionGoal
        {
            Alternatives = Alternatives.Select(alternative => alternative.CreateInstance()).ToList(),
        };
    }

    public override void Activate(IEntityManager entMan)
    {
        foreach (var alternative in Alternatives)
            alternative.Activate(entMan);
    }

    public override float GetCompletion(IEntityManager entMan)
    {
        return Alternatives.Count == 0 ? 0f : Alternatives.Max(alternative => alternative.GetCompletion(entMan));
    }

    public override string GetDesc(string descriptionString)
    {
        return Loc.GetString(descriptionString);
    }
}
