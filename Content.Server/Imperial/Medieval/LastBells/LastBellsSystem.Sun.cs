using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class SunMirrors
    {
        public readonly Dictionary<Project, EntityUid> Crystals = new();
        public readonly Dictionary<EntityUid, (EntityUid Board, int Step)> Operators = new();
        public readonly RescueAction[] Pattern =
            [RescueAction.ReflectStar, RescueAction.ReflectFlame, RescueAction.ReflectWave];
        public Project? Target;
        public Vector2 OldBeam;
        public TimeSpan Fade;
        public int RemoteShifts;
        public int Turns;
    }

    private bool Due(Project p) => p.Missed > 0 || Left(p.Next) <= 35;

    private Project? BeamTarget(Project p) => p.Sun.Target is { } target && Available(target)
        ? target : Neighbour(p);

    private static Vector2 Towards(Project p, Project? target)
    {
        if (target == null)
            return Vector2.UnitX * 8;
        var delta = target.Center.Position - p.Center.Position;
        return delta.LengthSquared() < 0.01f ? Vector2.UnitX * 8 : Vector2.Normalize(delta) * Math.Min(36, delta.Length());
    }

    private static bool InRay(Vector2 delta, Vector2 ray)
    {
        var nearest = ray * Math.Clamp(Vector2.Dot(delta, ray) / ray.LengthSquared(), 0, 1);
        return (delta - nearest).LengthSquared() <= 6.25f;
    }

    private void ResetMirrors(Project p)
    {
        if (p.Kind != RescueKind.Sun)
            return;
        p.Sun.Operators.Clear();
        var rng = new Random(_random.Next());
        rng.Shuffle(p.Sun.Pattern);
    }

    private void UpdateMirrors(Project p)
    {
        var sun = p.Sun;
        if (sun.Fade != default && sun.Fade <= Now)
        {
            sun.Fade = default;
            UpdateLights(p);
        }

        // Every other project on the same grid gets its own receiver. No map markers needed.
        foreach (var destination in _projects)
        {
            if (destination == p || destination.Center.EntityId != p.Center.EntityId)
                continue;
            var old = sun.Crystals.GetValueOrDefault(destination);
            if (Present(old))
                continue;
            _boards.Remove(old);
            var position = destination.Center.Offset(Vector2.UnitY * 3);
            if (!Open(position))
                position = destination.Center.Offset(Vector2.UnitY * 2);
            if (!Open(position))
                continue;
            var uid = sun.Crystals[destination] = Spawn("MedievalSolarCrystal", position);
            _boards[uid] = (p, 1);
        }
    }

    private static Project? Receiver(Project p, EntityUid board)
    {
        if (p.Kind != RescueKind.Sun)
            return null;
        foreach (var (site, crystal) in p.Sun.Crystals)
            if (board == crystal)
                return site;
        return null;
    }

    private static int Reflected(Project p, EntityUid user, EntityUid board) =>
        p.Sun.Operators.TryGetValue(user, out var input) && input.Board == board ? input.Step : 0;

    private IEnumerable<RescueAction> MirrorActions(Project p, EntityUid board, Project destination,
        EntityUid user, NetUserId account)
    {
        if (!_fallen || !p.Live || !Due(p) || _evacuated.Contains(account) || !Available(destination))
            yield break;
        if (Reflected(p, user, board) < p.Sun.Pattern.Length)
        {
            yield return RescueAction.ReflectStar;
            yield return RescueAction.ReflectFlame;
            yield return RescueAction.ReflectWave;
            yield break;
        }

        yield return RescueAction.HoldLight;
        if (p.Branch == 1 && destination != BeamTarget(p))
            yield return RescueAction.Redirect;
    }

    private void OperateCrystal(Project p, Project destination, EntityUid board, EntityUid user, RescueAction action)
    {
        // OnRescueCommand validates the bound UI, station, range, current revision and allowed action.
        var sun = p.Sun;
        var index = Reflected(p, user, board);
        if (index < sun.Pattern.Length)
        {
            if (action != sun.Pattern[^(index + 1)])
            {
                sun.Operators.Remove(user);
                _popup.PopupEntity(Loc.GetString("rescue-sun-mismatch"), user, user);
                return;
            }
            sun.Operators[user] = (board, index + 1);
            _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", board);
            return;
        }

        if (action == RescueAction.Redirect)
        {
            if (Outer(p))
            {
                sun.OldBeam = Towards(p, BeamTarget(p));
                sun.Fade = Now + Seconds(15);
            }
            sun.Target = destination;
            sun.Turns++;
            Announce(Loc.GetString(sun.Fade > Now ? "rescue-sun-sweep" : "rescue-sun-restored",
                ("place", Location(destination))));
        }
        sun.RemoteShifts++;
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", board);
        _popup.PopupEntity(Loc.GetString("rescue-sun-tuned"), user, user);
        RunRescueAction(p, 1, user, RescueAction.Maintain);
    }

    private string MirrorTask(Project p, EntityUid board, EntityUid user)
    {
        if (!Due(p))
            return Instruction(p);
        var step = Reflected(p, user, board);
        var glyphs = string.Join(" → ", p.Sun.Pattern.Select(a => Label(p, 1, a, user)));
        var clock = Loc.GetString(Outer(p) ? "rescue-sun-due" : "rescue-sun-dark",
            ("side", Station(Mirror(p))), ("seconds", Left(p.Next)));
        return clock + "\n" + (step == p.Sun.Pattern.Length
            ? Loc.GetString("rescue-sun-lock")
            : Loc.GetString("rescue-sun-read", ("runes", glyphs), ("step", step)));
    }

    private IEnumerable<string> LightDetails(Project p, Project? receiver)
    {
        if (receiver != null)
            yield return Loc.GetString("rescue-sun-receiver", ("place", Location(receiver)));
        if (p.Branch != 0 && BeamTarget(p) is { } target)
        {
            yield return Loc.GetString("rescue-sun-target", ("place", Location(target)),
                ("length", (int) Math.Round(Towards(p, target).Length())));
            if (receiver != null && target != receiver)
                yield return Loc.GetString("rescue-sun-preview", ("length", (int) Math.Round(Towards(p, receiver).Length())));
        }
        if (p.Sun.Fade > Now)
            yield return Loc.GetString("rescue-sun-fading", ("seconds", Left(p.Sun.Fade)));
        if (p.Live && _fallen)
            yield return Loc.GetString("rescue-sun-crystals");
    }

    private SolarChart? LightChart(Project p, Project? receiver)
    {
        if (p.Kind != RescueKind.Sun || !p.Tested)
            return null;
        var target = BeamTarget(p);
        return new SolarChart(p.Branch, Towards(p, target),
            p.Branch == 1 && receiver != null && receiver != target ? Towards(p, receiver) : null,
            p.Sun.Fade > Now ? p.Sun.OldBeam : null, p.Live && !Outer(p), Mirror(p),
            _fallen && p.Live && Due(p));
    }
}
