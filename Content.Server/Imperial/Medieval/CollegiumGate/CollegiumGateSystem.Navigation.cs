using Content.Shared.Imperial.Medieval.CollegiumGate;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem
{
    private static readonly TimeSpan RouteMarkerDuration = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RouteMarkerInterval = TimeSpan.FromSeconds(2);

    private bool MarkRoute(CollegiumGateRun run, Vector2i destination)
    {
        if (!run.Layout.Passages.ContainsKey(destination) || !run.Discovered.Contains(destination) ||
            (run.Ping != null && run.PingExpires - _timing.CurTime > RouteMarkerDuration - RouteMarkerInterval))
            return false;

        ClearPing(run);
        run.Ping = destination;
        run.PingExpires = _timing.CurTime + RouteMarkerDuration;
        run.PingMarker = Spawn("MedievalCollegiumGateRouteMarker", Room(run, destination));

        var blocked = new HashSet<(Vector2i, Vector2i)>();
        foreach (var device in run.Mechanisms.Values)
        {
            if (TryComp<CollegiumGateMechanismComponent>(device, out var mechanism) &&
                mechanism.Enabled && mechanism.Blocker != null && mechanism.OtherSide is { } other)
            {
                blocked.Add((mechanism.Cell, other));
                blocked.Add((other, mechanism.Cell));
            }
            if (mechanism is { Enabled: true, Kind: GateMechanismKind.Vent } &&
                TryComp<CollegiumGatePoisonRoomComponent>(device, out var room))
            {
                foreach (var exit in room.Bars.Keys)
                {
                    blocked.Add((mechanism.Cell, exit));
                    blocked.Add((exit, mechanism.Cell));
                }
            }
        }

        foreach (var explorer in run.Inside)
        {
            if (!IsInside(run, explorer) || _mobs.IsDead(explorer))
                continue;

            var current = CurrentRoom(run, explorer);
            var step = run.Layout.FindNextStep(current, destination, run.Discovered,
                (from, to) => blocked.Contains((from, to)));
            var message = step switch
            {
                null => Loc.GetString("collegium-gate-route-unknown", ("x", destination.X + 1), ("y", destination.Y + 1)),
                var cell when cell == current => Loc.GetString("collegium-gate-route-here"),
                { } next => Loc.GetString("collegium-gate-route-follow", ("direction", RouteDirection(next - current)),
                    ("x", destination.X + 1), ("y", destination.Y + 1)),
            };
            _popup.PopupEntity(message, explorer, explorer);
        }
        return true;
    }

    private string RouteDirection(Vector2i delta) => Loc.GetString(delta.X switch
    {
        1 => "collegium-gate-route-east",
        -1 => "collegium-gate-route-west",
        _ => delta.Y > 0 ? "collegium-gate-route-north" : "collegium-gate-route-south",
    });

    private void ClearPing(CollegiumGateRun run)
    {
        if (run.PingMarker is { } marker && !TerminatingOrDeleted(marker))
            QueueDel(marker);
        run.PingMarker = null;
        run.Ping = null;
    }
}
