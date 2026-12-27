using Content.Shared.Examine;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Content.Shared.Interaction;
using Content.Shared.StepTrigger.Systems;
using System.Linq;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem
{
    [Dependency] private readonly StepTriggerSystem _gateStepTrigger = default!;

    private static bool IsMechanismDiscovered(CollegiumGateRun run, CollegiumGateMechanismComponent device) =>
        (device.Kind != GateMechanismKind.Vent || device.FiresAt != TimeSpan.Zero || device.ActiveUntil != TimeSpan.Zero) &&
        (run.Discovered.Contains(device.Cell) ||
            (device.OtherSide is { } other && run.Discovered.Contains(other)));

    private bool TryOperateMechanism(CollegiumGateRun run, int index, bool puzzleSolved = false)
    {
        if (!run.Mechanisms.TryGetValue(index, out var device) ||
            !TryComp<CollegiumGateMechanismComponent>(device, out var mechanism) ||
            !mechanism.Enabled || !IsMechanismDiscovered(run, mechanism) ||
            (!puzzleSolved && HasOperatorPuzzle(mechanism.Kind)))
            return false;

        var cell = run.Discovered.Contains(mechanism.Cell) ? mechanism.Cell : mechanism.OtherSide ?? mechanism.Cell;
        if (mechanism.Kind == GateMechanismKind.Seal)
        {
            if (_timing.CurTime < mechanism.PoweredUntil)
                return false;
            mechanism.PoweredUntil = _timing.CurTime + TimeSpan.FromSeconds(15);
            GateSound(device, "Effects/rune-spawn");
            GateSound(mechanism.Gate, "magic_craft");
            TellInside(run, "collegium-gate-seal-awake", ("x", cell.X + 1), ("y", cell.Y + 1));
            return true;
        }

        if (mechanism.Kind == GateMechanismKind.Cipher)
            return false;

        var trap = mechanism.Kind is GateMechanismKind.Trap or GateMechanismKind.Mine or GateMechanismKind.Alarm;
        if (trap && (_timing.CurTime >= mechanism.PreparedUntil || mechanism.FiresAt != TimeSpan.Zero))
            return false;

        var costsCharge = trap || mechanism.Kind == GateMechanismKind.Arc;
        if ((costsCharge && run.RemoteCharges == 0) || _timing.CurTime < mechanism.PoweredUntil)
            return false;

        switch (mechanism.Kind)
        {
            case GateMechanismKind.Relay:
                mechanism.PoweredUntil = _timing.CurTime + TimeSpan.FromSeconds(15);
                TellInside(run, "collegium-gate-relay-notice", ("x", cell.X + 1), ("y", cell.Y + 1));
                break;
            case GateMechanismKind.Shutter:
                if (mechanism.Blocker is not { } blocker)
                    return false;

                mechanism.Blocker = null;
                QueueDel(blocker);
                mechanism.PoweredUntil = _timing.CurTime + TimeSpan.FromSeconds(8);
                TellInside(run, "collegium-gate-shutter-opened", ("x", cell.X + 1), ("y", cell.Y + 1));
                break;
            case GateMechanismKind.Arc:
                mechanism.FiresAt = TimeSpan.Zero;
                mechanism.ActiveUntil = TimeSpan.Zero;
                mechanism.PoweredUntil = _timing.CurTime + TimeSpan.FromSeconds(12);
                _gateLight.SetEnabled(device, false);
                TellInside(run, "collegium-gate-arc-muted", ("x", cell.X + 1), ("y", cell.Y + 1));
                break;
            default:
                Disable(mechanism);
                TellInside(run, "collegium-gate-safe-passage", ("x", cell.X + 1), ("y", cell.Y + 1));
                break;
        }

        GateSound(mechanism.Gate, "lockpick_succes");
        if (mechanism.Enabled)
            GateSound(device, mechanism.Kind == GateMechanismKind.Shutter ? "gates_open" : "magic_craft");
        if (costsCharge && run.RemoteCharges > 0)
            run.RemoteCharges--;
        return true;
    }


    private void OnDeviceUsed(Entity<CollegiumGateMechanismComponent> device, ref ActivateInWorldEvent args)
    {
        if (!args.Handled)
            args.Handled = UseDevice(device.Comp, args.User, device.Owner);
    }

    private void OnClueUsed(Entity<CollegiumGateClueComponent> clue, ref ActivateInWorldEvent args)
    {
        if (!args.Handled && TryComp<CollegiumGateMechanismComponent>(clue.Comp.Mechanism, out var mechanism))
            args.Handled = UseDevice(mechanism, args.User, clue.Owner);
    }

    private bool UseDevice(CollegiumGateMechanismComponent device, EntityUid user, EntityUid control)
    {
        if (!CanReach(user, control) || !device.Enabled ||
            !TryGetRun(device.Gate, device.Revision, out var gate, out var run) || !CanExtract(run, user))
            return false;

        if (device.Kind == GateMechanismKind.Vent)
            return false;

        if (_ui.IsUiOpen(control, CollegiumGateUiKey.Device, user) ||
            _ui.TryOpenUi(control, CollegiumGateUiKey.Device, user))
        {
            GateSound(control, "Foliant/page_turn");
            run.Discovered.Add(CurrentRoom(run, user));
            Publish(gate);
        }
        return true;
    }

    private int RemainingSeconds(TimeSpan until) =>
        Math.Max(0, (int) Math.Ceiling((until - _timing.CurTime).TotalSeconds));

    private void UpdateFieldWindow(CollegiumGateRun run, CollegiumGateMechanismComponent device)
    {
        if (device.Kind == GateMechanismKind.Vent)
            return;
        GateDeviceState? state = null;
        UpdateSide(device.Owner);
        if (device.BackDial is { } back && Exists(back))
            UpdateSide(back);

        void UpdateSide(EntityUid control)
        {
            if (!_ui.IsUiOpen(control, CollegiumGateUiKey.Device))
                return;
            if (!device.Enabled || !CanManagePuzzle(run))
            {
                _ui.CloseUi(control, CollegiumGateUiKey.Device);
                return;
            }

            state ??= new GateDeviceState(device.Id + 1, device.Kind, Has(run, GateModifier.Cryptic) ? 6 : 4,
                device.Entered.ToArray(), RemainingSeconds(device.Cooldown), RemainingSeconds(device.PoweredUntil),
                RemainingSeconds(device.PreparedUntil), RemainingSeconds(device.FiresAt > device.ActiveUntil
                    ? device.FiresAt : device.ActiveUntil), RemainingSeconds(device.RequestUntil));
            _ui.SetUiState(control, CollegiumGateUiKey.Device, state);
        }
    }

    private void OnFieldInput(EntityUid control, CollegiumGateMechanismComponent device, GateDeviceInput input)
    {
        var user = input.Actor;
        if (!device.Enabled || device.Kind == GateMechanismKind.Vent ||
            !_ui.IsUiOpen(control, CollegiumGateUiKey.Device, user) || !CanReach(user, control) ||
            !TryGetRun(device.Gate, device.Revision, out var gate, out var run) || !CanExtract(run, user))
            return;

        var now = _timing.CurTime;
        switch (input.Action)
        {
            case GateDeviceAction.Request:
                if (now < device.RequestUntil)
                    return;
                device.RequestUntil = now + TimeSpan.FromSeconds(8);
                GateSound(gate.Owner, "soft_bell_ding");
                GateSound(control, "Effects/rune-spawn");
                break;

            case GateDeviceAction.Activate when device.Kind == GateMechanismKind.Relay:
                if (now >= device.PoweredUntil)
                    return;
                Disable(device);
                break;

            case GateDeviceAction.Activate when device.Kind is GateMechanismKind.Trap or GateMechanismKind.Alarm or GateMechanismKind.Mine:
                if (device.FiresAt != TimeSpan.Zero || now < device.PreparedUntil)
                    return;
                device.PreparedUntil = now + TimeSpan.FromSeconds(10);
                GateSound(control, "ant_trapreload");
                GateSound(gate.Owner, "soft_bell_ding");
                break;

            case GateDeviceAction.Clear when device.Kind == GateMechanismKind.Cipher:
                if (device.CodeProgress == 0 || input.Step != device.CodeProgress)
                    return;
                device.Entered.Clear();
                GateSound(control, "lockpick_next");
                break;

            case GateDeviceAction.Rune when device.Kind is GateMechanismKind.Seal or GateMechanismKind.Cipher:
                if (now < device.Cooldown || input.Step != device.CodeProgress ||
                    input.Rune < 1 || input.Rune > (Has(run, GateModifier.Cryptic) ? 6 : 4))
                    return;

                if (device.Kind == GateMechanismKind.Seal && now >= device.PoweredUntil)
                    return;

                device.Entered.Add(input.Rune);
                // Do not reveal whether individual digits match the operator's code.
                if (device.Kind == GateMechanismKind.Cipher && device.CodeProgress < device.Code.Length)
                    GateSound(control, "lockpick_next");
                else if (device.Kind == GateMechanismKind.Seal ? input.Rune == device.Rune : device.Entered.SequenceEqual(device.Code))
                    Disable(device);
                else
                {
                    device.Entered.Clear();
                    device.Cooldown = now + TimeSpan.FromSeconds(4);
                    GateSound(control, "lockpick_no");
                }
                break;
            default:
                return;
        }

        if (!device.Enabled)
            _popup.PopupEntity(Loc.GetString("collegium-gate-cipher-open", ("number", device.Id + 1)), control, user);
        Publish(gate);
    }

    private void OnClueExamined(Entity<CollegiumGateClueComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryComp<CollegiumGateMechanismComponent>(entity.Comp.Mechanism, out var device))
            return;

        DescribeDevice(device, args);
    }

    private void OnDeviceExamined(Entity<CollegiumGateMechanismComponent> entity, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            DescribeDevice(entity.Comp, args);
    }

    private void DescribeDevice(CollegiumGateMechanismComponent device, ExaminedEvent args)
    {
        if (!device.Enabled || device.Kind == GateMechanismKind.Vent)
            return;

        args.PushText(Loc.GetString("collegium-gate-field-id", ("number", device.Id + 1)));
        var key = device.Kind == GateMechanismKind.Seal ? "clue" : device.Kind.ToString().ToLowerInvariant() + "-examine";
        args.PushText(Loc.GetString("collegium-gate-" + key));
    }

    private void OnEndpointExamined(Entity<CollegiumGateEndpointComponent> endpoint, ref ExaminedEvent args)
    {
        if (TryGetRun(endpoint.Comp.Gate, endpoint.Comp.Revision, out _, out var run))
            args.PushText(Loc.GetString("collegium-gate-time-warning", ("seconds", SecondsLeft(run))));
    }

    private void OnTrapAttempt(Entity<CollegiumGateMechanismComponent> device, ref StepTriggerAttemptEvent args)
    {
        if (CanTriggerTrap(device.Comp, args.Tripper, out _, out _))
            args.Continue = true;
    }

    private bool CanTriggerTrap(CollegiumGateMechanismComponent mechanism, EntityUid tripper,
        out Entity<CollegiumGateComponent> gate, out CollegiumGateRun run)
    {
        gate = default;
        run = default!;
        var now = _timing.CurTime;
        return mechanism.Enabled && now >= mechanism.Cooldown && now >= mechanism.PoweredUntil &&
            mechanism.FiresAt == TimeSpan.Zero && mechanism.ActiveUntil <= now && _mobs.IsAlive(tripper) &&
            TryGetRun(mechanism.Gate, mechanism.Revision, out gate, out run) && CanExtract(run, tripper);
    }

    private void OnTrapStep(Entity<CollegiumGateMechanismComponent> device, ref StepTriggeredOnEvent args)
    {
        var mechanism = device.Comp;
        var now = _timing.CurTime;
        if (!CanTriggerTrap(mechanism, args.Tripper, out var gate, out var run))
            return;

        mechanism.PreparedUntil = TimeSpan.Zero;
        GateSound(device.Owner, "trap-activated");
        if (mechanism.Kind == GateMechanismKind.Trap)
        {
            mechanism.Cooldown = now + TimeSpan.FromSeconds(4);
            FirePressurePlate(run, mechanism, args.Tripper);
            return;
        }

        if (mechanism.Kind is not (GateMechanismKind.Alarm or GateMechanismKind.Mine or GateMechanismKind.Arc))
            return;

        var delay = mechanism.Kind switch
        {
            GateMechanismKind.Mine => 0.5,
            GateMechanismKind.Alarm => 2,
            _ => 1,
        };
        var warning = mechanism.Kind switch
        {
            GateMechanismKind.Mine => "MedievalEffectDragonTailTrailFire",
            GateMechanismKind.Arc => "MedievalBarrierChargeSparks",
            _ => "MedievalEffectDragonTailTrailNecro",
        };
        Spawn(warning, Transform(device.Owner).Coordinates);
        mechanism.FiresAt = now + TimeSpan.FromSeconds(delay);
        var deadline = mechanism.FiresAt;
        Robust.Shared.Timing.Timer.Spawn(TimeSpan.FromSeconds(delay), () =>
        {
            if (!Exists(mechanism.Owner) || !mechanism.Enabled || mechanism.FiresAt != deadline ||
                !TryGetRun(mechanism.Gate, mechanism.Revision, out var current, out var active) || !CanManagePuzzle(active))
                return;

            FireTrap(active, mechanism);
            Publish(current);
        });
        run.Discovered.Add(mechanism.Cell);
        _gateLight.SetEnabled(device.Owner, true);
        TellInside(run, "collegium-gate-hazard-warning", ("x", mechanism.Cell.X + 1),
            ("y", mechanism.Cell.Y + 1), ("seconds", delay));
        Publish(gate);
    }

    private void Disable(CollegiumGateMechanismComponent device)
    {
        if (device.FiresAt == TimeSpan.Zero && device.Kind != GateMechanismKind.Mine)
            GateSound(device.Owner, device.Blocker != null ? "gates_open" : "lockpick_succes");
        device.Enabled = false;
        device.Puzzle = null;
        device.PoweredUntil = TimeSpan.Zero;
        device.FiresAt = TimeSpan.Zero;
        device.ActiveUntil = TimeSpan.Zero;
        if (device.Kind is GateMechanismKind.Trap or GateMechanismKind.Alarm or GateMechanismKind.Mine or GateMechanismKind.Arc)
            _gateStepTrigger.SetActive(device.Owner, false);
        if (device.Kind is GateMechanismKind.Alarm or GateMechanismKind.Mine or GateMechanismKind.Arc)
            _gateLight.SetEnabled(device.Owner, false);
        if (device.Blocker is { } blocker)
            QueueDel(blocker);
    }
}
