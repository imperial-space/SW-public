using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    public void ConfigureIntrinsicRangedGun(Entity<GunComponent> gun, float projectileSpeed, float recovery, SoundSpecifier? releaseSound)
    {
        gun.Comp.ProjectileSpeed = projectileSpeed;
        gun.Comp.FireRate = 1f / recovery;
        gun.Comp.SoundGunshot = releaseSound;
        RefreshModifiers((gun.Owner, gun.Comp));
    }

    public void SetIntrinsicRangedRecovery(EntityUid uid, GunComponent gun, TimeSpan recovery)
    {
        gun.NextFire = Timing.CurTime + recovery;
        DirtyField(uid, gun, nameof(GunComponent.NextFire));
    }

    public bool CanReleaseIntrinsicRanged(EntityUid user, GunComponent gun)
    {
        if (!CanShoot(gun) || !_actionBlockerSystem.CanAttack(user))
            return false;

        var prevention = new ShotAttemptedEvent { User = user, Used = (user, gun) };
        RaiseLocalEvent(user, ref prevention);
        if (prevention.Cancelled)
            return false;

        var attempt = new AttemptShootEvent(user, null);
        RaiseLocalEvent(user, ref attempt);
        if (attempt.Cancelled && attempt.Message != null)
            PopupSystem.PopupClient(attempt.Message, user);

        return !attempt.Cancelled;
    }

    public bool SpendIntrinsicRangedAmmo(EntityUid user)
    {
        if (!TryComp<BasicEntityAmmoProviderComponent>(user, out var ammo) || ammo.Count is not > 0 ||
            !ChangeBasicEntityAmmoCount(user, -1, ammo))
            return false;

        _recharge.Reset(user);
        return true;
    }
}
