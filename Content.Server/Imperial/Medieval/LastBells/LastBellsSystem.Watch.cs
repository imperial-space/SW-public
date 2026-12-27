using System.Linq;
using Robust.Shared.Audio;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class Watch(Pilgrim guard)
    {
        public readonly Pilgrim Guard = guard;
        public bool Signal;
        public EntityUid Traveller;
        public NetUserId? Account;
        public TimeSpan CoverUntil;
    }

    private readonly Dictionary<EntityUid, Watch> _covered = new();
    private readonly HashSet<NetUserId> _savedOnRoad = new();
    private readonly HashSet<NetUserId> _arrivedTogether = new();

    // Do not let a guard cross the boundary and return between two one-second updates.
    private void OnGuardMove(EntityUid uid, VowBearerComponent comp, ref MoveEvent args)
    {
        if (_pilgrims.TryGetValue(uid, out var p) && p.Watch is { Signal: false } &&
            !InReach(uid, p.Origin, 4))
            InterruptWatch(p);
    }

    private bool StartWatch(Pilgrim p, EntityUid site)
    {
        if (p.Carrying)
            return false;
        if (p.Stage == 2 && !HasDestination(_transform.GetMapCoordinates(site)))
        {
            Notice(p, Loc.GetString("nine-no-road"));
            return false;
        }
        StartLoad(p, site);
        p.Watch = new Watch(p);
        Notice(p, StepText(p));
        if (p.Stage == 2)
            InviteNearby(p, site, false);
        return true;
    }

    private void InterruptWatch(Pilgrim p)
    {
        DropLoad(p);
        ResetOathPrompt(p);
        Notice(p, Loc.GetString("nine-lost"));
    }

    private void EndWatch(Pilgrim p)
    {
        if (p.Watch is not { } watch)
            return;
        if (watch.Account != null)
        {
            if (Present(watch.Traveller))
                TellGuest(watch.Traveller, Loc.GetString("nine-watch-end"));
            ReleaseTraveller(watch);
        }
        p.Watch = null;
    }

    private void ReleaseTraveller(Watch watch)
    {
        _covered.Remove(watch.Traveller);
        watch.Account = null;
        watch.Traveller = default;
    }

    private bool CanJoinWatch(Watch watch, EntityUid guest, EntityUid site)
    {
        var p = watch.Guard;
        return !watch.Signal && watch.Account == null && p.Watch == watch && p.Stage == 2 &&
            p.Origin == site && Now < p.Started + Seconds(12) && CurrentVow(p.User) == p &&
            InReach(p.User, site, 4) && Reach(guest, site) && Account(guest) is { } id && id != p.Vow.Account &&
            !_evacuated.Contains(id) && !_arrivedTogether.Contains(id) &&
            !_covered.ContainsKey(guest) && !_covered.Values.Any(w => w.Account == id);
    }

    internal bool JoinWatch(Watch watch, EntityUid guest, EntityUid site)
    {
        if (!CanJoinWatch(watch, guest, site))
            return false;
        watch.Traveller = guest;
        watch.Account = Account(guest);
        watch.CoverUntil = Now + Seconds(90);
        _covered.Add(guest, watch);
        Notice(watch.Guard, Loc.GetString("nine-watch-taken", ("guest", GuestName(guest))));
        TellGuest(guest, Loc.GetString("nine-watch-go", ("guard", GuestName(watch.Guard.User))));
        GuidedShrine(guest, lead: watch.Guard);
        return true;
    }

    private bool StillTravelling(Watch watch) =>
        watch.Account is { } id && Living(watch.Traveller) && Account(watch.Traveller) == id &&
        !_evacuated.Contains(id);

    private bool CoverBlow(EntityUid guest, EntityUid attacker)
    {
        if (!_covered.TryGetValue(guest, out var watch) || watch.CoverUntil <= Now ||
            watch.Account is not { } id || !LegendFoe(attacker) || !StillTravelling(watch) ||
            CurrentVow(watch.Guard.User) != watch.Guard || !_savedOnRoad.Add(id))
            return false;
        TellGuest(guest, Loc.GetString("nine-watch-blocked"));
        Notice(watch.Guard, Loc.GetString("nine-watch-blocked-guard"));
        return true;
    }

    private void TickWatch(Pilgrim p, Watch watch)
    {
        if (!Present(p.Origin) || !watch.Signal && (!Eligible(p.Vow) || !InReach(p.User, p.Origin, 4)))
        {
            InterruptWatch(p);
            return;
        }
        if (p.Stage == 0)
        {
            if (Now >= p.Started + Seconds(20))
                CompleteDeed(p, p.Origin);
            return;
        }

        if (watch.Account != null && !StillTravelling(watch))
            ReleaseTraveller(watch);
        if (watch.Signal || Now < p.Started + Seconds(12))
            return;
        if (watch.Account != null && InReach(watch.Traveller, p.Origin, 6))
        {
            // A volunteer cannot indefinitely pin another player's trial.
            if (Now < p.Started + Seconds(30))
                return;
            TellGuest(watch.Traveller, Loc.GetString("nine-watch-missed"));
            ReleaseTraveller(watch);
        }
        watch.Signal = true;
        ResetOathPrompt(p);
        Notice(p, StepText(p));
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Imperial/Medieval/soft_bell_ding.ogg"), p.Origin);
        GuidedShrine(p.User);
    }

    private bool FinishWatch(Pilgrim p, EntityUid site)
    {
        if (p.Watch is not { Signal: true } watch || !Road(p, site))
            return false;
        if (watch.Account is { } id && StillTravelling(watch) &&
            _interaction.InRangeUnobstructed(site, watch.Traveller, 4f, overlapCheck: false) &&
            _arrivedTogether.Add(id))
        {
            SingleDressing(Transform(site).Coordinates);
            var text = Loc.GetString("nine-watch-pair");
            TellGuest(watch.Traveller, text);
            Notice(p, text);
        }
        return true;
    }
}
