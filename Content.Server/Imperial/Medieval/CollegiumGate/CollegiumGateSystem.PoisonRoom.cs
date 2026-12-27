using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Imperial.Medieval.CollegiumGate;
using Content.Shared.Mobs.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

public sealed partial class CollegiumGateSystem
{
    private static readonly TimeSpan PoisonWarning = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan PoisonDuration = TimeSpan.FromSeconds(12);
    private static readonly ProtoId<DamageTypePrototype> PoisonDamage = "Poison";

    private void UpdatePoisonRoom(CollegiumGateRun run, CollegiumGateMechanismComponent device)
    {
        var room = Comp<CollegiumGatePoisonRoomComponent>(device.Owner);
        var now = _timing.CurTime;
        if (!room.Triggered)
        {
            if (!HasPoisonRoomOccupant(run, device))
                return;

            room.Triggered = true;
            GateSound(device.Gate, "gate_knock");
            GateSound(device.Owner, "gates_close");
            run.Discovered.Add(device.Cell);
            device.FiresAt = now + PoisonWarning;
            device.ActiveUntil = device.FiresAt + PoisonDuration;
            device.Puzzle = CreateOperatorPuzzle(device);
            var x = device.Cell.X + 1;
            var y = device.Cell.Y + 1;
            var seconds = (int) PoisonWarning.TotalSeconds;
            TellInside(run, "collegium-gate-vent-alert", ("x", x), ("y", y), ("seconds", seconds));
            if (TryComp<CollegiumGateComponent>(device.Gate, out var gate) &&
                gate.Operator is { } operatorUid && OperatorPresent(device.Gate, operatorUid))
            {
                var alert = Loc.GetString("collegium-gate-vent-operator", ("x", x), ("y", y), ("seconds", seconds));
                _popup.PopupEntity(alert, device.Gate, operatorUid);
            }
        }

        if (now >= device.ActiveUntil)
        {
            ReleasePoisonRoom(device);
            TellInside(run, "collegium-gate-vent-expired");
            return;
        }

        var center = CollegiumLabyrinth.Center(device.Cell);
        foreach (var neighbor in run.Layout.Passages[device.Cell])
        {
            if (room.Bars.ContainsKey(neighbor))
                continue;

            var doorway = At(run.Grid, center + (neighbor - device.Cell) * 5);
            var occupied = false;
            foreach (var entity in _gateLookup.GetEntitiesInRange<MobStateComponent>(doorway, 0.8f))
            {
                if (_mobs.IsDead(entity.Owner))
                    continue;

                occupied = true;
                break;
            }

            if (!occupied)
                room.Bars.Add(neighbor, Spawn("MedievalCollegiumGateBarrier", doorway));
        }

        if (device.FiresAt != TimeSpan.Zero)
        {
            if (now < device.FiresAt)
                return;

            device.FiresAt = TimeSpan.Zero;
            GateSound(device.Owner, "magic-shipenie");
            room.Effect = Spawn("MedievalCollegiumGatePoisonMist", Room(run, device.Cell));
            TellInside(run, "collegium-gate-vent-poisoning");
        }

        var elapsed = PoisonDuration - (device.ActiveUntil - now);
        var potency = Math.Clamp((int) elapsed.TotalSeconds / 3, 0, 3);
        var damage = new DamageSpecifier(_prototypes.Index(PoisonDamage), 5 + run.Offer.Danger + potency * 2);
        foreach (var explorer in run.Inside)
        {
            if (IsInside(run, explorer) && !_mobs.IsDead(explorer) && CurrentRoom(run, explorer) == device.Cell)
            {
                _damage.TryChangeDamage(explorer, damage, origin: device.Owner);
                _jitter.DoJitter(explorer, TimeSpan.FromSeconds(1.2), true, amplitude: 3f + potency);
            }
        }
    }

    private bool HasPoisonRoomOccupant(CollegiumGateRun run, CollegiumGateMechanismComponent device)
    {
        var center = Room(run, device.Cell).Position;
        foreach (var explorer in run.Inside)
        {
            if (!IsInside(run, explorer) || _mobs.IsDead(explorer))
                continue;

            var position = _transform.ToCoordinates(run.Grid, _transform.GetMapCoordinates(explorer)).Position;
            var offset = position - center;
            if (MathF.Abs(offset.X) < 2.5f && MathF.Abs(offset.Y) < 2.5f)
                return true;
        }
        return false;
    }

    private void ReleasePoisonRoom(CollegiumGateMechanismComponent device)
    {
        var room = Comp<CollegiumGatePoisonRoomComponent>(device.Owner);
        foreach (var barrier in room.Bars.Values)
            QueueDel(barrier);
        room.Bars.Clear();
        if (room.Effect is { } effect)
            QueueDel(effect);
        room.Effect = null;
        Disable(device);
    }

    private void ClearPoisonRooms(CollegiumGateRun run)
    {
        foreach (var uid in run.Mechanisms.Values)
            if (TryComp<CollegiumGateMechanismComponent>(uid, out var device) && device.Kind == GateMechanismKind.Vent && device.Enabled)
                ReleasePoisonRoom(device);
    }
}
