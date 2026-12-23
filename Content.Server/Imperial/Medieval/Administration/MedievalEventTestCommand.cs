using Content.Server.Administration;
using Content.Server.Imperial.Medieval.BoneCradle;
using Content.Server.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Administration;
using Content.Shared.Imperial.Medieval.Calendar;
using Robust.Shared.Console;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Administration;

[AdminCommand(AdminFlags.Host)]
public sealed class MedievalEventTestCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public string Command => "medeventtest";
    public string Description => Loc.GetString("cmd-medeventtest-desc");
    public string Help => string.Empty;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } actor)
        {
            shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
            return;
        }

        var calendar = _entities.System<CalendarSystem>();
        switch (args)
        {
            case ["next"] when calendar.TrySkipPhase():
            case ["calendar"]:
                shell.WriteLine(Loc.GetString("cmd-medeventtest-calendar",
                    ("day", calendar.CurrentDayNumber),
                    ("phase", calendar.CurrentDayType.ToString()),
                    ("days", string.Join(", ", calendar.DayDeck)),
                    ("nights", string.Join(", ", calendar.NightDeck))));
                return;
            case ["expire", var item] when _entities.TryParseNetEntity(item, out var gear) &&
                _entities.TryGetComponent<MorbiusGearExpiryComponent>(gear, out var expiry):
                expiry.DeleteAt = _timing.CurTime;
                shell.WriteLine(item);
                return;
            case [var action, var id] when _entities.TryParseNetEntity(id, out var uid) &&
                _entities.TryGetComponent<BoneCradleTeleportComponent>(uid, out var teleport) &&
                _entities.TryGetComponent<MorbiusEventRewardComponent>(uid, out var reward):
                if (action == "start" && teleport.GraceEndsAt > _timing.CurTime)
                {
                    teleport.GraceEndsAt = _timing.CurTime;
                    reward.NextReward = _timing.CurTime + reward.RewardInterval;
                }
                else if (action == "tick" && teleport.GraceEndsAt <= _timing.CurTime && reward.RewardsEnabled)
                    reward.NextReward = _timing.CurTime;
                else if (action != "status")
                {
                    shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
                    return;
                }

                shell.WriteLine(Loc.GetString("cmd-medeventtest-status",
                    ("grace", Math.Max(0, (teleport.GraceEndsAt - _timing.CurTime).TotalSeconds)),
                    ("next", Math.Max(0, (reward.NextReward - _timing.CurTime).TotalSeconds)),
                    ("end", Math.Max(0, (reward.RewardEnd - _timing.CurTime).TotalSeconds))));
                return;
        }

        if (args is ["parts"])
        {
            for (var i = 1; i <= 8; i++)
                Spawn(shell, actor, $"SkeletonSkullPart{i}");
            return;
        }

        var prototype = args switch
        {
            ["cradle"] => "MedievalBoneCradle",
            ["obelisk"] => "MedievalMorbiusObelisk",
            ["altar"] => "MedievalMorbiusAltar",
            ["shard"] => "MedievalPhylacteryShard",
            ["stand"] => "SkeletonSkullStand",
            ["part", var index] when int.TryParse(index, out var number) && number is >= 1 and <= 8 =>
                $"SkeletonSkullPart{number}",
            ["marker"] => "MedievalBarrierCurseSpawner",
            ["patient"] => "MobHuman",
            ["ghost"] => "MedievalMobPlagueGhostRole",
            _ => null,
        };
        if (prototype == null)
        {
            shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
            return;
        }

        Spawn(shell, actor, prototype);
    }

    private void Spawn(IConsoleShell shell, EntityUid actor, string prototype)
    {
        var coordinates = _entities.GetComponent<TransformComponent>(actor).Coordinates;
        var entity = _entities.SpawnEntity(prototype, coordinates);
        shell.WriteLine($"{prototype} {_entities.GetNetEntity(entity)}");
    }
}
