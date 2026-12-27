using System.Linq;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem
{
    private bool CanManagePuzzle(CollegiumGateRun run) =>
        run.Phase is CollegiumGatePhase.Entry or CollegiumGatePhase.Expedition && _timing.CurTime < run.Deadline;

    private static bool HasOperatorPuzzle(GateMechanismKind kind) =>
        kind is GateMechanismKind.Relay or GateMechanismKind.Shutter or GateMechanismKind.Vent;

    private bool TryGetPuzzleDevice(CollegiumGateRun run, int index, out CollegiumGateMechanismComponent device)
    {
        if (run.Mechanisms.TryGetValue(index, out var uid) &&
            TryComp<CollegiumGateMechanismComponent>(uid, out var mechanism) &&
            IsMechanismDiscovered(run, mechanism) && mechanism.Enabled && HasOperatorPuzzle(mechanism.Kind) &&
            _timing.CurTime >= mechanism.PoweredUntil)
        {
            device = mechanism;
            return true;
        }

        device = default!;
        return false;
    }

    private bool BeginOperatorPuzzle(CollegiumGateRun run, int index)
    {
        if (!TryGetPuzzleDevice(run, index, out var device))
            return false;

        device.Puzzle ??= CreateOperatorPuzzle(device);
        return true;
    }

    private GateOperatorPuzzle CreateOperatorPuzzle(CollegiumGateMechanismComponent device)
    {
        var ticket = ++device.PuzzleSerial;
        var choices = new[] { 1, 2, 3, 4 };
        switch (device.Kind)
        {
            case GateMechanismKind.Relay:
                var first = _random.Next(2, 10);
                var second = _random.Next(1, 8);
                var sum = first + second;
                choices = new[] { sum, sum - 2, sum + 1, sum + 3 }.OrderBy(_ => _random.Next()).ToArray();
                return new GateOperatorPuzzle(GatePuzzleKind.Sum, ticket, [sum], choices)
                {
                    First = first,
                    Second = second,
                };
            case GateMechanismKind.Shutter:
                return new GateOperatorPuzzle(GatePuzzleKind.Sequence, ticket, choices.OrderBy(_ => _random.Next()).Take(3).ToArray(), choices)
                {
                    PreviewUntil = _timing.CurTime + TimeSpan.FromSeconds(4),
                };
            default:
                var answers = new int[5];
                for (var i = 0; i < answers.Length; i++)
                {
                    var previous = i == 0 ? 0 : answers[i - 1];
                    answers[i] = choices.Where(value => value != previous).OrderBy(_ => _random.Next()).First();
                }
                return new GateOperatorPuzzle(GatePuzzleKind.Wires, ticket, answers, choices.OrderBy(_ => _random.Next()).ToArray());
        }
    }

    private void SubmitOperatorPuzzle(CollegiumGateRun run, int index, int ticket, int choice, EntityUid operatorUid)
    {
        if (!TryGetPuzzleDevice(run, index, out var device) || device.Puzzle is not { } puzzle ||
            puzzle.Ticket != ticket || _timing.CurTime < puzzle.PreviewUntil || _timing.CurTime < puzzle.RetryAt ||
            !puzzle.Choices.Contains(choice))
            return;

        if (puzzle.Answers[puzzle.Progress] != choice)
        {
            device.Puzzle = CreateOperatorPuzzle(device);

            device.Puzzle!.RetryAt = _timing.CurTime + TimeSpan.FromSeconds(1);
            GateSound(device.Gate, "lockpick_no");
            _popup.PopupEntity(Loc.GetString("collegium-gate-puzzle-wrong"), operatorUid, operatorUid);
            return;
        }

        GateSound(device.Gate, "lockpick_next");
        if (++puzzle.Progress < puzzle.Answers.Length)
            return;

        device.Puzzle = null;
        if (device.Kind == GateMechanismKind.Vent)
        {
            GateSound(device.Gate, "magic_craft");
            ReleasePoisonRoom(device);
            TellInside(run, "collegium-gate-vent-cleared");
        }
        else
            TryOperateMechanism(run, index, puzzleSolved: true);
    }

    private GatePuzzleView? DescribeOperatorPuzzle(GateOperatorPuzzle? puzzle)
    {
        if (puzzle == null)
            return null;

        var previewSeconds = Math.Max(0, (int) Math.Ceiling((puzzle.PreviewUntil - _timing.CurTime).TotalSeconds));
        return new GatePuzzleView(puzzle.Kind, puzzle.Ticket,
            puzzle.Kind == GatePuzzleKind.Wires ? (puzzle.Answers[puzzle.Progress] + 2) % 4 + 1 : puzzle.First, puzzle.Second,
            puzzle.Progress, previewSeconds > 0 ? string.Join("", puzzle.Answers) : string.Empty, previewSeconds,
            puzzle.Choices[0], puzzle.Choices[1], puzzle.Choices[2], puzzle.Choices.Length == 4 ? puzzle.Choices[3] : 0);
    }
}
