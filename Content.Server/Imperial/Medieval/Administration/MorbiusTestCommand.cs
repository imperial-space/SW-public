using System.Linq;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.GameTicking.Rules.SkeletonSpawn;
using Content.Server.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Administration;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Mind;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.Administration;

[AdminCommand(AdminFlags.Host)]
public sealed class MorbiusTestCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    public string Command => "morbtest";
    public string Description => Loc.GetString("cmd-morbtest-desc");
    public string Help => string.Empty;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { AttachedEntity: { } actor } session ||
            !_entities.System<SharedMindSystem>().TryGetMind(actor, out var mind, out var component))
        {
            shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
            return;
        }

        if (args is ["list"])
        {
            foreach (var upgrade in _prototypes.EnumeratePrototypes<SkeletonUpgradePrototype>().OrderBy(x => x.ID))
                shell.WriteLine($"{upgrade.ID} ({upgrade.Cost}) {Loc.GetString(upgrade.Name)} [{string.Join(", ", upgrade.Required)}]");
            return;
        }

        if (args is ["body"])
        {
            var ticker = _entities.System<GameTicker>();
            var rule = ticker.AddGameRule("MedievalSkeletonSpawnRule");
            _entities.GetComponent<SkeletonSpawnRuleComponent>(rule).Performer = actor;
            ticker.StartGameRule(rule);
            return;
        }

        var system = _entities.System<SkeletonProgressionSystem>();
        if (!_entities.TryGetComponent<SkeletonProgressionComponent>(actor, out var body) ||
            !system.IsAntagonist(actor))
        {
            shell.WriteError(Loc.GetString("cmd-morbtest-role"));
            return;
        }

        switch (args)
        {
            case ["points", var value] when int.TryParse(value, out var points) && system.AddPoints(actor, points):
                break;
            case ["reset"] when system.TryResetUpgrades((mind, component)):
                break;
            case ["buy", var id] when body.AvailableUpgrades.Contains(id):
                var message = new SkeletonBuyUpgradeMessage(id) { Actor = actor, UiKey = SkeletonProgressionUiKey.Key };
                _entities.EventBus.RaiseLocalEvent(actor, message);
                break;
            case []:
            case ["status"]:
                break;
            default:
                shell.WriteError(Loc.GetString("cmd-medieval-debug-failed"));
                return;
        }

        foreach (var state in _entities.AllEntities<SkeletonProgressionRoundComponent>())
        {
            if (!state.Comp.Accounts.TryGetValue(session.UserId, out var account))
                continue;

            shell.WriteLine(Loc.GetString("cmd-morbtest-status",
                ("points", account.Points),
                ("spent", account.PurchasedUpgrades.Values.Sum()),
                ("hires", string.Join(", ", account.RecruitedBranches)),
                ("bought", string.Join(", ", account.PurchasedUpgrades.Keys))));
            return;
        }
    }
}
