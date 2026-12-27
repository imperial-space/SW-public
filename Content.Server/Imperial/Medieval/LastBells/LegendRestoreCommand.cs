using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server.Imperial.Medieval.LastBells;

[AdminCommand(AdminFlags.Spawn)]
public sealed class LegendRestoreCommand : IConsoleCommand
{
    [Dependency] private readonly IEntitySystemManager _systems = default!;
    public string Command => "medievalrestorelegend";
    public string Description => Loc.GetString("legend-admin-description");
    public string Help => Loc.GetString("legend-admin-help");

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Help);
            return;
        }
        if (_systems.GetEntitySystem<LastBellsSystem>().RestoreLegend(args[0].ToUpperInvariant()))
            shell.WriteLine(Loc.GetString("legend-admin-success"));
        else
            shell.WriteError(Loc.GetString("legend-admin-denied"));
    }
}
