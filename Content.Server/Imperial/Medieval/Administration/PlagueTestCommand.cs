using Content.Server.Administration;
using Content.Server.Imperial.Medieval.Immunity;
using Content.Server.Imperial.Medieval.Plague;
using Content.Shared.Administration;
using Content.Shared.Imperial.Medieval.Plague;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Robust.Shared.Console;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Administration;

[AdminCommand(AdminFlags.Host)]
public sealed class PlagueTestCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public string Command => "plaguetest";
    public string Description => Loc.GetString("cmd-plaguetest-desc");
    public string Help => string.Empty;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } actor)
        {
            shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
            return;
        }

        var plague = _entities.System<MedievalPlagueSystem>();
        var minds = _entities.System<SharedMindSystem>();
        switch (args)
        {
            case ["spirit"] when minds.TryGetMind(actor, out var mind, out var component):
                var coordinates = _entities.GetComponent<TransformComponent>(actor).Coordinates;
                var spirit = _entities.SpawnEntity("MedievalMobPlagueGhost", coordinates);
                minds.TransferTo(mind, spirit, true, mind: component);
                shell.WriteLine(_entities.GetNetEntity(spirit).ToString());
                return;
            case ["points", var value] when int.TryParse(value, out var points) && points > 0 &&
                _entities.TryGetComponent<MedievalPlagueGhostComponent>(actor, out var ghost) &&
                plague.TryChangePoints(actor, points, ghost):
                shell.WriteLine(Loc.GetString("cmd-plaguetest-points", ("points", ghost.Points)));
                return;
        }

        if (args.Length < 2 || !_entities.TryParseNetEntity(args[1], out var target) ||
            !_entities.HasComponent<MobStateComponent>(target))
        {
            shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
            return;
        }

        var uid = target.Value;
        _entities.TryGetComponent<MedievalPlagueInfectedComponent>(uid, out var infection);
        switch (args)
        {
            case ["infect", _]:
                plague.Infect(uid);
                break;
            case ["active", _, var minutes] when infection != null &&
                int.TryParse(minutes, out var age) && age is >= 0 and <= 1440:
                infection.IncubationRemaining = TimeSpan.Zero;
                infection.ActiveDiseaseTime = TimeSpan.FromMinutes(age);
                infection.NextUpdate = _timing.CurTime;
                break;
            case ["burden", _, var amount] when infection != null && int.TryParse(amount, out var burden) &&
                burden >= 0 && burden <= infection.MaximumBurden:
                plague.TryProgressInfection(uid, burden - infection.Burden, infection);
                break;
            case ["treat", _, var tier] when infection != null && int.TryParse(tier, out var power) && power is >= 1 and <= 4:
                plague.TryProgressInfection(uid, -1, "Water", power * 10);
                break;
            case ["status", _]:
                break;
            default:
                shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
                return;
        }

        _entities.TryGetComponent<MedievalPlagueInfectedComponent>(uid, out var current);
        _entities.TryGetComponent<MedievalPlaguePatientComponent>(uid, out var patient);
        _entities.TryGetComponent<MedievalImmunityComponent>(uid, out var immunity);
        shell.WriteLine(Loc.GetString("cmd-plaguetest-status",
            ("burden", current?.Burden ?? 0),
            ("seconds", current?.IncubationRemaining.TotalSeconds ?? 0),
            ("minutes", current?.ActiveDiseaseTime.TotalMinutes ?? 0),
            ("immunity", immunity?.Immunity ?? 0),
            ("rate", patient?.BurdenRate ?? 0),
            ("symptoms", patient == null ? "" : string.Join(", ", patient.Symptoms.Keys))));
    }
}
