using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.Factions;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.Factions;

public enum ReliefTask : byte { Relay, Signal, Watch, Shoring, Drill, Aid }

public sealed partial class FactionReliefGoal : FactionGoalCompleter
{
    [DataField(required: true)] public ReliefTask Task;

    internal LastBellsSystem.Project? Site;
    internal int Step;
    internal int[] Pattern = [];
    internal TimeSpan Deadline;
    internal TimeSpan? MissingSince;
    internal string? BaseDescription;
    internal bool Done;

    public override FactionGoalCompleter CreateInstance() => new FactionReliefGoal { Task = Task };

    public override void Activate(IEntityManager entMan)
    {
        Pattern = Task switch
        {
            ReliefTask.Signal => [0, 1, 2],
            ReliefTask.Drill => IoCManager.Resolve<IRobustRandom>().Next(2) == 0 ? [1, 0, 2, 1] : [1, 2, 0, 1],
            ReliefTask.Watch => [1],
            ReliefTask.Relay => [1, 1],
            _ => [0, 2],
        };
        if (Task == ReliefTask.Signal)
            IoCManager.Resolve<IRobustRandom>().Shuffle(Pattern);
    }

    public override float GetCompletion(IEntityManager entMan) =>
        Done ? 1f : (float) Step / Math.Max(1, Pattern.Length);

    public override string GetDesc(string descriptionString) => Loc.GetString(descriptionString);
}
