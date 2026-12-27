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
            return 0;

        return (short)Math.Clamp(Math.Round(component.SleepLevel / component.MaxSleepLevel * 4.1f), 0, 4);
    }

    private void OnRefreshMovementSpeed(Entity<NeedSleepComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var sleepStage = GetSleepStage(ent.Comp);

        if (sleepStage == 4)
            args.ModifySpeed(0.75f);
    }
}
