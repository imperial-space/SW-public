using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Parry;

public sealed class MeleeDefenseInputSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;

    public static TimeSpan ClampTolerance(float seconds) => float.IsFinite(seconds)
        ? TimeSpan.FromSeconds(Math.Clamp(seconds, 0f, 0.1f))
        : TimeSpan.Zero;

    public DefenseCooldownCheck CheckCooldown(TimeSpan pressTime, TimeSpan readyTime, TimeSpan serverTolerance) =>
        new(pressTime, readyTime, _net.IsServer ? serverTolerance : TimeSpan.Zero);

    public static uint NextInputId(uint previous)
    {
        var next = unchecked(previous + 1);
        return next == 0 ? 1 : next;
    }

    public static bool IsNewInput(uint input, uint previous) =>
        input != 0 && (previous == 0 || unchecked((int)(input - previous)) > 0);

    public bool TryGetPressTime(EntityUid user, ICommonSession session, GameTick inputTick, out TimeSpan pressTime)
    {
        pressTime = _timing.CurTime;
        var currentTick = _timing.CurTick;
        if (inputTick == GameTick.Zero || inputTick > currentTick)
            return false;

        if (_net.IsClient)
        {
            var age = (currentTick.Value - (long)inputTick.Value) * _timing.TickPeriod.Ticks;
            pressTime -= TimeSpan.FromTicks(age);
            return true;
        }

        var stamp = new MeleeDefenseInputTimeEvent(session, inputTick, pressTime);
        RaiseLocalEvent(user, ref stamp, true);
        // An unvalidated late press cannot become ready just because it arrived late.
        if (inputTick < currentTick && stamp.Time >= pressTime)
            return false;

        pressTime = stamp.Time;
        return true;
    }
}

public readonly record struct DefenseCooldownCheck(TimeSpan PressTime, TimeSpan ReadyTime, TimeSpan Tolerance)
{
    public TimeSpan Remaining => ReadyTime - PressTime;
    public bool IsOnCooldown => Remaining > Tolerance;
    public bool UsedTolerance => Remaining > TimeSpan.Zero && !IsOnCooldown;
}
