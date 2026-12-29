using System;
using System.Linq;
using Content.Server.Administration;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Administration;
using Content.Shared.Ghost;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.SpeakWithDead;

internal static class SpeakWithDeadCommandHelpers
{
    public static bool TryResolveEntity(IEntityManager entMan, IConsoleShell shell, string raw, out EntityUid uid)
    {
        uid = default;

        if (!NetEntity.TryParse(raw, out var netId) || !entMan.TryGetEntity(netId, out var found))
        {
            shell.WriteError($"Invalid entity UID: {raw}");
            return false;
        }

        uid = found.Value;
        return true;
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SpeakWithDeadMemoryCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entMan = default!;

    public string Command => "swd_memory";
    public string Description => "Show the Speak with Dead memory snapshot of an entity.";
    public string Help => $"Usage: {Command} <entity>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (!SpeakWithDeadCommandHelpers.TryResolveEntity(_entMan, shell, args[0], out var uid))
            return;

        if (!_entMan.TryGetComponent<SpeakWithDeadComponent>(uid, out var memory))
        {
            shell.WriteError("Entity has no Speak with Dead memory snapshot.");
            return;
        }

        var meta = _entMan.GetComponent<MetaDataComponent>(uid);
        shell.WriteLine($"Speak with Dead memory: {memory.DeadName} ({meta.EntityName}, {_entMan.GetNetEntity(uid)})");
        shell.WriteLine($"  Gender: {memory.Gender}; Age: {memory.Age?.ToString() ?? "-"}; DeathDay: {memory.DeathDay?.ToString() ?? "-"}");
        shell.WriteLine($"  Job: {memory.JobName ?? "-"}; Faction: {memory.FactionName ?? "-"}; Religion: {memory.Religion ?? "-"}");
        shell.WriteLine($"  Language: {memory.LanguageName ?? memory.Language}; LastWords: {memory.LastWords ?? "-"}");
        shell.WriteLine($"  Killer: {memory.KillerName ?? "-"} (entity: {memory.KillerEntity?.ToString() ?? "-"}); Suicide: {memory.Suicide}");
        shell.WriteLine($"  LastDamager: {memory.LastDamagerName ?? "-"} (entity: {memory.LastDamager?.ToString() ?? "-"})");
        shell.WriteLine($"  LastWeapon: {memory.LastWeaponName ?? "-"}; DamageTypes: {string.Join(", ", memory.LastDamageTypes)}");
        shell.WriteLine($"  LastSpokenPartner: {memory.LastSpokenPartnerName ?? "-"}");
        shell.WriteLine($"  CarriedItems: {string.Join(", ", memory.CarriedItems)}");
        shell.WriteLine($"  NearbyPeople: {string.Join(", ", memory.NearbyPeople)}");
        shell.WriteLine($"  KilledNames: {string.Join(", ", memory.KilledNames)}");
        shell.WriteLine($"  TestAnswerMode: {memory.TestAnswerMode}");

        if (memory.LifeLog.Count == 0)
        {
            shell.WriteLine("  LifeLog: (empty)");
        }
        else
        {
            shell.WriteLine($"  LifeLog ({memory.LifeLog.Count}):");
            for (var i = 0; i < memory.LifeLog.Count; i++)
                shell.WriteLine($"    {i + 1}. {memory.LifeLog[i]}");
        }

        if (_entMan.TryGetComponent<SpeakWithDeadKnowledgeComponent>(uid, out var knowledge))
        {
            shell.WriteLine($"  Facts ({knowledge.Facts.Count}):");
            for (var i = 0; i < knowledge.Facts.Count; i++)
            {
                var fact = knowledge.Facts[i];
                shell.WriteLine($"    {i + 1}. revealToEnemies={fact.RevealToEnemies}; keywords=[{string.Join(", ", fact.Keywords)}]; answer=\"{fact.Answer}\"");
            }
        }
        else
        {
            shell.WriteLine("  Facts: (none)");
        }
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SpeakWithDeadResetCooldownCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entMan = default!;

    public string Command => "swd_resetcooldown";
    public string Description => "Reset the Speak with Dead action cooldown on an entity.";
    public string Help => $"Usage: {Command} <entity>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (!SpeakWithDeadCommandHelpers.TryResolveEntity(_entMan, shell, args[0], out var uid))
            return;

        if (!_entMan.HasComponent<ActionsComponent>(uid))
        {
            shell.WriteError("Entity has no actions.");
            return;
        }

        var actions = _entMan.System<SharedActionsSystem>();
        var reset = 0;
        foreach (var action in actions.GetActions(uid))
        {
            if (_entMan.GetComponent<MetaDataComponent>(action.Owner).EntityPrototype?.ID != "SpeakWithDeadAction")
                continue;

            actions.RemoveCooldown(action.Owner);
            reset++;
        }

        if (reset == 0)
            shell.WriteError("No SpeakWithDeadAction found on this entity.");
        else
            shell.WriteLine($"Reset Speak with Dead cooldown for {reset} action(s).");
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SpeakWithDeadFactsCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entMan = default!;

    public string Command => "swd_facts";
    public string Description => "List, clear or add custom Speak with Dead facts for an entity.";
    public string Help =>
        $"Usage: {Command} <entity> list | clear | add <keywords> <answer...> | addpublic <keywords> <answer...> " +
        "(keywords are comma-separated; addpublic reveals the fact even to enemies).";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2)
        {
            shell.WriteError(Help);
            return;
        }

        if (!SpeakWithDeadCommandHelpers.TryResolveEntity(_entMan, shell, args[0], out var uid))
            return;

        var sub = args[1].ToLowerInvariant();
        var knowledge = _entMan.EnsureComponent<SpeakWithDeadKnowledgeComponent>(uid);

        switch (sub)
        {
            case "list":
                shell.WriteLine($"Facts for {_entMan.GetComponent<MetaDataComponent>(uid).EntityName} ({knowledge.Facts.Count}):");
                for (var i = 0; i < knowledge.Facts.Count; i++)
                {
                    var fact = knowledge.Facts[i];
                    shell.WriteLine($"  {i + 1}. revealToEnemies={fact.RevealToEnemies}; keywords=[{string.Join(", ", fact.Keywords)}]; answer=\"{fact.Answer}\"");
                }
                return;

            case "clear":
                var cleared = knowledge.Facts.Count;
                knowledge.Facts.Clear();
                shell.WriteLine($"Cleared {cleared} fact(s).");
                return;

            case "add":
            case "addpublic":
                if (args.Length < 4)
                {
                    shell.WriteError(Help);
                    return;
                }

                var keywords = args[2]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToList();
                var answer = string.Join(" ", args.Skip(3)).Trim();

                if (keywords.Count == 0 || string.IsNullOrWhiteSpace(answer))
                {
                    shell.WriteError("Keywords and answer must not be empty.");
                    return;
                }

                knowledge.Facts.Add(new SpeakWithDeadFact
                {
                    Keywords = keywords,
                    Answer = answer,
                    RevealToEnemies = sub == "addpublic",
                });
                shell.WriteLine($"Added fact with {keywords.Count} keyword(s) (revealToEnemies={sub == "addpublic"}).");
                return;

            default:
                shell.WriteError(Help);
                return;
        }
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SpeakWithDeadTestModeCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entMan = default!;

    public string Command => "swd_testmode";
    public string Description => "Toggle admin test answer mode for a corpse: instant oracle answers, unlimited questions.";
    public string Help => $"Usage: {Command} <entity> [on|off|toggle]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1 || args.Length > 2)
        {
            shell.WriteError(Help);
            return;
        }

        if (!SpeakWithDeadCommandHelpers.TryResolveEntity(_entMan, shell, args[0], out var uid))
            return;

        if (!_entMan.TryGetComponent<SpeakWithDeadComponent>(uid, out var memory))
        {
            shell.WriteError("Entity has no Speak with Dead memory snapshot.");
            return;
        }

        bool enabled;
        if (args.Length == 1 || args[1].Equals("toggle", StringComparison.OrdinalIgnoreCase))
        {
            enabled = !memory.TestAnswerMode;
        }
        else if (args[1].Equals("on", StringComparison.OrdinalIgnoreCase) ||
                 args[1].Equals("true", StringComparison.OrdinalIgnoreCase) ||
                 args[1] == "1")
        {
            enabled = true;
        }
        else if (args[1].Equals("off", StringComparison.OrdinalIgnoreCase) ||
                 args[1].Equals("false", StringComparison.OrdinalIgnoreCase) ||
                 args[1] == "0")
        {
            enabled = false;
        }
        else
        {
            shell.WriteError(Help);
            return;
        }

        memory.TestAnswerMode = enabled;
        shell.WriteLine($"Speak with Dead test mode {(enabled ? "enabled" : "disabled")} for {_entMan.GetComponent<MetaDataComponent>(uid).EntityName}.");
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SpeakWithDeadNextGhostCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entMan = default!;
    [Dependency] private readonly IPlayerManager _players = default!;

    public string Command => "swd_nextghost";
    public string Description => "Send the next Speak with Dead question to the selected ghost instead of the corpse's owner.";
    public string Help => $"Usage: {Command} <player|userId|netEntity> | clear";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Help);
            return;
        }

        var system = _entMan.System<SpeakWithDeadSystem>();

        if (args[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            system.ClearNextGhostTarget();
            shell.WriteLine("Next Speak with Dead ghost target cleared.");
            return;
        }

        ICommonSession? session = null;
        if (NetEntity.TryParse(args[0], out var netId) && _entMan.TryGetEntity(netId, out var entity))
            session = _players.Sessions.FirstOrDefault(s => s.AttachedEntity == entity);

        if (session == null)
        {
            var matches = _players.Sessions.Where(s =>
                s.UserId.ToString().Equals(args[0], StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.Name, args[0], StringComparison.OrdinalIgnoreCase) ||
                (s.AttachedEntity is { } attached &&
                 _entMan.GetComponent<MetaDataComponent>(attached).EntityName.Contains(args[0], StringComparison.OrdinalIgnoreCase))).ToList();

            if (matches.Count == 1)
                session = matches[0];
            else if (matches.Count > 1)
            {
                shell.WriteError("Multiple players match; specify userId or netEntity.");
                return;
            }
        }

        if (session == null)
        {
            shell.WriteError($"Player '{args[0]}' not found.");
            return;
        }

        if (session.AttachedEntity is not { Valid: true } ghost || !_entMan.HasComponent<GhostComponent>(ghost))
        {
            shell.WriteError("Selected player is not a ghost.");
            return;
        }

        system.SetNextGhostTarget(session.UserId);
        shell.WriteLine($"Next Speak with Dead question will be sent to {session.Name} ({session.UserId}).");
    }
}
