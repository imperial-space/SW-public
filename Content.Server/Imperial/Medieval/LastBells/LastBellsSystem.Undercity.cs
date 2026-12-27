using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;

namespace Content.Server.Imperial.Medieval.LastBells;

public sealed partial class LastBellsSystem
{
    // The first three slots are always the surface posts. Only the two pressure controls
    // share a task with them. Construction and faction orders stay on the surface.
    internal const int CityWest = 3;
    internal const int CityLift = 4;
    internal const int CityEast = 5;
    internal const int CityPlot = 6;
    private static readonly string[] HallStations =
    [
        "MedievalCityWest", "MedievalCityLift", "MedievalCityEast", "MedievalCityPlot",
    ];

    private static readonly string[] HallDecor =
    [
        "MedievalMemoryDecorGrain", "MedievalMemoryDecorBed", "MedievalMemoryDecorBarrel",
        "MedievalMemoryDecorBeam", "MedievalMemoryDecorCrate", "MedievalMemoryDecorCoal",
        "MedievalMemoryDecorTool", "MedievalMemoryDecorCloth",
    ];

    internal enum Sowing : byte { Empty, Planted, Sprouted }

    internal sealed class CityHall(EntityUid grid)
    {
        internal readonly EntityUid Grid = grid;
        internal readonly EntityUid[] Boards = new EntityUid[HallStations.Length];
        internal readonly Vector2i[] Locations = new Vector2i[HallStations.Length];
        internal readonly int[] Residents = new int[3];
        internal readonly List<Vector2i> Thresholds = new();
        internal readonly List<EntityUid> Markers = new();
        internal readonly List<EntityUid> Crops = new();
        internal EntityCoordinates At(Vector2i point) => new(Grid, point.X + 0.5f, point.Y + 0.5f);
        internal EntityCoordinates Landing => At(default(Vector2i));
        internal EntityCoordinates At(int station) => At(Locations[station - CityWest]);
        internal EntityUid Board(int station) => Boards[station - CityWest];
    }

    private CityHall CreateHall()
    {
        var mapEntity = _mapSystem.CreateMap(out var map, runMapInit: false);
        try
        {
            PrepareInterior(mapEntity, map, Color.FromHex("#68574C"));
            var grid = _maps.CreateGridEntity(map);
            var hall = new CityHall(grid.Owner);
            var floor = LayInterior(grid, "Mines", UndercityPlan.Rows, new Random(_random.Next()));
            foreach (var (point, cell) in floor)
            {
                switch (cell)
                {
                    case >= 'a' and <= 'd':
                        hall.Locations[cell - 'a'] = point;
                        break;
                    case '|':
                        hall.Thresholds.Add(point);
                        break;
                    case 'L':
                        Spawn("MedievalGateRoomLight", hall.At(point));
                        break;
                    case >= '1' and <= '8':
                        Spawn(HallDecor[cell - '1'], hall.At(point));
                        break;
                }
            }
            _mapSystem.InitializeMap(map);
            return hall;
        }
        catch
        {
            _mapSystem.DeleteMap(map);
            throw;
        }
    }

    private void RestoreHall(Project p)
    {
        if (p.Hall is not { } hall || !Present(hall.Grid))
            return;
        for (var i = 0; i < HallStations.Length; i++)
        {
            if (Present(hall.Boards[i]))
                continue;
            _boards.Remove(hall.Boards[i]);
            var uid = hall.Boards[i] = Spawn(HallStations[i], hall.At(CityWest + i));
            _boards[uid] = (p, CityWest + i);
        }
    }

    private void MarkHall(Project p)
    {
        if (p.Hall is not { } hall || !Present(hall.Grid))
            return;
        foreach (var uid in hall.Markers)
            if (Present(uid))
                QueueDel(uid);
        hall.Markers.Clear();
        foreach (var point in hall.Thresholds)
            hall.Markers.Add(Spawn(Outer(p) ? "MedievalRescueRing" : "MedievalCityWarning", hall.At(point)));
    }

    private void MarkCrop(Project p)
    {
        if (p.Hall is not { } hall || !Present(hall.Grid))
            return;
        foreach (var uid in hall.Crops)
            if (Present(uid))
                QueueDel(uid);
        hall.Crops.Clear();
        if (p.Crop == Sowing.Empty)
            return;
        foreach (var offset in new[] { -Vector2.UnitX, Vector2.UnitX })
            hall.Crops.Add(Spawn(p.Crop == Sowing.Planted ? "MedievalMemoryDecorGrain" : "MedievalMemoryDecorWheat",
                hall.At(CityPlot).Offset(offset)));
    }

    private bool InHall(Project p, EntityUid user) =>
        p.Hall != null && Present(p.Hall.Grid) && Transform(user).GridUid == p.Hall.Grid;

    private int HallZone(Project p, EntityUid user)
    {
        var position = _transform.ToCoordinates(p.Hall!.Grid, _transform.GetMapCoordinates(user));
        return UndercityPlan.Zone(UndercityPlan.OriginColumn + (int) Math.Floor(position.X));
    }

    private CityReport? HallReport(Project p, EntityUid user)
    {
        if (!_fallen || !p.Live || p.Kind != RescueKind.City)
            return null;
        var count = p.Hall?.Residents;
        return new CityReport(count?[0] ?? 0, count?[1] ?? 0, count?[2] ?? 0, Mirror(p) == 0,
            Outer(p), Left(p.Next) <= 35 || !Outer(p), p.Crop == Sowing.Sprouted,
            _sheltered.GetValueOrDefault(user) == p);
    }

    private bool MayRide(EntityUid user) =>
        Present(user) && HasComp<PhysicsComponent>(user) && !Transform(user).Anchored &&
        !_buckle.IsBuckled(user) && !EntityManager.System<SharedContainerSystem>().IsEntityInContainer(user);

    private bool TravelCity(Project p, EntityUid user, bool descend)
    {
        if (!_fallen || !p.Live || p.Kind != RescueKind.City || !Available(p) ||
            HasComp<EvacuatedPassengerComponent>(user) || !Living(user) ||
            !_players.TryGetSessionByEntity(user, out var session) || _evacuated.Contains(session.UserId))
            return false;

        var source = descend ? p.Boards[1] : p.Hall?.Board(CityLift) ?? default;
        if (descend && !Reach(user, source))
            source = p.Parts[1];
        if (!Reach(user, source) || !EntityManager.System<ActionBlockerSystem>().CanInteract(user, source))
            return false;

        if (!MayRide(user))
        {
            _popup.PopupEntity(Loc.GetString("rescue-city-busy"), user, user);
            return false;
        }

        EntityUid? cargo = null;
        if (TryComp<PullerComponent>(user, out var puller) && puller.Pulling is { } target && Present(target))
        {
            if (!MayRide(target) || !_interaction.InRangeUnobstructed(user, target, overlapCheck: false) ||
                !(Living(target) && _mobs.IsCritical(target) || MetaData(target).EntityPrototype?.ID == "MedievalCart"))
            {
                _popup.PopupEntity(Loc.GetString("rescue-city-unhook"), user, user);
                return false;
            }
            cargo = target;
        }

        if (descend && (p.Hall == null || !Present(p.Hall.Grid)))
        {
            if (p.Hall != null)
                foreach (var old in p.Hall.Boards)
                    _boards.Remove(old);
            p.Hall = CreateHall();
            RestoreHall(p);
            MarkHall(p);
            MarkCrop(p);
        }

        var landing = descend ? p.Hall!.Landing : p.Center;
        // Reserve both walkable tiles before committing the transfer. Never split the party.
        EntityCoordinates second = default;
        if (!TryLand(landing, user, null, out var first) ||
            cargo is { } load && !TryLand(landing, load, first, out second))
        {
            _popup.PopupEntity(Loc.GetString("rescue-city-blocked"), user, user);
            return false;
        }
        if (cargo is { } companion)
            Move(companion, second);
        Move(user, first);
        _audio.PlayPvs("/Audio/Imperial/Medieval/wood_open.ogg", source);
        _audio.PlayPvs("/Audio/Imperial/Medieval/wood_closed.ogg", user);
        TrackShelter();
        _popup.PopupEntity(Loc.GetString(descend ? "rescue-city-below" : "rescue-city-above"), user, user);
        return true;

        void Move(EntityUid passenger, EntityCoordinates destination)
        {
            if (_reading.Remove(passenger, out var board) && Present(board))
                _rescueUi.CloseUi(board, RescueKey, passenger);
            _transport.TransportUser(passenger, destination);
        }
    }

    private bool TryLand(EntityCoordinates landing, EntityUid passenger, EntityCoordinates? reserved,
        out EntityCoordinates destination)
    {
        foreach (var offset in LandingOffsets)
        {
            var tile = landing.Offset(offset);
            if (tile == reserved || !Open(tile))
                continue;
            if (_transport.TryGetClearPosition(passenger, tile.EntityId,
                tile.ToMap(EntityManager, _transform), out destination))
                return true;
        }
        destination = default;
        return false;
    }

    private static readonly Vector2[] LandingOffsets =
    [
        Vector2.Zero, -Vector2.UnitY, Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY,
        new(1, -1), new(-1, -1), new(1, 1), new(-1, 1), new(2, 0), new(-2, 0), new(0, -2), new(0, 2),
    ];

    private IEnumerable<RescueAction> HallActions(Project p, int station, EntityUid user)
    {
        if (!_fallen || !p.Live || station > CityPlot || !InHall(p, user) || !Reach(user, p.Hall!.Board(station)))
            yield break;
        if (station == CityLift)
            yield return RescueAction.Ascend;
        if (station == CityWest + Mirror(p) && Due(p))
            yield return RescueAction.Maintain;
        if (station == CityPlot && p.Crop == Sowing.Empty)
        {
            if (_hands.GetActiveItem(user) is { } item && Present(item) &&
                MetaData(item).EntityPrototype?.ID == "MedievalRyeSeeds")
                yield return RescueAction.Sow;
            yield return RescueAction.Sift;
        }
    }

    private void HallSignal(Project p, string key)
    {
        if (p.Hall is not { } hall || !Present(hall.Grid))
            return;
        _audio.PlayPvs("/Audio/Imperial/Medieval/soft_bell_ding.ogg", hall.At(CityLift));
        var message = Loc.GetString(key, ("station", Station(Mirror(p))));
        foreach (var user in People())
            if (InHall(p, user))
                _popup.PopupEntity(message, user, user);
    }

    private string CropText(Project p) => Loc.GetString(p.Crop switch
    {
        Sowing.Empty => "rescue-city-bare",
        Sowing.Planted => "rescue-city-planted",
        _ => "rescue-city-sprouted",
    });

    private string CityStatus(Project p) => Loc.GetString(Outer(p) ? "rescue-city-pressure" : "rescue-city-restore",
        ("station", Station(Mirror(p))), ("seconds", Left(p.Next)));

    private void WaterCrop(Project p)
    {
        if (p.Crop != Sowing.Planted)
            return;
        p.Crop = Sowing.Sprouted;
        p.ExtraSeats += 2;
        MarkCrop(p);
        Announce(Loc.GetString("rescue-city-harvest", ("place", Location(p))));
    }
}
