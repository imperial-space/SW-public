using System.Linq;
using Content.Server.GameTicking;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<NetUserId, TimeSpan> _lastInvitation = new();

    private string GuestName(EntityUid user) => Present(user) ?
        FormattedMessage.EscapeText(MetaData(user).EntityName) : Loc.GetString("nine-guest-gone");

    private void InviteNearby(Pilgrim p, EntityUid site, bool table)
    {
        if (_lastInvitation.GetValueOrDefault(p.Vow.Account) > Now)
            return;
        _lastInvitation[p.Vow.Account] = Now + Seconds(30);
        foreach (var other in People())
        {
            if (other == p.User || !InReach(other, site, 6) ||
                !_interaction.InRangeUnobstructed(site, other, 6, overlapCheck: false) ||
                table && !DifferentTrade(p.User, other))
                continue;
            _popup.PopupEntity(Loc.GetString(table ? "nine-table-call" : "nine-watch-call",
                ("name", GuestName(p.User))), site, other);
        }
    }

    private void TellGuest(EntityUid user, string text)
    {
        if (_players.TryGetSessionByEntity(user, out var session))
            _messages.DispatchServerMessage(session, text);
    }

    private void ClearGatherings()
    {
        _lastInvitation.Clear();
        _covered.Clear();
        _savedOnRoad.Clear();
        _arrivedTogether.Clear();
        _lateMeals.Clear();
        _supperWarmth.Clear();
        _hosts.Clear();
        _diners.Clear();
        _lateGuests.Clear();
        _suppliedMeals = 0;
    }

    private void GatheringSummary(RoundEndTextAppendEvent args)
    {
        if (_arrivedTogether.Count + _savedOnRoad.Count + _hosts.Count + _lateGuests.Count + _suppliedMeals == 0)
            return;
        args.AddLine(Loc.GetString("nine-gatherings", ("pairs", _arrivedTogether.Count),
            ("hits", _savedOnRoad.Count), ("tables", _hosts.Count),
            ("late", _lateGuests.Count), ("stores", _suppliedMeals)));
    }

    // Only the server holds the identities. A button from an old window cannot accept a
    // different person's invitation after the previous host has left.
    private void RefreshInvitations(EntityUid user, ShrineView view)
    {
        if (view.Prompt != null)
            return;
        var site = view.Shrine;
        var watch = _pilgrims.Values.Select(p => p.Watch).OfType<Watch>().FirstOrDefault(w => CanJoinWatch(w, user, site));
        var table = _pilgrims.Values.Select(p => p.Table).OfType<Supper>().FirstOrDefault(t => SeatAvailable(t, user, site));
        var late = WaitingMeal(site, user);
        if (view.Guard == watch && view.Table == table && view.Late == late)
            return;
        view.Guard = watch;
        view.Table = table;
        view.Late = late;
        view.Version++;
    }

    private IEnumerable<ShrineInvitation> Invitations(EntityUid user, ShrineView view)
    {
        if (_covered.TryGetValue(user, out var cover) && StillTravelling(cover))
        {
            var protectedFor = cover.Account is { } id && !_savedOnRoad.Contains(id) ? Left(cover.CoverUntil) : 0;
            var instruction = Loc.GetString(Road(cover.Guard, view.Shrine) ? "nine-watch-arrive" : "nine-watch-leave",
                ("name", GuestName(cover.Guard.User)));
            var block = protectedFor > 0 ? Loc.GetString("nine-watch-cover", ("seconds", protectedFor)) :
                Loc.GetString("nine-watch-spent");
            yield return new ShrineInvitation(instruction + " " + block, null);
        }
        foreach (var p in _pilgrims.Values)
            if (p.Table is { } active && active.Guest == user && active.Site == view.Shrine && SharedCount(active))
                yield return new ShrineInvitation(GuestClue(active), null);
        if (view.Prompt != null)
            yield break;
        if (view.Guard is { } watch)
            yield return new ShrineInvitation(Loc.GetString("nine-watch-invite", ("guard", GuestName(watch.Guard.User)),
                    ("seconds", Left(watch.Guard.Started + Seconds(12)))),
                new ShrineOption(ShrineAction.JoinGuard, Loc.GetString("nine-watch-join")));
        if (view.Table is { } table)
            yield return new ShrineInvitation(Loc.GetString("nine-table-invite", ("host", GuestName(table.Host.User))),
                new ShrineOption(ShrineAction.JoinTable, Loc.GetString("nine-table-join")));
        if (view.Late is { } meal)
            yield return new ShrineInvitation(Loc.GetString("nine-late-invite", ("seconds", Left(meal.Until))),
                new ShrineOption(ShrineAction.EatLate, Loc.GetString("nine-late-eat")));
    }
}
