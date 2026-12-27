using System.Linq;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem
{
    private sealed class Incident(Level level, int side, MineDevice kind, string title, TimeSpan end)
    {
        public readonly Level Level = level;
        public readonly int Side = side;
        public readonly MineDevice Kind = kind;
        public readonly string Title = title;
        public readonly TimeSpan End = end;
        public readonly List<EntityUid> Props = new();
        public int Progress;
        public int[] Tones = [];
    }

    private sealed class Decision
    {
        public TimeSpan Vote, End;
        public bool Announced;
        public int Proposal = -1;
        public int Choice = -1;
        public readonly Dictionary<EntityUid, int> Votes = new();
    }

    private static readonly string[] Choices =
        ["deep-mine-choice-break", "deep-mine-choice-brace", "deep-mine-choice-cast"];
    private static readonly string[] Notes = ["deep-mine-note-low", "deep-mine-note-middle", "deep-mine-note-high"];
    private void Schedule() => _shift.NextEvent = Now + Sec(_random.Next(1080, 1501));

    private void UpdateIncidents()
    {
        if (_shift.Event is { } e)
        {
            if (e.End <= Now)
                EndIncident(e, false);
            else if (e.Kind == MineDevice.Capsule && (int) Now.TotalSeconds % 10 == 0 &&
                     e.Level.Marks.Values.All(m => m.Icon != '!') && Exists(e.Props[0]))
                Sound(e.Props[0], "stone_step1");
            return;
        }
        if (_shift.Open < 2)
            return;
        if (!Crew().Any())
        {
            _shift.NextEvent += Sec(1);
            return;
        }
        if (_shift.NextEvent > Now || _shift.NextStar > Now)
            return;
        Schedule();
        foreach (var l in _shift.Levels.Values.OrderBy(_ => _random.Next()))
        foreach (var side in new[] { 0, 1 }.OrderBy(_ => _random.Next()))
        {
            var w = l.Wings[side];
            var risks = l.Plan.Risks[side];
            var choices = new List<MineDevice> { MineDevice.Brake };
            if (l.Rocks.Keys.Any(p => MinePlan.Side(p) == side && l.Plan.Deposits[p] != MineOre.Stone))
            {
                choices.Add(MineDevice.Capsule);
                if (w.Sealed)
                    choices.Add(MineDevice.Fault);
                if (l.Rocks.Keys.Any(p => MinePlan.Side(p) == side && l.Plan.Deposits[p] >= MineOre.Silver))
                    choices.Add(MineDevice.Note);
            }
            if (!w.Vent && !risks.Contains(MineThreat.Heat) && !risks.Contains(MineThreat.Shock))
                choices.Add(MineDevice.Damper);
            choices.Remove(_shift.LastEvent);
            if (choices.Count == 0)
                continue;
            var kind = choices[_random.Next(choices.Count)];
            StartIncident(l, side, kind);
            return;
        }
    }

    private void StartIncident(Level l, int i, MineDevice kind)
    {
        var (title, duration) = kind switch
        {
            MineDevice.Capsule => (Loc.GetString("deep-mine-incident-capsule"), 480),
            MineDevice.Fault => (Loc.GetString("deep-mine-incident-fault"), 480),
            MineDevice.Damper => (Loc.GetString("deep-mine-incident-damper"), 360),
            MineDevice.Brake => (Loc.GetString("deep-mine-incident-brake"), 180),
            _ => (Loc.GetString("deep-mine-incident-note"), 300),
        };
        var e = _shift.Event = new Incident(l, i, kind, title, Now + Sec(duration));
        _shift.LastEvent = kind;
        var side = l.Plan.SideRooms[i];
        var sign = MinePlan.Sign(i);
        var end = new Vector2i(sign * 45, side.Y + Math.Sign(side.Y) * 2);
        var points = kind switch
        {
            MineDevice.Damper => new[] { side + new Vector2i(0, -1), l.Plan.Chambers[i] * 2 - side + new Vector2i(0, 1) },
            MineDevice.Fault => [new Vector2i(sign * 3, Math.Sign(side.Y) * 8)],
            MineDevice.Note => [end, side + new Vector2i(sign, 0), l.Plan.Chambers[i] + new Vector2i(0, -2)],
            _ => [end],
        };
        e.Tones = Enumerable.Range(0, 3).OrderBy(_ => _random.Next()).ToArray();
        for (var n = 0; n < points.Length; n++)
            e.Props.Add(Device(l, points[n], kind, n));
        News(Loc.GetString("deep-mine-incident-start",
            ("level", LevelName(l.Depth)), ("side", SideName(i)), ("title", title)));
    }

    private void ResolveIncident(Level l, Entity<DeepMineDeviceComponent> d, EntityUid user)
    {
        if (_shift.Event is not { } e || e.Level != l || !e.Props.Contains(d.Owner))
            return;
        switch (e.Kind)
        {
            case MineDevice.Damper:
                QueueDel(d.Owner);
                if (++e.Progress != 2)
                {
                    Say(user, Loc.GetString("deep-mine-damper-left"));
                    return;
                }
                break;
            case MineDevice.Note:
                var note = e.Tones[d.Comp.Index];
                Sound(d.Owner, new[] { "wooden-hit", "craft_iron", "soft_bell_ding" }[note]);
                e.Progress = note == e.Progress ? e.Progress + 1 : note == 0 ? 1 : 0;
                Say(user, Loc.GetString("deep-mine-note-progress",
                    ("pitch", Loc.GetString(Notes[note])), ("progress", e.Progress)));
                if (e.Progress < 3)
                    return;
                break;
        }
        EndIncident(e, true);
    }

    private void OpenCut(Level l, int i)
    {
        var w = l.Wings[i];
        if (!w.Sealed)
            return;
        w.Sealed = false;
        foreach (var uid in w.Gate)
            QueueDel(uid);
        w.Gate.Clear();
        if (_shift.Event is { Kind: MineDevice.Fault } e && e.Level == l && e.Side == i)
            EndIncident(e, true);
    }

    private void EndIncident(Incident e, bool won)
    {
        _shift.Event = null;
        var l = e.Level;
        var w = l.Wings[e.Side];
        var pos = e.Kind == MineDevice.Damper ? default : Cell(e.Props[0]);
        foreach (var prop in e.Props)
            if (Exists(prop))
                QueueDel(prop);
        switch (e.Kind)
        {
            case MineDevice.Capsule when won:
                Drop("MaterialWoodPlank1", l.At(pos), 8);
                w.Journal = true;
                break;
            case MineDevice.Damper:
                if (won)
                    w.Vent = true;
                else
                {
                    w.GasUntil = Now + Sec(240);
                    MarkZone(l, e.Side, MineThreat.Gas);
                }
                break;
            case MineDevice.Note when won: w.Reveal = Now + Sec(120); break;
            case MineDevice.Fault when won:
                OpenCut(l, e.Side);
                AddStress(l, pos, 24);
                break;
            case MineDevice.Brake when won:
                Drop("MaterialWoodPlank1", l.At(pos), 4);
                Drop("MedievalRope", l.At(pos));
                Drop("MedievalPickaxe", l.At(pos));
                break;
            case MineDevice.Brake:
                for (var y = -1; y <= 1; y++)
                    Rubble(l, pos + new Vector2i(-3 * MinePlan.Sign(e.Side), y), true);
                break;
        }
        News(Loc.GetString(won ? "deep-mine-incident-won" : "deep-mine-incident-lost", ("title", e.Title)));
    }

    internal void Propose(EntityUid user, int choice)
    {
        var h = _shift.Heart;
        if (!Miner(user) || h.Choice >= 0 || choice is < 0 or > 2 || h.Proposal >= 0 ||
            !_shift.Levels.TryGetValue(5, out var l) || l.Found.Count != 2)
            return;
        h.Proposal = choice;
        h.Vote = Now + Sec(90);
        h.End = h.Vote + Sec(45);
        News(Loc.GetString("deep-mine-heart-proposal", ("choice", Loc.GetString(Choices[choice]))));
    }

    private void UpdateDecision()
    {
        var h = _shift.Heart;
        if (h.Choice >= 0 || h.Proposal < 0 || Now < h.Vote)
            return;
        if (!h.Announced)
        {
            h.Announced = true;
            News(Loc.GetString("deep-mine-heart-vote-open"));
        }
        if (Now < h.End)
            return;
        var votes = Crew().Where(h.Votes.ContainsKey).GroupBy(u => h.Votes[u]).OrderByDescending(g => g.Count()).ToArray();
        if (votes.Length == 0 || votes.Length > 1 && votes[0].Count() == votes[1].Count())
        {
            h.Proposal = -1;
            h.Announced = false;
            h.Votes.Clear();
            News(Loc.GetString("deep-mine-heart-undecided"));
            return;
        }
        Choose(votes[0].Key);
    }

    internal void Confirm(EntityUid user, int choice)
    {
        if (_shift.Heart.Proposal == choice && Now < _shift.Heart.Vote && Miner(user) &&
            (Chief(user) || Crew().SequenceEqual(new[] { user })))
            Choose(choice);
    }

    private void Choose(int choice)
    {
        var h = _shift.Heart;
        if (choice is < 0 or > 2 || h.Choice >= 0 || h.Proposal < 0 || !_shift.Levels.TryGetValue(5, out var l))
            return;
        h.Choice = choice;
        var p = l.Plan.Heart;
        if (choice == 0)
        {
            Drop("MedievalAstrolitPiece", l.At(p), 6);
            AddStress(l, p, 24);
        }
        else if (choice == 1)
        {
            _shift.Brace = Now + Sec(900);
            foreach (var deep in _shift.Levels.Values.Where(level => level.Depth >= 4))
            {
                foreach (var rock in deep.Debris.Values)
                    QueueDel(rock);
                deep.Debris.Clear();
            }
        }
        else
            Drop("MedievalMineWard", l.At(p), 2);
        if (choice != 1 && l.Heart is { } heart)
            QueueDel(heart);
        News(Loc.GetString("deep-mine-heart-decided", ("choice", Loc.GetString(Choices[choice]))));
        Sound(l.Board);
    }
}
