using Content.Shared.Imperial.Medieval.Archery;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    internal bool TryPeekCrossbowBolt(EntityUid weapon, out QueuedArcheryAmmo ammo)
    {
        ammo = default;
        if (!TryComp<BallisticAmmoProviderComponent>(weapon, out var provider))
            return false;

        // Use the same order as OnBallisticTakeAmmo without consuming or spawning a cartridge.
        if (provider.Entities.Count > 0)
        {
            ammo = new QueuedArcheryAmmo(GetNetEntity(provider.Entities[^1]));
            return true;
        }

        if (provider.UnspawnedCount <= 0 || provider.Proto is not { } prototype)
            return false;

        ammo = new QueuedArcheryAmmo(null, prototype.Id, provider.UnspawnedCount);
        return true;
    }

    internal bool IsCrossbowLoading(MedievalBowChargeComponent charge) =>
        charge.LoadingBolt is { } load && TryGetEntity(load.Loader, out var loader) &&
        _doAfter.IsRunning(loader.Value, load.DoAfterIndex);
}
