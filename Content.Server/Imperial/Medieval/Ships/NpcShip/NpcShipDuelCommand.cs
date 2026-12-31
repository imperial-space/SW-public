using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

[AdminCommand(AdminFlags.Admin)]
public sealed class NpcShipDuelCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entManager = default!;

    public string Command => "npcshipsduel";
    public string Description => "Spawns two NPC ships broadside to each other at medium distance for testing.";
    public string Help => $"Usage: {Command} [distance] (default 100)";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var distance = 100f;
        if (args.Length > 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (args.Length == 1 &&
            (!float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out distance) ||
             !float.IsFinite(distance) ||
             distance <= 0f))
        {
            shell.WriteError(Help);
            return;
        }

        var npcShip = _entManager.System<NpcShipSystem>();
        var transform = _entManager.System<SharedTransformSystem>();

        MapId mapId;
        Vector2 center;

        if (shell.Player?.AttachedEntity is { Valid: true } player)
        {
            mapId = transform.GetMapId(player);
            center = transform.GetWorldPosition(player);
        }
        else if (!npcShip.TryGetRandomSeaMap(out mapId))
        {
            shell.WriteError("No sea map found.");
            return;
        }
        else
        {
            center = Vector2.Zero;
        }

        if (!npcShip.IsSeaMap(mapId))
        {
            shell.WriteError("You must be on a sea map to use this command.");
            return;
        }

        var oldShips = new List<EntityUid>();
        var query = _entManager.EntityQueryEnumerator<NpcShipComponent>();
        while (query.MoveNext(out var uid, out _))
            oldShips.Add(uid);

        foreach (var oldShip in oldShips)
        {
            if (!_entManager.Deleted(oldShip))
                _entManager.DeleteEntity(oldShip);
        }

        if (!npcShip.TrySpawnDuelShips(mapId, center, distance, out _, out _))
        {
            shell.WriteError("Failed to spawn duel ships: no suitable open water around the center.");
            return;
        }

        var actualDistance = Math.Clamp(distance, 48f, 180f);
        shell.WriteLine($"Spawned two NPC ships {actualDistance:0} m apart, broadside to each other.");
    }
}
