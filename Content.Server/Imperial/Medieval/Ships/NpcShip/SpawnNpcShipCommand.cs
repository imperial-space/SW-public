using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

[AdminCommand(AdminFlags.Admin)]
public sealed class SpawnNpcShipCommand : IConsoleCommand
{
    private const string EventRule = "MedievalPirateBossShipEvent";

    [Dependency] private readonly IEntityManager _entManager = default!;

    public string Command => "npcship";
    public string Description => "Starts the pirate boss ship game event.";
    public string Help => $"Usage: {Command}";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length > 0)
        {
            shell.WriteError(Help);
            return;
        }

        var ticker = _entManager.System<GameTicker>();
        var ruleUid = ticker.AddGameRule(EventRule);
        if (!ticker.StartGameRule(ruleUid))
        {
            shell.WriteError("Failed to start the pirate boss ship event.");
            return;
        }

        shell.WriteLine("Started the pirate boss ship event. The ship will spawn shortly on open water of a sea map.");
    }
}
