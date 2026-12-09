using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    public void ConfigureIntrinsicRangedGun(Entity<GunComponent> gun, float projectileSpeed, float recovery)
    {
        gun.Comp.ProjectileSpeed = projectileSpeed;
        gun.Comp.FireRate = 1f / recovery;
        RefreshModifiers((gun.Owner, gun.Comp));
    }

    public void SetIntrinsicRangedRecovery(EntityUid uid, GunComponent gun, TimeSpan recovery)
    {
        gun.NextFire = Timing.CurTime + recovery;
        DirtyField(uid, gun, nameof(GunComponent.NextFire));
    }
}
