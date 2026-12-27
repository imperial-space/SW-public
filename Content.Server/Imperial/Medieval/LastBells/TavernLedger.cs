using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

internal enum TavernShift : byte { None, Table, Kitchen }

internal sealed class TavernLedger(EntityUid book)
{
    internal readonly EntityUid Book = book;
    internal readonly List<TavernOrder> Orders = new();
    internal readonly List<TavernOrder> Ideas = new();
    internal readonly HashSet<string> Completed = new();
    internal readonly HashSet<string> Districts = new();
    internal readonly Queue<string> News = new();
    internal readonly Dictionary<NetUserId, TimeSpan> Meals = new();
    private readonly Dictionary<NetUserId, TimeSpan> _guests = new();
    private readonly Queue<TimeSpan> _recent = new();
    internal TavernShift Shift;
    internal TimeSpan RotateAt;
    internal TimeSpan? EmptySince;
    internal int Points { get; private set; } = 4;
    internal int Reserved => Orders.Where(o => !o.Paid).Sum(o => o.Kind.Cost);
    internal int Free => Points - Reserved;

    internal bool Fits(TavernOrder order) => order.Kind.Cost <= Free && (Orders.Count < 2 ||
        Shift == TavernShift.Table && Orders.Count == 2 && order.Kind.Cost == 1);

    internal void Add(int amount)
    {
        Points = Math.Min(12, Points + amount);
        EmptySince = null;
    }

    internal void TickBalance(TimeSpan now)
    {
        if (Points > 0)
            return;
        EmptySince ??= now;
        if (now - EmptySince >= TimeSpan.FromMinutes(8))
            Add(1);
    }

    internal bool Pay(TavernOrder order)
    {
        if (!Orders.Contains(order) || order.Paid || order.Kind.Cost > Points)
            return false;
        Points -= order.Kind.Cost;
        order.Paid = true;
        return true;
    }

    internal bool Record(NetUserId guest, TimeSpan now, bool sharedSupper = false)
    {
        while (_recent.TryPeek(out var start) && now - start >= TimeSpan.FromMinutes(10))
            _recent.Dequeue();
        if (Points >= 12 || _recent.Count >= 3 || _guests.GetValueOrDefault(guest) > now ||
            !sharedSupper && Meals.GetValueOrDefault(guest) <= now)
            return false;
        Meals.Remove(guest);
        _guests[guest] = now + TimeSpan.FromMinutes(20);
        _recent.Enqueue(now);
        Add(1);
        return true;
    }

    internal void Write(string line)
    {
        if (News.Count == 5)
            News.Dequeue();
        News.Enqueue(line);
    }
}

internal sealed class TavernOrder(int id, TavernErrandPrototype kind, TavernLedger ledger)
{
    internal readonly int Id = id;
    internal readonly TavernErrandPrototype Kind = kind;
    internal readonly TavernLedger Ledger = ledger;
    internal readonly List<EntityCoordinates> Sites = new();
    internal readonly EntityUid[] Nodes = new EntityUid[3];
    internal readonly TavernPuzzle Puzzle = new();
    internal bool Paid, Warned, Packed, HintSent, Recruiting;
    internal int Revision, Stage, Stake;
    internal TimeSpan Deadline;
    internal TimeSpan? MissingSince;
    internal NetUserId? Guest, Owner, Partner, Payer;
    internal string Recipient = "";
    internal EntityUid Runner, Parcel, Gear;
    internal bool Returning => Stage == Kind.Stages.Count;
    internal bool Member(NetUserId id) => Owner == id || Partner == id;
    internal TavernTask Task => Kind.Stages[Stage];
}

internal enum TavernResult : byte { Invalid, Changed, Mistake, Solved }

// Positions are always west, centre, east. Only the observations already made go over the wire.
internal sealed class TavernPuzzle
{
    internal readonly int[] Values = new int[3];
    internal readonly int[] Pattern = new int[4];
    internal int Seen, Progress, Answer, Lights, Target, SwapA, SwapB;
    internal TimeSpan Until;
    internal EntityUid Bracing;
    internal int Post;

    internal void Start(TavernTask task, Random random)
    {
        Seen = Progress = 0;
        Until = default;
        Bracing = default;
        var positions = new[] { 0, 1, 2 };
        random.Shuffle(positions);
        var min = random.Next(1, 5);
        for (var i = 0; i < 3; i++)
        {
            Pattern[i] = positions[i];
            Values[positions[i]] = min + i;
        }
        Pattern[3] = positions[random.Next(2)];
        Lights = random.Next(7);
        Target = random.Next(3, 7);
        Answer = positions[task == TavernTask.Lowest ? 0 : 2];
        if (task == TavernTask.Odd)
            Values[positions[1]] = min;
        if (task == TavernTask.Cups)
        {
            SwapA = random.Next(3);
            SwapB = (SwapA + random.Next(1, 3)) % 3;
            Answer = Swap(Swap(Pattern[0], SwapA), SwapB);
        }
    }

    // A swap exchanges position i and the next position clockwise.
    private static int Swap(int value, int i) => value == i ? (i + 1) % 3 : value == (i + 1) % 3 ? i : value;

    internal int Next(TavernTask task) => task == TavernTask.Mirror ? Pattern[3 - Progress] : Pattern[Progress];

    internal TavernResult Press(TavernTask task, int post, bool inspect, TimeSpan now)
    {
        if (post is < 0 or > 2)
            return TavernResult.Invalid;
        if (task is TavernTask.Highest or TavernTask.Lowest or TavernTask.Odd)
        {
            if (inspect && (Seen & 1 << post) == 0)
            {
                Seen |= 1 << post;
                return TavernResult.Changed;
            }
            if (Seen != 7 || inspect)
                return TavernResult.Invalid;
        }
        else if (inspect)
            return TavernResult.Invalid;
        switch (task)
        {
            case TavernTask.Highest:
            case TavernTask.Lowest:
            case TavernTask.Odd:
            case TavernTask.Cups:
                return post == Answer ? TavernResult.Solved : TavernResult.Mistake;
            case TavernTask.Lights:
                Lights ^= post switch { 0 => 3, 1 => 7, _ => 6 };
                return Lights == 7 ? TavernResult.Solved : TavernResult.Changed;
            case TavernTask.Scales:
                Progress ^= 1 << post;
                return Progress == Target ? TavernResult.Solved : TavernResult.Changed;
            case TavernTask.Echo:
            case TavernTask.Mirror:
            case TavernTask.Relay:
            case TavernTask.Sprint:
                if (post != Next(task) || Until != default && now >= Until)
                    return TavernResult.Mistake;
                if (task == TavernTask.Sprint && Progress == 0)
                    Until = now + TimeSpan.FromSeconds(24);
                return ++Progress == (task is TavernTask.Echo or TavernTask.Mirror ? 4 : 3)
                    ? TavernResult.Solved : TavernResult.Changed;
            default:
                return TavernResult.Invalid;
        }
    }
}
