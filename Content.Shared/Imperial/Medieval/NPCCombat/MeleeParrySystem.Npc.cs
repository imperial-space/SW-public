using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage.Components;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.MeleeParry.Components;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;

namespace Content.Shared.MeleeParry;

public sealed partial class MeleeParrySystem
{
    [Dependency] private readonly ActionBlockerSystem _npcActionBlocker = default!;
    [Dependency] private readonly SharedTransformSystem _npcTransform = default!;

    public TimeSpan GetNpcParryDuration(NpcDefenseComponent npc) => RoundParryDuration(npc.ParryWindow);

    public bool IsNpcParryReady(EntityUid user, MapCoordinates incoming) =>
        GetReadyNpcParry(user, incoming) != null;

    private (EntityUid Item, MeleeParryStorageComponent Storage, MeleeParryComponent Parry, MeleeWeaponComponent Weapon)?
        GetReadyNpcParry(EntityUid user, MapCoordinates incoming)
    {
        var now = _timing.CurTime;
        if (!TryComp<MeleeParryStorageComponent>(user, out var storage) ||
            now < storage.NextParryTime || now < storage.VisualEnds)
            return null;

        if (GetPotentialParry(user, incoming) is not { } potential)
            return null;
        if (!TryComp<MeleeWeaponComponent>(potential.Item, out var weapon) || _useDelay.IsDelayed(potential.Item))
            return null;

        // The stance check can dispatch an interaction event. Use the storage read after it.
        return (potential.Item, potential.Storage, potential.Parry, weapon);
    }

    public bool TryStartNpcParry(EntityUid user, MapCoordinates incoming)
    {
        var now = _timing.CurTime;
        if (!_netMan.IsServer || !HasComp<ActiveNPCComponent>(user))
            return false;
        if (!TryComp<NpcDefenseComponent>(user, out var npc) || npc.ParryChance == null)
            return false;

        if (_blocking.GetGuard(user, now) is { Active: true } || !_npcActionBlocker.CanInteract(user, null))
            return false;
        if (CompOrNull<PoiseComponent>(user) is { HasPoiseBreakPenalties: true } ||
            CompOrNull<StaminaComponent>(user) is { Critical: true })
            return false;

        if (GetReadyNpcParry(user, incoming) is not { } ready)
            return false;

        var duration = GetNpcParryDuration(npc);
        if (duration <= TimeSpan.Zero)
            return false;

        var perfect = npc.AllowPerfectParry ? duration : TimeSpan.Zero;
        BeginParry(user, ready.Item, ready.Storage, ready.Parry, ready.Weapon, now,
            TimeSpan.FromSeconds(Math.Max(0f, npc.ParryCooldown)), perfect, duration);
        return true;
    }

    private bool TryFindParryItem(EntityUid user, out EntityUid item,
        [NotNullWhen(true)] out MeleeParryComponent? parry)
    {
        var held = _hands.GetActiveItem(user);
        if (TryComp<MeleeParryComponent>(held, out parry))
        {
            item = held.Value;
            return true;
        }

        var configured = CompOrNull<NpcDefenseComponent>(user)?.ParryChance != null;
        var granted = CompOrNull<NpcPlayerCombatComponent>(user)?.CanParryIntrinsically == true;
        if ((configured || granted) && TryComp<MeleeParryComponent>(user, out parry))
        {
            item = user;
            return true;
        }

        item = default;
        return false;
    }

    public bool CoversNpcParry(EntityUid user, MapCoordinates source)
    {
        if (!TryComp<NpcDefenseComponent>(user, out var npc))
            return true;
        var xform = Transform(user);
        var (position, facing) = _npcTransform.GetWorldPositionRotation(xform);
        var delta = source.Position - position;
        return source.MapId == xform.MapID && delta.LengthSquared() > 0.000001f &&
            Math.Abs(Angle.ShortestDistance(facing, delta.ToWorldAngle()).Degrees) <= npc.ParryArc * 0.5f;
    }

    public int GetParryArc(EntityUid user) =>
        TryComp<NpcDefenseComponent>(user, out var npc) ? (int) Math.Clamp(npc.ParryArc, 0f, 360f) : 360;

    public void ResetNpcParry(EntityUid user)
    {
        if (!TryComp<MeleeParryStorageComponent>(user, out var storage))
            return;

        storage.VisualWeapon = null;
        storage.VisualEnds = _timing.CurTime;
        Dirty(user, storage);
    }
}
