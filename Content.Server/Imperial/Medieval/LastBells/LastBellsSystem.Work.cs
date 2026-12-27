using System.Linq;
using System.Numerics;
using Content.Server.Mind;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Roles.Jobs;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Stacks;
using Robust.Shared.Network;
using Robust.Shared.Utility;
using MaterialKind = Content.Server.Imperial.Medieval.LastBells.Supply;
using static Content.Shared.Imperial.Medieval.LastBells.RescueAction;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly JobSystem _job = default!;

    internal static Need[][] Bill(RescueKind kind, int population)
    {
        Need N(MaterialKind type, int count) => new(type, population <= 3 ? (count + 1) / 2 : count);
        return kind switch
        {
            RescueKind.Ark =>
            [
                [N(MaterialKind.Planks, 6)],
                [N(MaterialKind.Metal, 2), N(MaterialKind.Rope, 2), N(MaterialKind.Food, 4)],
                [N(MaterialKind.Planks, 6)],
            ],
            RescueKind.Sun =>
            [
                [N(MaterialKind.Metal, 2), N(MaterialKind.Planks, 3)],
                [N(MaterialKind.Crystal, 2), N(MaterialKind.Coal, 4)],
                [N(MaterialKind.Metal, 2), N(MaterialKind.Planks, 3)],
            ],
            RescueKind.City =>
            [
                [N(MaterialKind.Stone, 8), N(MaterialKind.Planks, 3)],
                [N(MaterialKind.Food, 4), N(MaterialKind.Metal, 2)],
                [N(MaterialKind.Stone, 8), N(MaterialKind.Rope, 2)],
            ],
            RescueKind.Gate =>
            [
                [N(MaterialKind.Stone, 4), N(MaterialKind.Crystal, 1)],
                [N(MaterialKind.Metal, 3), N(MaterialKind.Coal, 4)],
                [N(MaterialKind.Stone, 4), N(MaterialKind.Crystal, 1)],
            ],
            RescueKind.Grove =>
            [
                [N(MaterialKind.Planks, 4), N(MaterialKind.Stone, 3)],
                [N(MaterialKind.Crystal, 1), N(MaterialKind.Food, 3)],
                [N(MaterialKind.Planks, 4), N(MaterialKind.Rope, 2)],
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private bool Specialist(RescueKind kind, EntityUid user)
    {
        if (!_mind.TryGetMind(user, out var mind, out _) || !_job.MindTryGetJob(mind, out var job))
            return false;
        return kind switch
        {
            RescueKind.Ark => job.ID is "MedievalTrader" or "MedievalTraderN" or "MedievalLegionCourier" ||
                              job.ID.StartsWith("MedievalBlacksmith", StringComparison.Ordinal),
            RescueKind.City => job.ID is "MedievalMiner" or "MedievalMinerLeader" ||
                               job.ID.StartsWith("MedievalBlacksmith", StringComparison.Ordinal),
            RescueKind.Grove => job.ID is "MedievalChaplain" or "MedievalVillager" or "MedievalVillagerLeader" ||
                                job.ID.StartsWith("MedievalInnkeeper", StringComparison.Ordinal),
            _ => job.ID is "MedievalLegionMag" or "MedievalArchivist" or "MedievalWanderMag" ||
                 job.ID.StartsWith("MedievalCollegium", StringComparison.Ordinal),
        };
    }

    private MaterialKind? Material(EntityUid item)
    {
        if (!Present(item))
            return null;
        return (CompOrNull<StackComponent>(item)?.StackTypeId ?? MetaData(item).EntityPrototype?.ID) switch
        {
            "WoodPlank" => MaterialKind.Planks,
            "MedievalStone" or "MedievalStoneBrick" => MaterialKind.Stone,
            "MedievalCoal" => MaterialKind.Coal,
            "MedievalIronIngot" or "MedievalSteelIngot" => MaterialKind.Metal,
            "MedievalRope" => MaterialKind.Rope,
            "MedievalFireSerdolick" or "MedievalTopaz" => MaterialKind.Crystal,
            "MedievalFoodBreadRye" or "MedievalFoodBreadTinLoaf" or "MedievalFoodBreadBerry" or
                "MedievalFoodSausageCooked" or "MedievalFoodCheesePiece" or "MedievalFoodCheeseGoatPiece" => MaterialKind.Food,
            _ => null,
        };
    }

    private bool Spend(EntityUid item, int count)
    {
        if (!Present(item) || count < 1)
            return false;
        if (TryComp<StackComponent>(item, out var stack))
            return _stacks.Use(item, count, stack);
        if (count != 1)
            return false;
        QueueDel(item);
        return true;
    }

    private static Need? Deficit(Project p, MaterialKind? type) => p.Needs?.SelectMany(row => row)
        .FirstOrDefault(n => n.Material == type && n.Remaining > 0);

    private static Need? Rare(Project p, int station) => p.Needs?[station].FirstOrDefault(n =>
        n.Remaining > 0 && n.Material is MaterialKind.Crystal or MaterialKind.Metal or MaterialKind.Rope or MaterialKind.Coal);

    private Project? Destination(Project p, MaterialKind? type) => _projects.FirstOrDefault(other =>
        other != p && Present(other.Center.EntityId) && Deficit(other, type) != null);

    private bool Donate(Project p, EntityUid item)
    {
        if (Deficit(p, Material(item)) is not { } n)
            return false;
        var count = Math.Min(n.Remaining, CompOrNull<StackComponent>(item)?.Count ?? 1);
        if (!Spend(item, count))
            return false;
        n.Remaining -= count;
        return true;
    }

    private IEnumerable<RescueAction> Allowed(Project p, int station, EntityUid user, NetUserId account)
    {
        if (station >= CityWest)
        {
            foreach (var action in HallActions(p, station, user))
                yield return action;
            yield break;
        }

        var item = _hands.GetActiveItem(user);
        var type = item is { } held ? Material(held) : null;
        if (Assignment(user) is { } assignment && CanWorkAt(assignment, p, station))
        {
            if (assignment.Task != ReliefTask.Shoring || type is MaterialKind.Stone or MaterialKind.Planks &&
                CompOrNull<StackComponent>(item)?.Count >= 2)
                yield return Campaign;
            if (assignment.Task == ReliefTask.Shoring)
                yield return CampaignLabor;
        }
        if (_fallen && !p.Live && station != 1 && !p.Emergency.Contains(station))
            yield return Emergency;

        if (p.Needs == null)
        {
            if (station != 1 && !p.Surveyed.Contains(station))
                yield return Survey;
            if (station == 1 && p.Surveyed.Count == 2)
                yield return Plan;
            yield break;
        }

        if (p.Installed.Count != 3)
        {
            if (Deficit(p, type) != null)
                yield return RescueAction.Supply;
            if (Rare(p, station) != null)
                yield return Substitute;
            if (!p.Installed.Contains(station) && p.Needs[station].All(n => n.Remaining == 0))
                yield return Fit;
            yield break;
        }

        if (!p.Tested)
        {
            if (p.Fault == -1 && station == 1)
                yield return Trial;
            if (p.Fault >= 0)
                foreach (var test in TrialActions(p, station, user))
                    yield return test;
            yield break;
        }

        if (station == 1 && !_fallen && p.Kind == RescueKind.Gate && !p.Freight && Destination(p, type) != null)
            yield return Transfer;
        if (p.Kind == RescueKind.Gate && station == 1 && type == MaterialKind.Metal && !p.Reinforced && p.Step == 0)
            yield return WindCoil;
        if (p.Kind == RescueKind.Grove)
        {
            foreach (var action in GroveActions(p, station, user, account, item, type))
                yield return action;
            if (!p.Live)
                yield break;
        }
        if (!p.Live)
        {
            if (station != 1)
                yield break;
            if (p.Branch == -1)
            {
                yield return First;
                yield return Second;
            }
            else
            {
                if (p.Kind == RescueKind.Ark && !p.Bonus)
                    yield return Trial;
                yield return Launch;
            }
            yield break;
        }

        if (station == 1 && type is MaterialKind.Stone or MaterialKind.Planks &&
            CompOrNull<StackComponent>(item)?.Count >= 4 && p.Expansion < Math.Max(2, Headcount))
            yield return Expand;
        if (!_fallen)
            yield break;
        foreach (var action in RescueActions(p, station, user, account))
            yield return action;
    }

    private IEnumerable<RescueAction> TrialActions(Project p, int station, EntityUid user)
    {
        if (p.Kind is RescueKind.Ark or RescueKind.City)
        {
            if (p.TrialUntil <= Now)
            {
                if (station == 2 - p.Fault)
                    yield return p.Kind == RescueKind.Ark ? Load : Brace;
            }
            else if (p.Fault == station && (p.Kind == RescueKind.City || p.Carrier == user))
                yield return Correct;
            yield break;
        }

        if (p.Kind == RescueKind.Gate && !p.Gate.Probed)
        {
            if (station == 2 - p.Fault)
                yield return Probe;
            yield break;
        }

        if (p.Fault != station)
            yield break;
        switch (p.Kind)
        {
            case RescueKind.Sun:
                yield return TurnWest;
                yield return TurnEast;
                break;
            case RescueKind.Gate:
                yield return Star;
                yield return Flame;
                yield return Wave;
                break;
            default:
                yield return Correct;
                break;
        }
    }

    private static int Duration(RescueAction action) => action switch
    {
        Survey => 8, Plan => 6, Substitute => 28, Fit => 14, Trial => 10, Correct => 12,
        Launch => 5, Emergency => 3, Maintain => 4, Sift => 25, Load => 3, Brace => 4,
        Probe => 3, Ground => 4, WitnessStone or WitnessTable or WitnessRelic => 6,
        Caulk => 6, Refit => 18, Rig => 6, _ => 0,
    };

    private async void StartWork(Project p, int station, EntityUid user, RescueAction action, NetUserId account)
    {
        if (!_working.Add(user))
            return;
        try
        {
            var assignment = action is Campaign or CampaignLabor ? Assignment(user) : null;
            var step = assignment?.Step;
            var seconds = action switch
            {
                CampaignLabor => 26,
                Campaign when assignment?.Task == ReliefTask.Aid => 10,
                Campaign when assignment?.Task == ReliefTask.Watch => 25,
                Substitute when CurrentVow(user)?.Blessing == true => 3,
                _ => Duration(action),
            };
            if (seconds > 0)
            {
                var target = station < CityWest ? p.Boards[station] : p.Hall!.Board(station);
                var duration = assignment != null ? seconds :
                    seconds * (Specialist(p.Kind, user) ? 0.65f : 1f) * CampaignWorkTime(user);
                var work = new DoAfterArgs(EntityManager, user, duration,
                    new AwaitedDoAfterEvent(), null, target)
                {
                    NeedHand = true,
                    BreakOnMove = true,
                    BreakOnDamage = true,
                };
                if (await _doAfter.WaitDoAfter(work) != DoAfterStatus.Finished || !Reach(user, target) ||
                    assignment != null && (assignment != Assignment(user) || step != assignment.Step) ||
                    !_boards.TryGetValue(target, out var current) || current.Project != p ||
                    !_players.TryGetSessionByEntity(user, out var session) || session.UserId != account)
                    return;
            }

            ApplyWork(p, station, user, action, account);
        }
        finally
        {
            _working.Remove(user);
        }
    }

    internal bool ApplyWork(Project p, int station, EntityUid user, RescueAction action, NetUserId account)
    {
        if (!Allowed(p, station, user, account).Contains(action))
            return false;
        var item = _hands.GetActiveItem(user);
        switch (action)
        {
            case Campaign or CampaignLabor:
                return WorkOnAssignment(p, station, user, action, item);
            case Descend or Ascend:
                return TravelCity(p, user, action == Descend);
            case Sow or Sift:
                if (action == Sow && (item == null || !Spend(item.Value, 1)))
                    return false;
                p.Crop = Sowing.Planted;
                MarkCrop(p);
                _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", user);
                break;
            case Survey:
                p.Surveyed.Add(station);
                break;
            case Plan:
                p.Needs = Bill(p.Kind, People().Count());
                SpendCampaignStores(p);
                break;
            case RescueAction.Supply:
                if (item == null || !Donate(p, item.Value))
                    return false;
                break;
            case Substitute:
                Rare(p, station)!.Remaining--;
                if (CurrentVow(user) is { } worker)
                    worker.Blessing = false;
                break;
            case Fit:
                p.Installed.Add(station);
                p.Parts[station] = Spawn($"MedievalRescue{p.Kind}{station}", p.At(station).Offset(Vector2.UnitY));
                break;
            case Trial:
                if (p.Tested)
                    p.Bonus = true;
                else
                {
                    p.Fault = _random.Next(2) * 2;
                    p.Reading = _random.Next(p.Kind == RescueKind.Gate ? 3 : 2);
                }
                break;
            case Probe:
                p.Gate.Probed = true;
                p.Gate.FreightSide = station;
                break;
            case WindCoil:
                if (item == null || !Spend(item.Value, 1))
                    return false;
                p.Reinforced = true;
                break;
            case WitnessStone or WitnessTable or WitnessRelic:
                SealPledge(p, station, user);
                break;
            case Load or Brace:
                p.Carrier = user;
                p.TrialUntil = Now + Seconds(45);
                break;
            case TurnWest or TurnEast or Star or Flame or Wave or Correct:
                if (action != Correct && (int) action - (int) (p.Kind == RescueKind.Sun ? TurnWest : Star) != p.Reading)
                {
                    // A missed adjustment never consumes parts. The exit beacon changes after a bad pulse.
                    var saved = p.Reinforced;
                    if (saved)
                        p.Reinforced = false;
                    else if (p.Kind == RescueKind.Gate)
                    {
                        p.Gate.Probed = false;
                        p.Reading = (p.Reading + _random.Next(1, 3)) % 3;
                    }
                    p.Revision++;
                    GuideStation(p);
                    _popup.PopupEntity(saved && p.Kind == RescueKind.Gate
                        ? Loc.GetString("rescue-gate-stable") : ProjectText(p, "-retry"), user, user);
                    return false;
                }

                p.Carrier = default;
                p.TrialUntil = default;
                p.Tested = true;
                p.Fault = -1;
                if (!_fallen)
                    TrialReward(p);
                break;
            case First or Second or Third:
                var choice = (int) action - (int) First;
                if (p.Kind == RescueKind.Grove)
                {
                    if (item == null || !Spend(item.Value, 1))
                        return false;
                    p.Grove.Gifts.Add(new Pledge((Offering) choice, account, FormattedMessage.EscapeText(MetaData(user).EntityName),
                        Now + Seconds(60)));
                }
                else
                    p.Branch = choice;
                break;
            case Launch:
                p.Live = true;
                ResetMirrors(p);
                p.Next = p.Transport ? Now : Now + Seconds(90);
                UpdateLights(p);
                Announce(Loc.GetString(p.Kind == RescueKind.Grove && !Outer(p)
                    ? "rescue-grove-start" : "rescue-ready", ("place", Location(p))));
                break;
            case Transfer:
                if (item == null || Destination(p, Material(item.Value)) is not { } other || !Donate(other, item.Value))
                    return false;
                p.Freight = true;
                Changed(other, user);
                break;
            case Expand:
                if (item == null || !Spend(item.Value, 4))
                    return false;
                p.Expansion += 2;
                break;
            case Emergency:
                p.Emergency.Add(station);
                if (p.EmergencyOpen)
                {
                    UpdateLights(p);
                    Announce(Loc.GetString("rescue-small", ("place", Location(p))));
                }
                break;
            default:
                return RunRescueAction(p, station, user, action);
        }

        ProjectCredit(user, p, action);
        Changed(p, user);
        return true;
    }

    private void TrialReward(Project p)
    {
        if (p.Kind == RescueKind.Ark)
        {
            Spawn("MedievalRope", p.Center.Offset(Vector2.UnitX));
            Spawn("MedievalFoodBreadRye", p.Center.Offset(-Vector2.UnitX));
        }
        if (p.Kind == RescueKind.Grove)
        {
            foreach (var dir in Directions)
                Spawn("MedievalFoodBreadBerry", p.Center.Offset(dir));
        }
        if (p.Kind == RescueKind.City)
            Spawn("MedievalBeeHoneyBandage", p.Center.Offset(Vector2.UnitX));
        UpdateLights(p);
    }
}
