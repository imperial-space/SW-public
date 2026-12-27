using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Network;
using static Content.Shared.Imperial.Medieval.LastBells.StoryTrial;
using Project = Content.Server.Imperial.Medieval.LastBells.LastBellsSystem.Project;

namespace Content.Server.Imperial.Medieval.LastBells;

internal sealed record StoryLead(int Id, PersonalStoryPrototype Kind, Project Start);

internal sealed class StoryReader
{
    internal readonly List<StoryLead> Offers = new();
    internal readonly HashSet<string> Seen = new();
    internal readonly List<string> History = new();
    internal int JoinedAt;
    internal bool Notified, Redrawn;
    internal PersonalStory? Active;
    internal StoryCalling? FirstCalling;
    internal int Completed;
    internal bool Closed => Completed >= 2;

    internal void Remember(string line)
    {
        if (History.Count >= 6)
            History.RemoveAt(0);
        History.Add(line);
    }
}

internal sealed class PersonalStory(StoryLead lead, NetUserId owner, Project[] route, int stage)
{
    internal readonly StoryLead Lead = lead;
    internal readonly NetUserId Owner = owner;
    internal readonly Project[] Route = route;
    internal readonly StoryChallenge Challenge = new();
    internal int Stage = stage;
    internal int Revision = 1;
    internal NetUserId? Companion;
    internal bool Paused, Recruiting, Handover, Shared, Contributed;
    internal TimeSpan? MissingSince;
    internal EntityUid Evidence;
    internal bool HeardWitness;
    internal int Recalled;
    internal StoryAction? Promise;
    internal int MemoryRevision;
    internal EntityUid[]? Scene;
    internal readonly int EntryStage = stage;
    internal bool AtBoards;
    internal bool Dormant;
    internal TimeSpan? AwaySince;
    internal EntityUid Target(int post) => Scene == null ? Project.Boards[post] : Scene[post];
    internal TimeSpan RecoverAfter;
    internal bool Ending => Stage == 3;
    internal PersonalStoryPrototype Kind => Lead.Kind;
    internal StoryTrial Trial => Kind.Trials[Stage];
    internal Project Project => Route[Stage];
    internal bool HasChoice(NetUserId id, TimeSpan now) => id == Owner || Handover && id == Companion &&
        MissingSince is { } since && now - since >= TimeSpan.FromSeconds(90);
}

internal enum StoryResult : byte { Invalid, Changed, Retry, Complete }

// The server retains the solution. A journal only receives clues and the currently legal actions.
internal sealed class StoryChallenge
{
    internal readonly int[] Pattern = new int[4];
    internal readonly int[] Values = new int[3];
    internal int Progress, Seen, Target, SwapA, SwapB, Start, Goal;
    internal TimeSpan Until;
    internal NetUserId? Witness;

    internal void Roll(StoryTrial task, Random rng)
    {
        Seen = Progress = 0;
        Until = default;
        Witness = null;
        var order = new[] { 0, 1, 2 };
        rng.Shuffle(order);
        var min = rng.Next(1, 6);
        for (var i = 0; i < 3; i++)
        {
            Pattern[i] = order[i];
            Values[order[i]] = min + i;
        }
        Pattern[3] = order[rng.Next(2)];
        switch (task)
        {
            case Compare:
                Values[order[1]] = min;
                Target = order[2];
                break;
            case Weigh:
                Target = rng.Next(3, 8);
                break;
            case Balance:
                Progress = rng.Next(2, 7);
                Target = rng.Next(8, 13);
                break;
            case Valves:
                Progress = rng.Next(7);
                Target = 7;
                break;
            case Heat:
                Target = rng.Next(4, 9);
                break;
            case Swap:
                Start = rng.Next(3);
                SwapA = rng.Next(3);
                SwapB = (SwapA + rng.Next(1, 3)) % 3;
                Target = Move(Move(Start, SwapA), SwapB);
                break;
        }
        Goal = task is Echo or Reverse ? 4 : 3;
    }

    private static int Move(int position, int left) =>
        position == left ? (left + 1) % 3 : position == (left + 1) % 3 ? left : position;

    internal int StationFor(StoryTrial task)
    {
        if (task is Trace or Rush)
            return Pattern[Progress];
        if (task == Compare && Seen != 7)
            return Enumerable.Range(0, 3).First(i => (Seen & 1 << i) == 0);
        return 1;
    }

    internal StoryResult Press(StoryTrial task, int post, StoryAction action, TimeSpan now)
    {
        var index = (int) action - (int) StoryAction.First;
        if (post is < 0 or > 2 || action != StoryAction.Act && index is < 0 or > 2)
            return StoryResult.Invalid;
        if (task == Compare && Seen != 7)
        {
            if (action != StoryAction.Act || (Seen & 1 << post) != 0)
                return StoryResult.Invalid;
            Seen |= 1 << post;
            return StoryResult.Changed;
        }
        if (task is Trace or Rush)
        {
            if (action != StoryAction.Act || post != Pattern[Progress])
                return StoryResult.Invalid;
            if (task == Rush && Progress == 0)
                Until = now + TimeSpan.FromSeconds(28);
            if (Until != default && now >= Until)
                return StoryResult.Retry;
            return ++Progress == Goal ? StoryResult.Complete : StoryResult.Changed;
        }
        if (post != 1)
            return StoryResult.Invalid;
        if (task == Heat && action == StoryAction.Act)
        {
            if (Until == default)
            {
                Until = now + TimeSpan.FromSeconds(Target);
                return StoryResult.Changed;
            }
            return now >= Until && now < Until + TimeSpan.FromSeconds(4) ? StoryResult.Complete : StoryResult.Retry;
        }
        if (index is < 0 or > 2)
            return StoryResult.Invalid;
        switch (task)
        {
            case Compare:
            case Swap:
                return index == Target ? StoryResult.Complete : StoryResult.Retry;
            case Echo:
            case Reverse:
            case Sort:
                if (index != Pattern[task == Reverse ? Goal - Progress - 1 : Progress])
                    return StoryResult.Retry;
                return ++Progress == Goal ? StoryResult.Complete : StoryResult.Changed;
            case Valves:
                Progress ^= index switch { 0 => 3, 1 => 7, _ => 6 };
                break;
            case Weigh:
                Progress ^= 1 << index;
                break;
            case Balance:
                Progress += index switch { 0 => -2, 1 => 3, _ => 5 };
                if (Progress is < 0 or > 15)
                    return StoryResult.Retry;
                break;
            default:
                return StoryResult.Invalid;
        }
        return Progress == Target ? StoryResult.Complete : StoryResult.Changed;
    }
}
