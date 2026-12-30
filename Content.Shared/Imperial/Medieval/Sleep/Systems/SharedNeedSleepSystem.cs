using Content.Shared.Movement.Systems;

namespace Content.Shared.Imperial.Medieval.NeedSleep;

public abstract class SharedNeedSleepSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NeedSleepComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovementSpeed);
    }

    public short GetSleepStage(NeedSleepComponent component)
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
