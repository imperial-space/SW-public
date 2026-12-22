using System;
using System.Globalization;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Content.Shared.Administration;
using Robust.Shared.Maths;

namespace Content.Client.Imperial.Medieval.CameraShake;

[AnyCommand]
public sealed class CameraShakeCommand : IConsoleCommand
{
    [Dependency] private readonly IEntitySystemManager _systems = default!;
    public string Command => "medieval_shake";
    public string Description => "Test local combat camera shake.";
    public string Help => "medieval_shake <block|parry|poise> [damage=60] [headingDegrees=0]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 3 || args[0] is not ("block" or "parry" or "poise"))
        {
            shell.WriteLine(Help);
            return;
        }

        var damage = 60f;
        var heading = 0f;
        if (args.Length > 1 && !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out damage) ||
            args.Length > 2 && !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out heading) ||
            !float.IsFinite(damage) || !float.IsFinite(heading))
        {
            shell.WriteLine(Help);
            return;
        }

        var id = args[0] switch
        {
            "block" => "MedievalBlockImpact",
            "parry" => "MedievalParryImpact",
            _ => "MedievalPoiseBreak",
        };
        var strength = args[0] == "block" ? damage : 1f;
        var system = _systems.GetEntitySystem<CameraShakeSystem>();
        if (!system.Play(id, Angle.FromDegrees(heading), strength))
            shell.WriteLine("Shake is disabled, invalid or no local player is attached.");
    }
}
