using Content.Shared.Bed.Sleep;
using Content.Shared.Inventory;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Network;

namespace Content.Shared.Imperial.Medieval.NeedSleep;

public sealed class SharedNeedSleepSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NeedSleepComponent, TryingToSleepEvent>(OnTryingToSleep);
        SubscribeLocalEvent<NeedSleepComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovementSpeed);
    }

    private void OnTryingToSleep(Entity<NeedSleepComponent> ent, ref TryingToSleepEvent args)
    {
        if (args.Cancelled || GetSleepStage(ent.Comp) == 4)
            return;

        if (!BlocksSleep(ent.Owner, "outerClothing") && !BlocksSleep(ent.Owner, "head"))
            return;

        args.Cancelled = true;
        if (_net.IsServer)
            _popup.PopupEntity(Loc.GetString("medieval-bed-armor-prevent-sleep"), ent.Owner, ent.Owner);
    }

    private bool BlocksSleep(EntityUid uid, string slot)
    {
        return _inventory.TryGetSlotEntity(uid, slot, out var item) &&
               !HasComp<AllowArmorSleepComponent>(item.Value);
    }

    public static short GetSleepStage(NeedSleepComponent component)
    {
        if (component.MaxSleepLevel <= 0f)
            return -1;

        var ratio = component.SleepLevel / component.MaxSleepLevel;
        if (ratio < 0.5f)
            return -1;

        var normalized = (ratio - 0.5f) / 0.5f;
        return (short)Math.Clamp((int)(normalized * 5f), 0, 4);
    }

    private void OnRefreshMovementSpeed(Entity<NeedSleepComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var sleepStage = GetSleepStage(ent.Comp);

        if (sleepStage == 4)
            args.ModifySpeed(0.75f);
    }
}
