using System.Linq;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

internal enum Patron : byte { Kreza, Terra, Pirks, Soma, Magnus, Morbius, Zaigo, Valtor, Nexar }
internal enum Merit : byte { Sacrifice, Aid, Test, Threat }
internal enum ElectionPhase : byte { Waiting, Open, Closed }

internal sealed class Devotion(NetUserId account, EntityUid body, Patron patron)
{
    public readonly NetUserId Account = account;
    public readonly EntityUid Body = body;
    public readonly Patron Patron = patron;
    public readonly HashSet<Merit> Merits = new();
    public bool Consents;
    public bool Ended;
    public bool Passed => Merits.Contains(Merit.Sacrifice);
    public bool Qualified => !Ended && Passed && Consents;
}

// The clock is independent from GameTicker. A closed election (even an empty one) cannot reopen.
internal sealed class DivineElection
{
    public ElectionPhase Phase { get; private set; }
    public TimeSpan Deadline { get; private set; }
    public TimeSpan? Fall { get; private set; }
    public Devotion? Chosen { get; private set; }
    public bool Spent { get; private set; }
    private bool _threshold;

    public bool CanConsent(TimeSpan now) => Phase != ElectionPhase.Closed &&
        (Phase != ElectionPhase.Open || now < Deadline) &&
        (Fall == null || Phase == ElectionPhase.Open || now < Fall.Value + TimeSpan.FromMinutes(4));

    public void Advance(TimeSpan now, TimeSpan elapsed, bool low, bool fallen,
        IEnumerable<Devotion> candidates, Func<Devotion, bool> eligible, Func<int, int> pick)
    {
        if (fallen)
            Fall ??= now;
        if (Phase == ElectionPhase.Closed)
            return;
        _threshold |= low || elapsed >= TimeSpan.FromMinutes(90);
        if (Phase == ElectionPhase.Waiting)
        {
            if (Fall is { } collapse && now >= collapse + TimeSpan.FromMinutes(4))
            {
                Phase = ElectionPhase.Closed;
                return;
            }
            if ((!_threshold && !fallen) || !candidates.Any(c => c.Passed && !c.Ended && eligible(c)))
                return;
            Phase = ElectionPhase.Open;
            Deadline = now + TimeSpan.FromMinutes(5);
            if (Fall is { } late)
            {
                Deadline = now + TimeSpan.FromSeconds(90);
                if (Deadline > late + TimeSpan.FromMinutes(4))
                    Deadline = late + TimeSpan.FromMinutes(4);
            }
        }

        if (Fall is { } fall && Deadline > fall + TimeSpan.FromSeconds(90) &&
            Deadline > now + TimeSpan.FromSeconds(90))
            Deadline = now + TimeSpan.FromSeconds(90);
        if (now < Deadline)
            return;

        Phase = ElectionPhase.Closed;
        var pool = candidates.Where(c => c.Qualified && eligible(c)).OrderByDescending(c => c.Merits.Count)
            .DistinctBy(c => c.Account).ToArray();
        if (pool.Length == 0)
            return;
        var tied = pool.TakeWhile(c => c.Merits.Count == pool[0].Merits.Count).ToArray();
        Chosen = tied.Length == 1 ? tied[0] : tied[pick(tied.Length)];
    }

    public bool Charged(Devotion d) => Chosen == d && !d.Ended && Fall != null && !Spent;

    public bool TryInvoke(Devotion d, Func<bool> apply)
    {
        if (!Charged(d))
            return false;
        Spent = true;
        if (apply())
            return true;
        Spent = false;
        return false;
    }
}
