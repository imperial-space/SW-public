using System.Linq;
using Content.Server.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Mine;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem
{
    private const DeepMineUiKey Key = DeepMineUiKey.Board;
    private string LevelName(int depth) => Loc.GetString(Levels[depth]);
    private string OreName(int ore) => Loc.GetString(Ores[ore]);
    private string PlaceName(int place) => Loc.GetString(Destinations[place]);

    private static readonly string[] Levels = ["deep-mine-level-surface", "deep-mine-level-drifts", "deep-mine-level-seams",
        "deep-mine-level-river", "deep-mine-level-vault", "deep-mine-level-chasm"];
    private static readonly string[] Ores = ["deep-mine-ore-stone", "deep-mine-ore-iron", "deep-mine-ore-coal", "deep-mine-ore-silver", "deep-mine-ore-gold",
        "deep-mine-ore-topaz", "deep-mine-ore-carnelian", "deep-mine-ore-adamantine", "deep-mine-ore-astrolite"];
    private static readonly string[] Boons = ["deep-mine-boon-seam", "deep-mine-boon-timber", "deep-mine-boon-echo",
        "deep-mine-boon-rails", "deep-mine-boon-moss", "deep-mine-boon-journal"];
    private static readonly string[] Threats = ["deep-mine-threat-gas", "deep-mine-threat-hollow", "deep-mine-threat-water",
        "deep-mine-threat-ants", "deep-mine-threat-web", "deep-mine-threat-false-echo",
        "deep-mine-threat-shock", "deep-mine-threat-heat"];
    private static readonly string[] Destinations = ["deep-mine-place-forge", "deep-mine-place-warehouse", "deep-mine-place-gates",
        "deep-mine-place-village", "deep-mine-place-legion", "deep-mine-place-collegium"];
    private static readonly int[] Quantities = [1, 4, 8, 12, 20, 30];
    private static readonly (char Icon, string Key)[] Signs = [('o', "deep-mine-sign-ore"), ('x', "deep-mine-sign-risk"),
        ('^', "deep-mine-sign-exit"), ('!', "deep-mine-sign-help")];

    private sealed class View(EntityUid board, int depth)
    {
        public readonly EntityUid Board = board;
        public int Selected = depth;
        public int Ore = 1, Quantity = 2, Destination;
        public TimeSpan Throttle;
    }

    private sealed class Order(int number, int ore, int count, int destination)
    {
        public readonly int Id = number;
        public readonly int Ore = ore;
        public readonly int Count = count;
        public readonly int Destination = destination;
        public int Held;
        public string Taken = "";
    }

    private void OpenBoard(Entity<DeepMineBoardComponent> board, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !Reach(args.User, board.Owner))
            return;
        args.Handled = true;
        ShowBoard(board, args.User);
    }

    private void ShowBoard(Entity<DeepMineBoardComponent> board, EntityUid user)
    {
        FindEntrance();
        if (!_ui.IsUiOpen(board.Owner, Key, user) && !_ui.TryOpenUi(board.Owner, Key, user))
            return;
        var view = new View(board.Owner, board.Comp.Depth);
        _shift.Readers[user] = view;
        Render(user, view);
    }

    private void OnCommand(Entity<DeepMineBoardComponent> board, ref MineCommand args)
    {
        var user = args.Actor;
        if (!_shift.Readers.TryGetValue(user, out var view) || view.Board != board.Owner || view.Throttle > Now ||
            !_ui.IsUiOpen(board.Owner, Key, user) || !Reach(user, board.Owner))
            return;
        view.Throttle = Now + Sec(0.15);
        var n = args.Value;
        var depth = board.Comp.Depth;
        var l = _shift.Levels.GetValueOrDefault(depth);
        var lift = _shift.Lift;
        switch (args.Action)
        {
            case MineAction.Ready: break;
            case MineAction.Select when n >= 0 && n <= Math.Min(5, _shift.Open + 1):
                view.Selected = n;
                break;
            case MineAction.Walk:
            case MineAction.Ride:
                Travel(user, depth, n, args.Action == MineAction.Walk);
                break;
            case MineAction.Call:
                if (lift.Floor != depth && lift.Target != depth && !lift.Queue.Contains(depth))
                    lift.Queue.Enqueue(depth);
                break;
            case MineAction.Repair: Repair(board.Owner, user); break;
            case MineAction.Recover when l != null && Miner(user): Recover(l, n); break;
            case MineAction.Ring: TurnRing(board.Owner, n); break;
            case MineAction.Mark when l != null && n >= 0 && n < Signs.Length && (Miner(user) || n == 3):
                Mark(l, user, Signs[n].Icon);
                break;
            case MineAction.Bind when Miner(user):
                if (FieldKit(user) is { } goal)
                {
                    goal.Origin = _transform.GetMapCoordinates(board.Owner);
                    Say(user, Loc.GetString("deep-mine-route-start",
                        ("level", LevelName(depth)), ("distance", goal.Distance)));
                }
                break;
            case MineAction.Material when Chief(user): view.Ore = (view.Ore + 1) % Loot.Length; break;
            case MineAction.Quantity when Chief(user): view.Quantity = (view.Quantity + 1) % Quantities.Length; break;
            case MineAction.Place when Chief(user): view.Destination = (view.Destination + 1) % Destinations.Length; break;
            case MineAction.Post when Chief(user) && _shift.Orders.Count < 3:
                _shift.Orders.Add(new Order(++_shift.Number, view.Ore, Quantities[view.Quantity], view.Destination));
                News(Loc.GetString("deep-mine-order-posted", ("id", _shift.Number), ("ore", OreName(view.Ore)),
                    ("count", Quantities[view.Quantity]), ("place", PlaceName(view.Destination))));
                break;
            case MineAction.Suggest when depth == 5: Propose(user, n); break;
            case MineAction.Confirm: Confirm(user, n); break;
            case MineAction.Vote when Miner(user) && n is >= 0 and < 3 && _shift.Heart.Proposal >= 0 &&
                                      _shift.Heart.Choice < 0 && Now >= _shift.Heart.Vote && Now < _shift.Heart.End:
                _shift.Heart.Votes[user] = n;
                break;
            default:
                if (Miner(user) && _shift.Orders.FirstOrDefault(o => o.Id == n) is { } order)
                    Cargo(order, user, board.Owner, depth, args.Action);
                break;
        }
        if (_ui.IsUiOpen(board.Owner, Key, user))
            Render(user, view);
    }

    internal int[] DiscoveredRunes() => !_shift.Levels.TryGetValue(4, out var l)
        ? []
        : l.Pattern.Select((n, i) => l.Found.Contains(i) ? n : -1).ToArray();

    internal void TurnRing(EntityUid board, int index)
    {
        if (_shift.Open != 4 || index is < 0 or > 2 || !_shift.Levels.TryGetValue(4, out var l) ||
            board != l.Board || l.Found.Count != 3)
            return;
        l.Progress = l.Pattern[l.Progress] == index ? l.Progress + 1 : 0;
        Sound(board, l.Progress == 0 ? "wooden-hit" : "craft_iron");
        if (l.Progress == 3)
            Unlock(5);
    }

    private FactionFieldGoal? FieldKit(EntityUid user)
    {
        foreach (var held in _hands.EnumerateHeld(user))
            if (TryComp<FactionFieldKitComponent>(held, out var kit) &&
                kit.Goal is { Done: false, ReturnDeadline: null, PatrolPoints.Count: 0 } g && g.Faction == "Miner" &&
                g.Task is FactionFieldTask.Patrol or FactionFieldTask.Recon && g.Kit == held)
                return g;
        return null;
    }

    private void Cargo(Order order, EntityUid user, EntityUid board, int depth, MineAction action)
    {
        switch (action)
        {
            case MineAction.Claim:
                order.Taken = Loc.GetString("deep-mine-order-taken",
                    ("name", MetaData(user).EntityName), ("level", LevelName(depth)));
                break;
            case MineAction.Cancel when Chief(user) && order.Held == 0:
                _shift.Orders.Remove(order);
                break;
            case MineAction.Store when depth == 0 && order.Held < order.Count:
                if (_hands.GetActiveItem(user) is not { } item ||
                    MetaData(item).EntityPrototype?.ID != Loot[order.Ore] &&
                    !(TryComp<StackComponent>(item, out var s) && s.StackTypeId == (order.Ore == 1 ? "SteelOre" : Loot[order.Ore])))
                {
                    Say(user, Loc.GetString("deep-mine-order-hold"));
                    return;
                }
                var amount = Math.Min(order.Count - order.Held, TryComp<StackComponent>(item, out var stack) ? stack.Count : 1);
                if (amount > 0 && Spend(item, amount))
                    order.Held += amount;
                break;
            case MineAction.Withdraw when depth == 0 && order.Held > 0:
            case MineAction.Ship when depth == 0 && order.Held == order.Count:
                Drop(Loot[order.Ore], Transform(board).Coordinates, order.Held);
                order.Held = 0;
                if (action == MineAction.Ship)
                {
                    _shift.Orders.Remove(order);
                    News(Loc.GetString("deep-mine-order-shipped", ("id", order.Id),
                        ("place", PlaceName(order.Destination))));
                }
                break;
        }
    }

    private void Mark(Level l, EntityUid user, char icon)
    {
        var p = Cell(user);
        if (l.Marks.TryGetValue(p, out var old) && old.Icon == '!' && old.Until > Now)
            return;
        l.Marks[p] = (icon, Now + Sec(icon == '!' ? 45 : 600));
        if (icon == '!')
            News(Loc.GetString("deep-mine-distress", ("level", LevelName(l.Depth)),
                ("side", SideName(MinePlan.Side(p))), ("x", p.X), ("y", p.Y)));
        else
            Say(user, Loc.GetString("deep-mine-marked"));
    }

    private void Explore()
    {
        var count = Crew().Count();
        foreach (var uid in Crew())
        {
            if (Below(uid) is not { } l)
                continue;
            var center = Cell(uid);
            for (var x = -5; x <= 5; x++)
            for (var y = -5; y <= 5; y++)
            {
                var p = center + new Vector2i(x, y);
                if (!l.Plan.Floor.Contains(p))
                    continue;
                var w = l.Wings[MinePlan.Side(p)];
                w.Fog.Add(p);
                if (Math.Abs(center.X) < 5 || MinePlan.Side(p) != MinePlan.Side(center))
                    continue;
                w.Explored = Now;
                if (w.GuardCount == 0)
                    w.GuardCount = count <= 1 ? 1 : count <= 3 ? 2 : 3;
            }
        }
    }

    private static Vector2i? SurveyVein(Level l, int side) => l.Rocks.Keys
        .Where(p => MinePlan.Side(p) == side && l.Plan.Deposits[p] != MineOre.Stone)
        .OrderByDescending(p => l.Plan.Deposits[p]).Select(p => (Vector2i?) p).FirstOrDefault();

    private string[] Chart(Level l)
    {
        var grid = Enumerable.Range(0, 41).Select(_ => new string(' ', 99).ToCharArray()).ToArray();
        void Paint(Vector2i p, char c)
        {
            if (Math.Abs(p.X) <= 49 && p.Y is >= -16 and <= 24)
                grid[24 - p.Y][49 + p.X] = c;
        }
        for (var i = 0; i < 2; i++)
        {
            var w = l.Wings[i];
            foreach (var p in w.Fog)
                Paint(p, l.Debris.ContainsKey(p) ? 'x' : l.Rocks.ContainsKey(p) ? '#' :
                    l.Supports.Contains(p) ? '+' : l.Plan.Road.Contains(p) ? '=' : '.');
            if (w.Explored != default && l.Plan.Risks[i].Count > 0)
                Paint(w.Zone, 'x');
            if (w.Stress >= 80)
                Paint(w.Last, '!');
            var veins = l.Rocks.Keys.Where(p => MinePlan.Side(p) == i && l.Plan.Deposits[p] > MineOre.Stone);
            if (w.Journal && SurveyVein(l, i) is { } target)
                Paint(target, 'o');
            if (l.Echo > Now || w.Reveal > Now)
                foreach (var p in veins.Where(p => l.Plan.Deposits[p] >= (w.Reveal > Now ? MineOre.Silver : MineOre.Topaz)))
                    Paint(p, 'o');
            if (w.Fog.Contains(l.Plan.SideRooms[i]))
                Paint(l.Plan.SideRooms[i], '^');
        }
        Paint(default, '^');
        foreach (var (p, mark) in l.Marks)
            Paint(p, mark.Icon);
        return grid.Select(row => new string(row)).ToArray();
    }

    private string WingInfo(Level l, int i)
    {
        var w = l.Wings[i];
        var risks = l.Plan.Risks[i].Select(r => Loc.GetString(Threats[(int) r])).ToArray();
        var primary = MinePlan.Primary[l.Depth];
        var rich = l.Plan.Deposits.Count(kv => MinePlan.Side(kv.Key) == i && kv.Value == primary) >
            MinePlan.Budget(l.Depth)[(int) primary] / 2;
        var seen = w.Explored == default ? Loc.GetString("deep-mine-unsurveyed") :
            Loc.GetString("deep-mine-survey-age", ("seconds", (int) (Now - w.Explored).TotalSeconds));
        var stress = w.Collapse > Now
            ? Loc.GetString("deep-mine-stress-collapse", ("seconds", Left(w.Collapse)))
            : Loc.GetString(w.Stress >= 80 ? "deep-mine-stress-retreat" :
                w.Stress >= 60 ? "deep-mine-stress-cracking" : "deep-mine-stress-stable");
        var hazards = risks.Length == 0 ? Loc.GetString("deep-mine-safe") : string.Join(" / ", risks);
        var status = w.Vent ? "deep-mine-wing-vented" : w.GasUntil > Now ? "deep-mine-wing-gas" :
            w.Ground ? "deep-mine-wing-grounded" : null;
        if (status != null)
            hazards = Loc.GetString("deep-mine-wing-status", ("risks", hazards), ("status", Loc.GetString(status)));

        var lines = new List<string>
        {
            Loc.GetString("deep-mine-wing-boon", ("side", SideName(i)),
                ("boon", Loc.GetString(Boons[(int) l.Plan.Benefits[i]]))),
            Loc.GetString(rich ? "deep-mine-wing-rich" : "deep-mine-wing-poor", ("ore", OreName((int) primary))),
            hazards,
            Loc.GetString("deep-mine-wing-stress", ("value", w.Stress), ("stress", stress)),
            Loc.GetString("deep-mine-wing-survey", ("seen", seen)),
        };
        if (w.Journal && SurveyVein(l, i) is { } ore)
            lines.Add(Loc.GetString("deep-mine-wing-journal",
                ("ore", OreName((int) l.Plan.Deposits[ore])), ("x", ore.X), ("y", ore.Y)));
        if (w.Explored != default && l.Plan.Benefits[i] == MineBoon.Rails)
            lines.Add(Loc.GetString(l.Debris.Keys.Any(p => l.Plan.Road.Contains(p) && MinePlan.Side(p) == i)
                ? "deep-mine-rails-blocked" : "deep-mine-rails-clear"));
        return string.Join('\n', lines);
    }

    private string RuneSequence()
    {
        var runes = DiscoveredRunes();
        string Name(int i) => Loc.GetString(runes[i] >= 0 ? Runes[runes[i]] : "deep-mine-rune-unknown");
        return Loc.GetString("deep-mine-rune-sequence", ("first", Name(0)), ("second", Name(1)), ("third", Name(2)));
    }

    private string Mission(Level? l)
    {
        if (l == null)
            return Loc.GetString("deep-mine-mission-surface");
        if (l.Depth < _shift.Open)
            return Loc.GetString("deep-mine-mission-open");
        return l.Depth switch
        {
            1 => Loc.GetString("deep-mine-mission-capstan"),
            2 => Loc.GetString("deep-mine-mission-weights", ("count", l.Found.Count)),
            3 => Loc.GetString("deep-mine-mission-sluice",
                ("count", l.Supports.Count(p => Dist(p, default) <= 5)),
                ("status", l.River < 0 ? Loc.GetString("deep-mine-sluice-closed") :
                    Loc.GetString("deep-mine-sluice-flow", ("side", SideName(l.River)), ("seconds", Left(l.Divert))))),
            4 => Loc.GetString("deep-mine-mission-runes",
                ("runes", RuneSequence()),
                ("progress", l.Progress)),
            _ => Loc.GetString("deep-mine-mission-heart", ("count", l.Found.Count)),
        };
    }

    private void Render(EntityUid user, View view)
    {
        var miner = Miner(user);
        var depth = Comp<DeepMineBoardComponent>(view.Board).Depth;
        var sel = view.Selected;
        var level = _shift.Levels.GetValueOrDefault(sel);
        var here = _shift.Levels.GetValueOrDefault(depth);
        var lift = _shift.Lift;
        var controls = new List<MineButton[]>();
        var status = lift.Broken ? Loc.GetString("deep-mine-lift-broken") :
            lift.Target >= 0 ? Loc.GetString("deep-mine-lift-moving", ("level", LevelName(lift.Target)),
                ("seconds", Left(lift.Arrival)), ("passengers", lift.Party.Count)) :
            lift.Cool > Now && _shift.Evacuate <= Now ? Loc.GetString("deep-mine-lift-rest",
                ("level", LevelName(lift.Floor)), ("seconds", Left(lift.Cool))) : LevelName(lift.Floor);
        var info = new List<string>
        {
            Loc.GetString("deep-mine-station", ("level", LevelName(depth)), ("status", status)),
            Mission(here),
        };
        if (_shift.News != "")
            info.Add(_shift.News);
        if (_shift.Event is { } e)
            info.Add(Loc.GetString("deep-mine-incident-timer", ("level", LevelName(e.Level.Depth)),
                ("side", SideName(e.Side)), ("title", e.Title), ("seconds", Left(e.End))));
        if (sel > 0 && level == null && miner)
        {
            var budget = MinePlan.Budget(sel);
            var ores = Enumerable.Range(1, Loot.Length - 1).Where(n => budget[n] > 0)
                .OrderByDescending(n => budget[n]).Take(4)
                .Select(n => Loc.GetString("deep-mine-ore-share", ("ore", OreName(n)), ("percent", budget[n])));
            info.Add(Loc.GetString("deep-mine-forecast", ("ores", string.Join("   ", ores))));
        }
        if (level != null && miner && (level.Echo > Now || level.Wings.Any(w => w.Reveal > Now)))
            info.Add(Loc.GetString("deep-mine-echo-active"));
        if (_shift.Evacuate > Now)
            info.Add(Loc.GetString("deep-mine-evacuation", ("seconds", Left(_shift.Evacuate))));
        if (miner && _shift.Brace > Now)
            info.Add(Loc.GetString("deep-mine-braced", ("seconds", Left(_shift.Brace))));
        var travel = new List<MineButton>();
        if (depth > 0)
            travel.Add(new(Loc.GetString("deep-mine-stairs-up"), MineAction.Walk, depth - 1));
        if (depth < _shift.Open)
            travel.Add(new(Loc.GetString("deep-mine-stairs-down"), MineAction.Walk, depth + 1));
        if (lift.Broken)
            travel.Add(new(Loc.GetString("deep-mine-repair"), MineAction.Repair));
        else if (lift.Floor != depth)
            travel.Add(new(lift.Queue.Contains(depth) ? Loc.GetString("deep-mine-queued") : Loc.GetString("deep-mine-call-lift"), MineAction.Call));
        else if (sel != depth && sel <= _shift.Open && lift.Target < 0 &&
                 (lift.Cool <= Now || _shift.Evacuate > Now))
            travel.Add(new(Loc.GetString("deep-mine-ride", ("level", LevelName(sel))), MineAction.Ride, sel));
        else if (lift.Start > Now && lift.Target >= 0 && !lift.Party.Contains(user))
            travel.Add(new(Loc.GetString("deep-mine-board-lift"), MineAction.Ride, lift.Target));
        if (lift.Party.Contains(user))
            info.Add(Loc.GetString("deep-mine-stay-close"));
        if (here != null)
            info.Add(Loc.GetString("deep-mine-summoning-hall"));
        if (here != null)
            travel.Add(new(Loc.GetString("deep-mine-sos"), MineAction.Mark, 3));
        controls.Add(travel.ToArray());
        if (here != null && depth == 4 && _shift.Open == 4 && here.Found.Count == 3)
            controls.Add(Runes.Select((r, i) => new MineButton(Loc.GetString(r), MineAction.Ring, i)).ToArray());
        if (miner)
        {
            if (here != null && depth == 5 && here.Found.Count == 2 && _shift.Heart.Choice < 0)
                info.Add(Loc.GetString("deep-mine-heart-options"));
            if (FieldKit(user) != null)
                controls.Add([new(Loc.GetString("deep-mine-bind"), MineAction.Bind)]);
            if (here != null && depth == 2 && _shift.Open == 2)
                for (var i = 0; i < 2; i++)
                    if (!here.Found.Contains(i) && here.Missing[i] != default && here.Missing[i] <= Now)
                        controls.Add([new(Loc.GetString("deep-mine-recover", ("side", SideName(i))), MineAction.Recover, i)]);
            AddDecision(user, depth, info, controls);
            foreach (var o in _shift.Orders)
            {
                info.Add(Loc.GetString("deep-mine-order", ("id", o.Id), ("ore", OreName(o.Ore)),
                    ("held", o.Held), ("count", o.Count), ("place", PlaceName(o.Destination)),
                    ("worker", o.Taken == "" ? Loc.GetString("deep-mine-unclaimed") : o.Taken)));
                var row = new List<MineButton>
                {
                    new(Loc.GetString("deep-mine-claim", ("id", o.Id)), MineAction.Claim, o.Id),
                };
                if (depth == 0 && o.Held < o.Count)
                    row.Add(new(Loc.GetString("deep-mine-store"), MineAction.Store, o.Id));
                if (depth == 0 && o.Held > 0)
                    row.Add(new(Loc.GetString("deep-mine-withdraw"), MineAction.Withdraw, o.Id));
                if (depth == 0 && o.Held == o.Count)
                    row.Add(new(Loc.GetString("deep-mine-ship"), MineAction.Ship, o.Id));
                if (Chief(user) && o.Held == 0)
                    row.Add(new(Loc.GetString("deep-mine-cancel"), MineAction.Cancel, o.Id));
                controls.Add(row.ToArray());
            }
            if (Chief(user) && _shift.Orders.Count < 3)
                controls.Add([
                    new(Loc.GetString("deep-mine-cycle", ("option", OreName(view.Ore))), MineAction.Material),
                    new(Loc.GetString("deep-mine-quantity", ("count", Quantities[view.Quantity])), MineAction.Quantity),
                    new(Loc.GetString("deep-mine-cycle", ("option", PlaceName(view.Destination))), MineAction.Place),
                    new(Loc.GetString("deep-mine-post"), MineAction.Post),
                ]);
            if (_shift.Levels.Count >= 2 && new[] { MineOre.Coal, MineOre.Iron }.Any(ore =>
                _shift.Levels.Values.Where(l => l.Depth <= 2).Sum(l => l.Rocks.Keys.Count(p => l.Plan.Deposits[p] == ore)) < 4))
                info.Add(Loc.GetString("deep-mine-depleted"));
        }
        var preview = sel == 0 ? Loc.GetString("deep-mine-board") :
            Loc.GetString(sel > _shift.Open ? "deep-mine-preview-locked" : "deep-mine-preview",
                ("level", LevelName(sel)), ("ore", OreName((int) MinePlan.Primary[sel])));
        string[] wings = level == null || !miner ? [] : [WingInfo(level, 0), WingInfo(level, 1)];
        _ui.ServerSendUiMessage(view.Board, Key, new MineReport(sel, preview, wings,
            miner && level != null ? Chart(level) : [], info.ToArray(), controls.ToArray()), user);
    }

    private void AddDecision(EntityUid user, int depth, List<string> info, List<MineButton[]> controls)
    {
        if (!_shift.Levels.TryGetValue(5, out var bottom) || bottom.Found.Count != 2)
            return;
        var h = _shift.Heart;
        if (h.Choice >= 0)
        {
            info.Add(Loc.GetString("deep-mine-heart-result", ("choice", Loc.GetString(Choices[h.Choice]))));
            return;
        }
        if (h.Proposal < 0 && depth != 5)
            return;
        if (h.Proposal < 0 || Now >= h.Vote)
        {
            if (h.Proposal < 0)
                info.Add(Loc.GetString("deep-mine-heart-suggest"));
            else if (h.Votes.TryGetValue(user, out var v))
                info.Add(Loc.GetString("deep-mine-heart-voted", ("seconds", Left(h.End)),
                    ("choice", Loc.GetString(Choices[v]))));
            else
                info.Add(Loc.GetString("deep-mine-heart-vote", ("seconds", Left(h.End))));
            for (var i = 0; i < Choices.Length; i++)
                controls.Add([new(Loc.GetString(Choices[i]), h.Proposal < 0 ? MineAction.Suggest : MineAction.Vote, i)]);
        }
        else
        {
            var choice = Loc.GetString(Choices[h.Proposal]);
            info.Add(Loc.GetString("deep-mine-heart-pending", ("choice", choice), ("seconds", Left(h.Vote))));
            if (Chief(user) || Crew().Count() == 1)
                controls.Add([new(Loc.GetString("deep-mine-heart-confirm", ("choice", choice)), MineAction.Confirm, h.Proposal)]);
        }
    }
}
