using Content.Shared.Imperial.Medieval.NPCCombat;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    private bool TryGetBasicEntityShotPrototype(EntityUid uid, string fallback, out string ammo)
    {
        ammo = fallback;
        if (!TryComp<NpcRangedAttackComponent>(uid, out var npc))
            return true;

        if (!npc.UsesTravellingProjectile || !ProtoManager.TryIndex(npc.ProjectilePreset, out var preset) ||
            preset.Ammo is not { } projectile)
            return false;

        ammo = projectile.Id;
        return true;
    }
}
