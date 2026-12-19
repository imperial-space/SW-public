using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Robust.Shared.Console;

namespace Content.Server.Imperial.Medieval.CombatSkills;

[AdminCommand(AdminFlags.Debug)]
public sealed class SetSkillHandCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entities = default!;
    public string Command => "setskillhand";
    public string Description => "Sets a character's preferred weapon skill hand for testing.";
    public string Help => "setskillhand <entity> <left|right>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2 || !_entities.TryParseNetEntity(args[0], out var uid) ||
            args[1] is not ("left" or "right"))
        {
            shell.WriteLine(Help);
            return;
        }
        _entities.System<CombatSkillSystem>().SetLeftHanded(uid.Value, args[1] == "left");
        shell.WriteLine($"Skill hand set to {args[1]}.");
    }
}
