using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Factions.Prototypes;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    private readonly Dictionary<ProtoId<MedievalFactionPrototype>, CampaignWard> _campaigns = new();

    private FactionReliefGoal? Assignment(EntityUid user)
    {
        if (!TryComp<MedievalFactionMemberComponent>(user, out var member))
            return null;
        var factions = EntityManager.System<MedievalFactionsSystem>();
        if (!factions.TryGetActiveFactionMember(user) || !factions.TryGetFactionDataContainer(out var data) ||
            !data.Value.Comp.Goals.TryGetValue(member.Faction, out var stages) ||
            stages.FirstOrDefault(g => g.Active)?.Completer is not FactionReliefGoal { Done: false } mission)
            return null;
        return mission;
    }

    private bool Available(Project p) => _projects.Contains(p) && Present(p.Center.EntityId);
    private bool RelayDestination(FactionReliefGoal m, Project p) => m.Site != p && Available(p);

    private int? NextStation(FactionReliefGoal m, Project p)
    {
        if (!Available(p) || m.Done || m.Step >= m.Pattern.Length || m.Deadline != default && Now >= m.Deadline)
            return null;
        if (m.Task == ReliefTask.Relay && m.Step == 1)
        {
            if (!_projects.Any(other => RelayDestination(m, other)))
                return 2;
            return p != m.Site ? 1 : null;
        }
        return m.Site == null || m.Site == p ? m.Pattern[m.Step] : null;
    }

    // A wrong signal is an allowed interaction, but must never be the suggested destination.
    private bool CanWorkAt(FactionReliefGoal m, Project p, int station) =>
        NextStation(m, p) is { } next && (m.Task == ReliefTask.Signal || station == next);

    private string Post(int index) => index == 1 ? Loc.GetString("campaign-route-center") : Station(index);

    private string AssignmentHint(FactionReliefGoal m)
    {
        if (m.Task == ReliefTask.Relay && m.Step == 1)
        {
            var places = _projects.Where(p => RelayDestination(m, p)).Select(Location).ToArray();
            return places.Length == 0 ? Loc.GetString("campaign-route-single") :
                Loc.GetString("campaign-route-relay", ("places", string.Join(" / ", places)));
        }

        var place = m.Site == null ? Loc.GetString("campaign-route-any") : Location(m.Site);
        var next = Post(m.Pattern[m.Step]);
        if (m.Task == ReliefTask.Signal)
            return Loc.GetString("campaign-route-signal", ("place", place), ("next", next),
                ("order", string.Join(" → ", m.Pattern.Select(Post))));
        if (m.Task == ReliefTask.Drill && m.Step > 0)
            return Loc.GetString("campaign-route-drill", ("place", place), ("next", next),
                ("seconds", Left(m.Deadline)));
        return Loc.GetString("campaign-route-step", ("place", place), ("next", next),
            ("step", m.Step + 1), ("total", m.Pattern.Length));
    }

    internal bool UpdateAssignment(ProtoId<MedievalFactionPrototype> faction, FactionGoalData stage, FactionReliefGoal m)
    {
        m.BaseDescription ??= stage.Desctiption;
        if (m.Done)
        {
            stage.Desctiption = m.BaseDescription + "\n" +
                Loc.GetString("campaign-route-delivered", ("place", Location(m.Site!)));
            return true;
        }

        if (m.Site != null && !Available(m.Site) || m.Deadline != default && Now >= m.Deadline)
            ResetAssignment(m);

        if (!_projects.Any(Available))
        {
            var hadDestinations = stage.CanRequestRoute;
            stage.RouteDestinations.Clear();
            // Give map initialization and the project placement retry a chance before replacing the stage.
            m.MissingSince ??= Now;
            if (Now - m.MissingSince.Value < Seconds(35))
                return hadDestinations;
            stage.Completer = new FactionFieldGoal
            {
                Faction = faction, Task = FactionFieldTask.Patrol, Distance = 16, PatrolSites = 2,
            };
            stage.Completer.Activate(EntityManager);
            stage.Desctiption = Loc.GetString("campaign-route-fallback");
            if (stage.Bonus is { Description.Length: > 0 } bonus)
                stage.Desctiption += "\n" + Loc.GetString(bonus.Description);
            if (stage.Campaign is { } pack)
                stage.Desctiption += "\n" + pack.Benefit();
            return true;
        }

        m.MissingSince = null;
        var destinations = _projects.Where(p => NextStation(m, p) != null)
            .ToDictionary(p => (int) p.Kind, Location);
        var changed = !stage.RouteDestinations.SequenceEqual(destinations);
        if (changed)
            stage.RouteDestinations = destinations;
        var locations = m.Site == null ? "\n" + string.Join(" / ", _projects.Where(Available).Select(Location)) : "";
        var description = m.BaseDescription + "\n" + AssignmentHint(m) + locations;
        if (stage.Desctiption == description)
            return changed;
        stage.Desctiption = description;
        return true;
    }

    private static void ResetAssignment(FactionReliefGoal m)
    {
        if (m.Site != null)
            m.Site.Revision++;
        m.Site = null;
        m.Step = 0;
        m.Deadline = default;
    }

    private bool WorkOnAssignment(Project p, int station, EntityUid user, RescueAction action, EntityUid? item)
    {
        var factions = EntityManager.System<MedievalFactionsSystem>();
        if (Assignment(user) is not { } m || !CanWorkAt(m, p, station) || !Reach(user, p.Boards[station]) ||
            !factions.TryGetFactionDataContainer(out var data))
            return false;

        if (m.Task == ReliefTask.Signal && station != m.Pattern[m.Step])
        {
            ResetAssignment(m);
            factions.UpdateGoals(data.Value);
            _popup.PopupEntity(Loc.GetString("campaign-route-retry"), user, user);
            return false;
        }

        if (m.Task == ReliefTask.Shoring && action == RescueAction.Campaign &&
            (item == null || Material(item.Value) is not (Supply.Planks or Supply.Stone) || !Spend(item.Value, 2)))
            return false;

        if (m.Task == ReliefTask.Drill && m.Step == 0)
            m.Deadline = Now + Seconds(45);
        m.Site = p;
        m.Done = ++m.Step == m.Pattern.Length;
        Changed(p, user);
        factions.UpdateGoals(data.Value);
        if (!m.Done)
            _popup.PopupEntity(AssignmentHint(m), user, user);
        return true;
    }

    private bool CompletedCampaign(EntityUid user) =>
        TryComp<MedievalFactionMemberComponent>(user, out var member) && _campaigns.ContainsKey(member.Faction);

    internal float CampaignWorkTime(EntityUid user) => CompletedCampaign(user) ? 0.8f : 1f;
    internal int SequenceSeconds(EntityUid user) => CompletedCampaign(user) ? 18 : 15;

    internal bool CampaignProtected(EntityUid user, Disaster kind)
    {
        if (!TryComp<MedievalFactionMemberComponent>(user, out var member) ||
            !_campaigns.TryGetValue(member.Faction, out var ward))
            return false;
        return ward switch
        {
            CampaignWard.Beacon => kind is Disaster.Night or Disaster.Flood,
            CampaignWard.Hearth => kind is Disaster.Ash or Disaster.Flood,
            CampaignWard.Grounding => kind is Disaster.Quake or Disaster.Storm,
            CampaignWard.Rampart => kind is Disaster.Quake or Disaster.Ash,
            CampaignWard.Vigil => kind is Disaster.Night or Disaster.Storm,
            CampaignWard.Tunnel => kind is Disaster.Night or Disaster.Quake,
            _ => false,
        };
    }

    internal void CompleteCampaign(ProtoId<MedievalFactionPrototype> faction, FactionGoalsPackPrototype pack,
        List<FactionGoalData> stages)
    {
        if (stages.Count == 0 || stages[^1].Campaign != pack ||
            stages.Any(g => !g.Completed) || !_campaigns.TryAdd(faction, pack.Ward))
            return;

        var mission = stages.Select(g => g.Completer).OfType<FactionReliefGoal>().FirstOrDefault();
        var project = mission?.Site;
        if (project == null || !Available(project))
            project = _projects.FirstOrDefault(Available);
        if (project == null)
            return;

        var giftKind = pack.Gift;
        // A tested Ark can still use a brace to prevent hull damage on the return voyage.
        if (giftKind == CampaignGift.Brace && (project.Reinforced || project.Kind == RescueKind.Grove))
            giftKind = CampaignGift.Berths;

        switch (giftKind)
        {
            case CampaignGift.Berths:
                project.ExtraSeats += 2;
                break;
            case CampaignGift.Brace:
                project.ExtraSeats++;
                project.Reinforced = true;
                break;
            case CampaignGift.Refuge:
                project.Reserve++;
                break;
            case CampaignGift.Stores:
                project.Supplies += 4;
                SpendCampaignStores(project);
                break;
            case CampaignGift.Relief:
                for (var i = -1; i <= 1; i++)
                {
                    Spawn("MedievalBeeHoneyBandage", project.Center.Offset(new Vector2(i, 1)));
                    Spawn("MedievalFoodBreadRye", project.Center.Offset(new Vector2(i, -1)));
                }
                break;
        }

        var gift = Loc.GetString("campaign-route-award", ("branch", Loc.GetString(pack.Name)),
            ("place", Location(project)), ("gift", Loc.GetString("campaign-gift-" + giftKind.ToString().ToLowerInvariant())));
        project.Gifts.Add(gift);
        project.Revision++;
        Announce(gift);
    }

    private void SpendCampaignStores(Project p)
    {
        if (p.Needs == null || p.Supplies == 0)
            return;
        // Credit scarce ingredients first. Do not lose the gift if the construction is already complete.
        foreach (var need in p.Needs.SelectMany(row => row).OrderByDescending(n =>
                     n.Material is Supply.Crystal or Supply.Metal or Supply.Rope or Supply.Coal))
        {
            var count = Math.Min(need.Remaining, p.Supplies);
            need.Remaining -= count;
            p.Supplies -= count;
        }
        while (p.Supplies > 0)
        {
            Spawn("MedievalBeeHoneyBandage", p.Center.Offset(Vector2.UnitX));
            p.Supplies--;
        }
    }
}
