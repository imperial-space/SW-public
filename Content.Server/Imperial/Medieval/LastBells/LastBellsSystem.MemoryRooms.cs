using System.Linq;
using Content.Shared.Imperial.Medieval.LastBells;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.LastBells;

[RegisterComponent]
public sealed partial class StoryMemoryFixtureComponent : Component
{
    internal int Index;
}

public sealed partial class LastBellsSystem
{
    internal const int MemoryWitness = 3;
    internal const int MemoryExit = 4;
    private readonly Dictionary<string, MemoryRoom> _memoryRooms = new();

    internal sealed class MemoryRoom(StoryMemoryPrototype kind, EntityUid grid, MapId map)
    {
        internal readonly StoryMemoryPrototype Kind = kind;
        internal readonly EntityUid Grid = grid;
        internal readonly MapId Map = map;
        internal readonly EntityUid[] Objects = new EntityUid[5];
        internal readonly Vector2i[] Locations = new Vector2i[5];
        internal EntityCoordinates At(Vector2i tile) => new(Grid, tile.X + 0.5f, tile.Y + 0.5f);
        internal EntityCoordinates Arrival => At(default);
    }

    private void RestoreFixtures(MemoryRoom room)
    {
        for (var index = 0; index < room.Objects.Length; index++)
        {
            if (Present(room.Objects[index]))
                continue;
            EntProtoId proto = index switch
            {
                MemoryWitness => room.Kind.Witness,
                MemoryExit => "MedievalMemoryExit",
                _ => room.Kind.Objects[index],
            };
            var uid = Spawn(proto, room.At(room.Locations[index]));
            Comp<StoryMemoryFixtureComponent>(uid).Index = index;
            room.Objects[index] = uid;
        }
    }

    internal MemoryRoom GetMemoryRoom(StoryMemoryPrototype kind)
    {
        if (_memoryRooms.TryGetValue(kind.ID, out var existing) && Present(existing.Grid))
        {
            RestoreFixtures(existing);
            return existing;
        }

        // Each room has its own atmosphere. Maps live until round cleanup, including any
        // belongings players put down. Reopening the same district never rerolls the layout.
        var mapEntity = _mapSystem.CreateMap(out var map, runMapInit: false);
        try
        {
            PrepareInterior(mapEntity, map, Color.FromHex("#776960"));
            var grid = _maps.CreateGridEntity(map);
            var room = new MemoryRoom(kind, grid.Owner, map);
            var random = new Random(_random.Next());
            int[] shuffle = [0, 1, 2];
            random.Shuffle(shuffle);
            var floor = LayInterior(grid, kind.Surface.ToString(), kind.Layout.ToArray(), random);
            foreach (var (point, cell) in floor)
            {
                switch (cell)
                {
                    case 'a' or 'b' or 'c':
                        room.Locations[shuffle[cell - 'a']] = point;
                        break;
                    case '@':
                        room.Locations[MemoryWitness] = point;
                        break;
                    case 'E':
                        room.Locations[MemoryExit] = point;
                        Spawn("MedievalGateDoorLight", room.At(point));
                        break;
                    case 'L':
                        Spawn("MedievalGateRoomLight", room.At(point));
                        break;
                    case >= '1' and <= '4':
                        Spawn(kind.Furniture[cell - '1'], room.At(point));
                        break;
                }
            }
            RestoreFixtures(room);
            _mapSystem.InitializeMap(map);
            _memoryRooms[kind.ID] = room;
            return room;
        }
        catch
        {
            _mapSystem.DeleteMap(map);
            throw;
        }
    }
}
