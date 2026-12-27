using System.Linq;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class Supper(Pilgrim host, EntityUid site, EntityUid inn)
    {
        public readonly Pilgrim Host = host;
        public readonly EntityUid Site = site;
        public readonly EntityUid Inn = inn;
        public EntityUid Guest;
        public NetUserId? Account;
        public TimeSpan Until;
    }

    private sealed record LateMeal(NetUserId Donor, TimeSpan Until);

    private readonly Dictionary<EntityUid, List<LateMeal>> _lateMeals = new();
    private readonly Dictionary<EntityUid, TimeSpan> _supperWarmth = new();
    private readonly HashSet<NetUserId> _lateGuests = new();
    private readonly HashSet<NetUserId> _hosts = new();
    private readonly HashSet<NetUserId> _diners = new();
    private int _suppliedMeals;

    private void Nourish(EntityUid user, float amount)
    {
        if (TryComp<HungerComponent>(user, out var food))
        {
            var hunger = EntityManager.System<HungerSystem>();
            var room = food.Thresholds[HungerThreshold.Overfed] - 1 - hunger.GetHunger(food);
            if (room > 0)
                hunger.ModifyHunger(user, Math.Min(amount, room), food);
        }
        if (TryComp<ThirstComponent>(user, out var water))
        {
            var room = water.ThirstThresholds[ThirstThreshold.OverHydrated] - 1 - water.CurrentThirst;
            if (room > 0)
                EntityManager.System<ThirstSystem>().ModifyThirst(user, water, Math.Min(amount * 2, room));
        }
    }

    private bool SetTable(Pilgrim p, EntityUid site)
    {
        if (p.Carrying && !Road(p, site))
            return false;
        if (!p.Carrying && !HasDestination(_transform.GetMapCoordinates(site)) &&
            !People().Any(u => u != p.User && Reach(u, site) && DifferentTrade(p.User, u)))
        {
            Notice(p, Loc.GetString("nine-table-stranded"));
            return false;
        }
        var inn = _hands.GetActiveItem(p.User) is { } meal && TryComp<TavernMealComponent>(meal, out var dish)
            ? dish.Book : default;
        if (!Offer(p, Supply.Food))
            return false;
        if (!p.Carrying)
        {
            StartLoad(p, site);
            p.Table = new Supper(p, site, inn);
            Notice(p, StepText(p));
            InviteNearby(p, site, true);
        }
        else
        {
            p.Table = null;
            CompleteDeed(p, site);
        }
        return true;
    }

    private bool DifferentTrade(EntityUid host, EntityUid user) =>
        Occupation(host) is { } job && Occupation(user) is { } other && job != other;

    private bool SeatAvailable(Supper table, EntityUid user, EntityUid site)
    {
        var p = table.Host;
        return table.Site == site && p.Table == table && p.Stage == 0 && p.Carrying &&
            CurrentVow(p.User) == p && Reach(p.User, site) && Reach(user, site) &&
            Account(user) is { } id && id != p.Vow.Account && !_evacuated.Contains(id) &&
            DifferentTrade(p.User, user) &&
            !_pilgrims.Values.Any(v => v.Table?.Account == id && SharedCount(v.Table));
    }

    internal bool JoinTable(Supper table, EntityUid guest, EntityUid site)
    {
        if (!SeatAvailable(table, guest, site))
            return false;
        var p = table.Host;
        table.Guest = guest;
        table.Account = Account(guest);
        table.Until = Now + Seconds(30);
        Nourish(guest, 15);
        Nourish(p.User, 15);
        CompleteDeed(p, site);
        TellGuest(guest, GuestClue(table));
        return true;
    }

    private bool SharedCount(Supper table) =>
        table.Account is { } id && table.Host.Stage == 1 && table.Until > Now &&
        CurrentVow(table.Host.User) == table.Host && Reach(table.Host.User, table.Site) &&
        Reach(table.Guest, table.Site) && Account(table.Guest) == id && !_evacuated.Contains(id);

    private string GuestClue(Supper table) => Loc.GetString("nine-table-clue",
        ("host", GuestName(table.Host.User)), ("count", table.Host.Right), ("seconds", Left(table.Until)));

    private void TallySupper(Supper table)
    {
        var p = table.Host;
        if (!SharedCount(table) || table.Account is not { } guest || _hosts.Contains(p.Vow.Account) ||
            _diners.Contains(guest))
            return;
        _hosts.Add(p.Vow.Account);
        _diners.Add(guest);
        foreach (var user in new[] { p.User, table.Guest })
        {
            _supperWarmth[user] = Now + Seconds(90);
            TellGuest(user, Loc.GetString("nine-table-warm"));
        }
        if (_books.TryGetValue(table.Inn, out var book) && Present(table.Inn))
        {
            if (book.Record(guest, Now, sharedSupper: true))
            {
                book.Write(Loc.GetString("nine-table-news"));
                Notice(p, Loc.GetString("nine-table-rumour"));
            }
        }
    }

    private bool SupperWarm(EntityUid user, Disaster kind) =>
        kind is Disaster.Night or Disaster.Ash && _supperWarmth.GetValueOrDefault(user) > Now;

    private Need? FoodNeeded(EntityUid site) =>
        OnProject(site, out var project) ? Deficit(project!, Supply.Food) : null;

    private bool GiveMeal(Pilgrim p, EntityUid site, bool toProject)
    {
        var need = toProject ? FoodNeeded(site) : null;
        if (toProject && need == null || !Offer(p, Supply.Food))
            return false;
        if (need != null)
        {
            need.Remaining--;
            _suppliedMeals++;
            Notice(p, Loc.GetString("nine-table-stores"));
        }
        else
        {
            LeaveSupper(site, p.Vow.Account, Now + Seconds(600));
            Notice(p, Loc.GetString("nine-late-left"));
        }
        return true;
    }

    internal void LeaveSupper(EntityUid site, NetUserId donor, TimeSpan until)
    {
        if (!_lateMeals.TryGetValue(site, out var queue))
            _lateMeals.Add(site, queue = new List<LateMeal>());
        queue.Add(new LateMeal(donor, until));
    }

    private LateMeal? WaitingMeal(EntityUid site, EntityUid user) =>
        _lateMeals.TryGetValue(site, out var queue) && Account(user) is { } id &&
        !_evacuated.Contains(id) && !_lateGuests.Contains(id)
            ? queue.FirstOrDefault(m => m.Donor != id && m.Until > Now)
            : null;

    internal bool EatLate(EntityUid site, EntityUid user)
    {
        if (!Reach(user, site) || WaitingMeal(site, user) is not { } meal ||
            Account(user) is not { } id || !_lateMeals[site].Remove(meal))
            return false;
        _lateGuests.Add(id);
        Nourish(user, 30);
        _supperWarmth[user] = Now + Seconds(90);
        TellGuest(user, Loc.GetString("nine-late-fed"));
        return true;
    }

    private void TickSuppers()
    {
        foreach (var (site, queue) in _lateMeals.ToArray())
        {
            queue.RemoveAll(m => m.Until <= Now);
            if (!Present(site) || queue.Count == 0)
                _lateMeals.Remove(site);
        }
        foreach (var p in _pilgrims.Values)
        {
            if (p.Table is not { Account: not null } table || SharedCount(table))
                continue;
            p.Table = null;
            ResetOathPrompt(p);
            Notice(p, Loc.GetString("nine-table-alone"));
        }
    }
}
