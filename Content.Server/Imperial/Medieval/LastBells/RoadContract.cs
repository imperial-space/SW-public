using System.Linq;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

/// <summary>Each deposit reserves an equal amount for every slot. No fractional payouts.</summary>
internal sealed class RoadContract
{
    internal sealed class Hunter(string name)
    {
        public readonly string Name = name;
        public bool Helped;
        public TimeSpan? Missing;
    }

    internal const int BaseShare = 30;
    internal const int Supplement = 15;
    internal readonly Dictionary<NetUserId, (string Name, int Share)> Payments = new();
    internal readonly Dictionary<NetUserId, Hunter> Crew = new();
    internal NetUserId? Sponsor { get; private set; }
    internal int Slots { get; private set; }
    internal int Share => Payments.Values.Sum(p => p.Share);
    internal int Total => Share * Slots;
    internal bool Signed { get; private set; }
    internal bool Closed { get; private set; }
    internal TimeSpan ExclusiveUntil { get; private set; }

    internal bool Fund(NetUserId payer, string name, int slots, bool authorized, TimeSpan now,
        bool travellers, Func<int, bool> debit)
    {
        if (Closed || Signed || Crew.Count > 0)
            return false;
        if (Sponsor == null)
        {
            if (!authorized || slots is < 1 or > 3 || !debit(slots * BaseShare))
                return false;
            Slots = slots;
            Sponsor = payer;
            Payments[payer] = (name, BaseShare);
            ExclusiveUntil = travellers ? now + TimeSpan.FromSeconds(90) : now;
            return true;
        }

        if (slots != 0 || Share + Supplement > 300 || !debit(Slots * Supplement))
            return false;
        Payments[payer] = (name, Payments.GetValueOrDefault(payer).Share + Supplement);
        return true;
    }

    internal bool CanJoin(NetUserId worker, bool traveller, TimeSpan now) =>
        !Closed && Crew.Count < Slots && !Crew.ContainsKey(worker) && !Payments.ContainsKey(worker) &&
        (traveller || now >= ExclusiveUntil);

    internal bool Join(NetUserId worker, string name, bool traveller, TimeSpan now)
    {
        if (!CanJoin(worker, traveller, now))
            return false;
        Crew.Add(worker, new Hunter(name));
        Signed = true;
        return true;
    }

    internal bool ReleaseMissing(TimeSpan now, Func<NetUserId, bool> present)
    {
        var changed = false;
        foreach (var (worker, hunter) in Crew.ToArray())
        {
            if (present(worker))
            {
                hunter.Missing = null;
                continue;
            }
            hunter.Missing ??= now;
            if (now - hunter.Missing >= TimeSpan.FromSeconds(90))
                changed |= Crew.Remove(worker);
        }
        return changed;
    }

    internal Dictionary<NetUserId, int> Settle(bool success)
    {
        var credits = new Dictionary<NetUserId, int>();
        if (Closed)
            return credits;
        Closed = true;
        var unearned = Slots;
        foreach (var (worker, hunter) in Crew)
        {
            if (!success || !hunter.Helped)
                continue;
            credits.Add(worker, Share);
            unearned--;
        }
        if (unearned > 0)
            foreach (var (payer, payment) in Payments)
                credits.Add(payer, payment.Share * unearned);
        return credits;
    }
}
