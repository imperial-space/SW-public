using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.SkeletonInvasion;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

public sealed partial class SkeletonProgressionSystem
{
    private void OnFieldInit(Entity<MorbiusFieldComponent> ent, ref MapInitEvent args)
    {
        var field = ent.Comp;
        field.Starts = _timing.CurTime + field.Delay;
        field.Ends = field.Starts + field.Duration;
        field.Next = field.Starts;
        if (field.Gift == "Ossuary")
            field.Next += field.Interval;
        if (field.Gift == "HollowPsalm")
            _sounds.PlayPvs(field.Bell, ent.Owner);
    }

    private void UpdateFields()
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MorbiusFieldComponent>();
        while (query.MoveNext(out var uid, out var field))
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (field.Next <= now && field.Next <= field.Ends)
            {
                if (field.Gift == "FalseTrail")
                    MoveDecoy(uid, field);
                else if (field.Gift != "HollowPsalm")
                    Pulse(uid, field);

                field.Next += field.Interval;
            }

            if (now >= field.Ends)
                QueueDel(uid);
        }
    }

    private void MoveDecoy(EntityUid uid, MorbiusFieldComponent field)
    {
        var origin = _transform.GetMapCoordinates(uid);
        var next = new MapCoordinates(origin.Position + field.Direction * field.DecoyStep, origin.MapId);
        if (field.Travelled >= field.DecoyRange ||
            !_interaction.InRangeUnobstructed(origin, next, field.DecoyStep + 0.01f))
        {
            QueueDel(uid);
            return;
        }

        _transform.SetCoordinates(uid, _transform.ToCoordinates(next));
        if ((int) field.Travelled != (int) (field.Travelled + field.DecoyStep))
            _sounds.PlayPvs(field.Rattle, uid);
        field.Travelled += field.DecoyStep;
    }

    private void Pulse(EntityUid uid, MorbiusFieldComponent field)
    {
        var center = _transform.GetMapCoordinates(uid);
        foreach (var target in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(uid).Coordinates,
                     field.Radius, LookupFlags.Uncontained))
        {
            var mob = target.Owner;
            if (_mobState.IsDead(mob) || !center.InRange(_transform.GetMapCoordinates(mob), field.Radius))
                continue;

            var follower = IsAntagonist(mob);
            switch (field.Gift)
            {
                case "Ossuary" when follower:
                    HealFollower(mob, field.Healing);
                    break;
                case "FuneralMarch" when follower:
                    EnsureComp<MorbiusStrideComponent>(mob).MarchUntil = _timing.CurTime + field.Linger;
                    break;
                case "GraveGrip" when !follower:
                    EnsureComp<MorbiusStrideComponent>(mob).GripUntil = _timing.CurTime + field.Linger;
                    break;
                case "RibBell" when !follower:
                    if (field.Victim == null)
                    {
                        field.Victim = mob;
                        var rune = Comp<MorbiusRuneComponent>(uid);
                        rune.HighlightUntil = _timing.CurTime + field.Linger;
                        Dirty(uid, rune);
                        _sounds.PlayPvs(field.Bell, uid);
                        Signal(Loc.GetString("morbius-bell"), uid, field.Linger);
                    }
                    if (field.Victim == mob)
                        EnsureComp<MorbiusStrideComponent>(mob).BellUntil = _timing.CurTime + field.Linger;
                    break;
            }
        }
    }

    private void HealFollower(EntityUid uid, int amount)
    {
        if (!TryComp<DamageableComponent>(uid, out var damageable))
            return;

        var heal = new DamageSpecifier();
        foreach (var (type, damage) in damageable.Damage.DamageDict)
        {
            if (damage > 0 && type != "Radiation")
                heal.DamageDict[type] = -amount;
        }

        if (!heal.Empty)
            _damage.TryChangeDamage(uid, heal, true, false, damageable);
    }

    private void UpdateStrides()
    {
        var query = EntityQueryEnumerator<MorbiusStrideComponent>();
        var now = _timing.CurTime;
        while (query.MoveNext(out var uid, out var stride))
        {
            var modifier = stride.MarchUntil > now ? stride.MarchMultiplier : 1f;
            if (stride.GripUntil > now)
                modifier *= stride.GripMultiplier;
            else if (stride.BellUntil > now)
                modifier *= stride.BellMultiplier;

            if (modifier != stride.Modifier)
            {
                stride.Modifier = modifier;
                Dirty(uid, stride);
                _movement.RefreshMovementSpeedModifiers(uid);
            }

            if (stride.MarchUntil <= now && stride.GripUntil <= now && stride.BellUntil <= now)
                RemCompDeferred<MorbiusStrideComponent>(uid);
        }
    }
}
