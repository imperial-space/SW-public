using System.Linq;
using System.Numerics;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Stacks;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    internal sealed class ArkVoyage
    {
        // A leak affects the return journey only. Each damaged hull leaves at most one spare boat.
        public int Leak = -1;
        public bool Broken;
        public int Davit = -1;
        public bool Rigged;
        public TimeSpan Sailing;
        public TimeSpan NextSignal;
        public EntityUid Wheel;
        public EntityUid Warning;
        public readonly HashSet<EntityUid> Crew = new();
        public int Launched;
        public int Rescued;
    }

    private PierReport? PierChart(Project p, int station)
    {
        if (!_fallen || !p.Live || p.Kind != RescueKind.Ark)
            return null;
        return new PierReport(p.Ark.Leak, p.Ark.Broken, p.Ark.Davit, p.Ark.Rigged, p.Boarding.Count,
            Capacity(p), Left(p.Deadline), p.Ark.Crew.Count, SkiffCapacity, Left(p.Ark.Sailing), station);
    }

    private int SkiffCapacity => Seats(Headcount, false);

    private bool AtPier(Project p, int side, EntityUid user, float radius) =>
        p.At(side).ToMap(EntityManager, _transform).InRange(_transform.GetMapCoordinates(user), radius);

    private IEnumerable<RescueAction> ArkActions(Project p, int station, EntityUid user, NetUserId account)
    {
        var ark = p.Ark;
        if (_evacuated.Contains(account))
            yield break;
        if (station == 1)
        {
            if (ark.Broken || p.Deadline != default && p.Deadline <= Now)
                yield break;
            if (p.Boarding.Contains(user))
                yield return RescueAction.Cancel;
            else if (!ark.Crew.Contains(user) && p.Boarding.Count < Capacity(p))
                yield return RescueAction.Enter;
            if (p.Boarding.Count > 0 && p.Deadline == default && p.Next <= Now)
                yield return RescueAction.Depart;
            yield break;
        }

        if (station == ark.Leak)
        {
            if (ark.Broken)
            {
                yield return RescueAction.Refit;
                if (_hands.GetActiveItem(user) is { } held && Material(held) == Supply.Planks &&
                    CompOrNull<StackComponent>(held)?.Count >= 2)
                    yield return RescueAction.Patch;
            }
            else if (p.Deadline > Now)
                yield return RescueAction.Caulk;
        }

        if (station != ark.Davit || ark.Sailing != default && ark.Sailing <= Now)
            yield break;
        if (!ark.Rigged)
            yield return RescueAction.Rig;
        else if (ark.Crew.Contains(user))
            yield return RescueAction.LeaveSkiff;
        else if (ark.Crew.Count < SkiffCapacity && !p.Boarding.Contains(user))
            yield return RescueAction.JoinSkiff;
    }

    private void StartCrossing(Project p)
    {
        p.Deadline = Now + Seconds(60);
        // Keep a previously rigged lifeboat on the intact side even across a repair.
        p.Ark.Leak = p.Ark.Davit < 0 ? _random.Next(2) * 2 : 2 - p.Ark.Davit;
        MarkPier(p);
        Announce(Loc.GetString("rescue-sailing", ("place", Location(p)), ("side", Station(p.Ark.Leak))));
    }

    private void MarkPier(Project p)
    {
        var ark = p.Ark;
        if (ark.Leak >= 0)
        {
            if (!Present(ark.Warning))
                ark.Warning = Spawn("MedievalArkLeak", p.At(ark.Leak).Offset(-Vector2.UnitY));
        }
        else if (Present(ark.Warning))
            QueueDel(ark.Warning);

        if (ark.Davit >= 0 && ark.Rigged)
        {
            if (Present(ark.Wheel))
                return;
            _boards.Remove(ark.Wheel);
            ark.Wheel = Spawn("MedievalArkSkiff", p.At(ark.Davit).Offset(-Vector2.UnitY));
            _boards[ark.Wheel] = (p, ark.Davit);
        }
        else if (ark.Wheel.IsValid())
        {
            _boards.Remove(ark.Wheel);
            if (Present(ark.Wheel))
                QueueDel(ark.Wheel);
            ark.Wheel = default;
        }
    }

    private bool WorkOnArk(Project p, int station, EntityUid user, RescueAction action)
    {
        var ark = p.Ark;
        switch (action)
        {
            case RescueAction.Caulk or RescueAction.Refit or RescueAction.Patch:
                if (action == RescueAction.Patch &&
                    (_hands.GetActiveItem(user) is not { } held || !Spend(held, 2)))
                    return false;
                ark.Broken = false;
                ark.Leak = -1;
                _popup.PopupEntity(Loc.GetString("rescue-ark-fixed"), user, user);
                break;
            case RescueAction.Rig:
                ark.Rigged = true;
                break;
            case RescueAction.JoinSkiff:
                ark.Crew.Add(user);
                if (ark.Sailing == default)
                {
                    ark.Sailing = Now + Seconds(15);
                    if (ark.NextSignal <= Now)
                    {
                        ark.NextSignal = ark.Sailing;
                        Announce(Loc.GetString("rescue-skiff-leaving", ("place", Location(p)),
                            ("side", Station(station))));
                    }
                }
                break;
            case RescueAction.LeaveSkiff:
                ark.Crew.Remove(user);
                if (ark.Crew.Count == 0)
                    ark.Sailing = default;
                break;
            default:
                return false;
        }
        MarkPier(p);
        _audio.PlayPvs("/Audio/Imperial/Medieval/wood_closed.ogg", p.At(station));
        Changed(p, user);
        return true;
    }

    private void TickArk(Project p)
    {
        var ark = p.Ark;
        MarkPier(p);
        if (p.Boarding.RemoveWhere(u => !Living(u) || !Near(p, u, 6)) > 0)
            p.Revision++;
        if (ark.Sailing != default)
        {
            if (ark.Crew.RemoveWhere(u => !Living(u) || !AtPier(p, ark.Davit, u, 2.5f)) > 0)
                p.Revision++;
            if (ark.Crew.Count == 0)
                ark.Sailing = default;
            else if (ark.Sailing <= Now)
            {
                var saved = Sail(p, ark.Crew, ark.Davit, SkiffCapacity);
                ark.Sailing = default;
                if (saved > 0)
                {
                    ark.Launched++;
                    ark.Rescued += saved;
                    ark.Davit = -1;
                    ark.Rigged = false;
                    MarkPier(p);
                    Announce(Loc.GetString("rescue-skiff-sailed", ("place", Location(p)), ("count", saved)));
                }
            }
        }

        if (p.Deadline == default || p.Deadline > Now)
            return;
        p.Deadline = default;
        var count = Sail(p, p.Boarding, 1, Capacity(p));
        p.Next = Now + Seconds(30);
        if (count == 0)
        {
            ark.Leak = -1;
            MarkPier(p);
            return;
        }

        p.Trips++;
        if (ark.Leak >= 0 && p.Reinforced)
        {
            p.Reinforced = false;
            ark.Leak = -1;
        }
        if (ark.Leak >= 0)
        {
            ark.Broken = true;
            ark.Davit = 2 - ark.Leak;
        }
        MarkPier(p);
        var report = Loc.GetString("rescue-sailed", ("place", Location(p)), ("count", count));
        Announce(ark.Broken ? report + "\n" + Instruction(p) : report);
    }

    private int Sail(Project p, HashSet<EntityUid> crew, int station, int seats)
    {
        p.FreeSeats = seats;
        var previous = p.Passengers.Count;
        foreach (var passenger in crew.Where(u => AtPier(p, station, u, 2.5f)).OrderByDescending(u => _mobs.IsCritical(u)))
            Embark(p, passenger, station);
        crew.Clear();
        p.Revision++;
        return p.Passengers.Count - previous;
    }

    private string HullStatus(Project p)
    {
        var ark = p.Ark;
        if (ark.Broken)
            return Loc.GetString("rescue-ark-broken", ("side", Station(ark.Leak)));
        if (p.Deadline > Now)
        {
            var countdown = Loc.GetString("rescue-countdown", ("seconds", Left(p.Deadline)));
            return ark.Leak < 0 ? countdown : countdown + "\n" +
                Loc.GetString("rescue-ark-leak", ("side", Station(ark.Leak)));
        }
        return p.Next > Now ? Loc.GetString("rescue-rest", ("seconds", Left(p.Next))) :
            Loc.GetString("rescue-board", ("number", p.Boarding.Count));
    }

    private string SkiffStatus(Project p)
    {
        var ark = p.Ark;
        if (ark.Davit < 0)
            return ark.Broken ? Loc.GetString("rescue-skiff-gone") : "";
        return Loc.GetString(!ark.Rigged ? "rescue-skiff-rig" :
            ark.Sailing == default ? "rescue-skiff-ready" : "rescue-skiff-countdown",
            ("side", Station(ark.Davit)), ("count", ark.Crew.Count), ("total", SkiffCapacity),
            ("seconds", Left(ark.Sailing)));
    }
}
