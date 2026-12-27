using System.Linq;
using Content.Server.Imperial.Medieval.Boss;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.Mine;

public sealed partial class DeepMineSystem
{
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly BossArenaTransportSystem _transport = default!;

    private sealed class Hoist
    {
        public readonly Queue<int> Queue = new();
        public readonly List<EntityUid> Party = new();
        public int Floor;
        public int Target = -1;
        public TimeSpan Start, Arrival, Cool;
        public bool Broken;
    }

    // Navigation must never generate a floor or promise an elevator that may be broken.
    internal IEnumerable<(EntityUid Lower, EntityUid Upper)> OpenStairs()
    {
        var upper = _shift.Entrance;
        for (var depth = 1; depth <= _shift.Open; depth++)
        {
            if (!_shift.Levels.TryGetValue(depth, out var level) || !Exists(upper) || !Exists(level.Board))
                yield break;
            yield return (level.Board, upper);
            upper = level.Board;
        }
    }

    internal void Travel(EntityUid user, int from, int to, bool stairs, EntityUid? ladder = null)
    {
        if (from < 0 || from > _shift.Open || to < 0 || to > _shift.Open || to == from || !Reach(user, ladder ?? Stop(from)))
            return;
        var lift = _shift.Lift;
        var wounded = TryComp<PullerComponent>(user, out var puller) &&
            puller.Pulling is { } victim && HasComp<MobStateComponent>(victim) && !_mobs.IsAlive(victim)
            ? victim : (EntityUid?) null;
        if (stairs)
        {
            if (Math.Abs(from - to) != 1)
                return;
            lift.Party.Remove(user);
            if (wounded is { } patient)
            {
                lift.Party.Remove(patient);
                Transfer(patient, to);
            }
            Transfer(user, to);
            return;
        }
        if (lift.Broken || lift.Floor != from || lift.Cool > Now && _shift.Evacuate <= Now ||
            lift.Target >= 0 && (lift.Target != to || lift.Start <= Now) || lift.Party.Contains(user))
            return;
        if (lift.Party.Count + (wounded != null ? 2 : 1) > 4)
        {
            Say(user, Loc.GetString("deep-mine-lift-full"));
            return;
        }
        if (lift.Target == -1)
        {
            lift.Target = to;
            lift.Start = Now + Sec(5);
            lift.Arrival = lift.Start + Sec(12 * Math.Abs(to - from));
            Sound(Stop(from));
        }
        lift.Party.Add(user);
        if (wounded is { } second && !lift.Party.Contains(second))
            lift.Party.Add(second);
        Say(user, Loc.GetString("deep-mine-lift-seat"));
    }

    private void Transfer(EntityUid user, int to)
    {
        var board = Stop(to);
        if (TryComp<BuckleComponent>(user, out var buckle) && buckle.Buckled)
            _buckle.Unbuckle((user, buckle), user);
        if (_shift.Readers.Remove(user, out var reader))
            _ui.CloseUi(reader.Board, Key, user);
        _transport.TransportUser(user, Transform(board).Coordinates);
        if (_mobs.IsAlive(user))
            Say(user, LevelName(to));
    }

    private void UpdateLift()
    {
        var lift = _shift.Lift;
        if (lift.Broken)
            return;
        if (lift.Target < 0)
        {
            if (lift.Cool > Now && _shift.Evacuate <= Now)
                return;
            while (lift.Queue.TryDequeue(out var target))
            {
                if (target == lift.Floor)
                    continue;
                lift.Target = target;
                lift.Start = Now;
                lift.Arrival = Now + Sec(12 * Math.Abs(target - lift.Floor));
                break;
            }
            return;
        }
        var from = Stop(lift.Floor);
        var origin = _transform.GetMapCoordinates(from);
        lift.Party.RemoveAll(uid => !Exists(uid) || !_transform.GetMapCoordinates(uid).InRange(origin, 2.5f));
        if (Now < lift.Arrival)
            return;
        var dest = Stop(lift.Target);
        if (lift.Party.Count > 0)
        {
            foreach (var uid in _lookup.GetEntitiesInRange(origin, 2f, LookupFlags.Dynamic))
            {
                if (MetaData(uid).EntityPrototype?.ID != "MedievalCart" || Transform(uid).Anchored)
                    continue;
                _transform.SetCoordinates(uid, Transform(dest).Coordinates);
                break;
            }
            foreach (var uid in lift.Party.ToArray())
                Transfer(uid, lift.Target);
        }
        lift.Floor = lift.Target;
        lift.Target = -1;
        lift.Party.Clear();
        lift.Cool = Now + Sec(15);
        Sound(dest);
    }

    private async void Repair(EntityUid uid, EntityUid user)
    {
        var lift = _shift.Lift;
        if (lift.Broken && await Work(user, uid, 12))
        {
            lift.Broken = false;
            Sound(uid, "craft_iron");
        }
    }

    private void Recover(Level l, int i)
    {
        if (l.Depth != 2 || _shift.Open != 2 || i is < 0 or > 1 || l.Found.Contains(i) ||
            l.Missing[i] == default || l.Missing[i] > Now)
            return;
        if (Exists(l.Weights[i]))
            QueueDel(l.Weights[i]);
        l.Missing[i] = default;
        l.Weights[i] = Drop("MedievalMineCounterweight", l.At(l.Plan.SideRooms[i]));
        News(Loc.GetString("deep-mine-weight-returned", ("side", SideName(i))));
    }
}
