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

    // Simulation timestamps decide coverage; input order breaks ties within a tick.
    // Receipt deadlines are checked separately by the caller.
    internal static bool IsAtOrBeforeImpact(TimeSpan time, long order, TimeSpan impact, long impactOrder) =>
        time < impact || (time == impact && order <= impactOrder);

    public bool TryGetInputTime(EntityUid user, ICommonSession session, GameTick inputTick, out TimeSpan inputTime,
        bool acceptStale = false, bool historicalRelease = false)
    {
        inputTime = _timing.CurTime;
        var currentTick = _timing.CurTick;
        if (inputTick == GameTick.Zero || inputTick > currentTick)
            return false;

        if (_net.IsClient)
        {
            var age = (currentTick.Value - (long)inputTick.Value) * _timing.TickPeriod.Ticks;
            inputTime -= TimeSpan.FromTicks(age);
            return true;
        }

        var stamp = new MeleeDefenseInputTimeEvent(session, inputTick, inputTime, historicalRelease);
        RaiseLocalEvent(user, ref stamp, true);
        // An unvalidated late press cannot become valid just because it arrived late.
        // A release is different: it must still clear the held state, but it is
        // timestamped at receipt so it cannot retroactively change pending hits.
        if (inputTick < currentTick && stamp.Time >= inputTime)
        {
            if (!acceptStale)
                return false;

            inputTime = _timing.CurTime;
            return true;
        }

        inputTime = stamp.Time;
        return true;
    }

    // Kept for callers outside the shared parry/block input pipeline that still
    // use the older press-specific name.
    public bool TryGetPressTime(EntityUid user, ICommonSession session, GameTick inputTick, out TimeSpan pressTime) =>
        TryGetInputTime(user, session, inputTick, out pressTime);
}

public readonly record struct DefenseCooldownCheck(TimeSpan PressTime, TimeSpan ReadyTime, TimeSpan Tolerance)
{
    public TimeSpan Remaining => ReadyTime - PressTime;
    public bool IsOnCooldown => Remaining > Tolerance;
    public bool UsedTolerance => Remaining > TimeSpan.Zero && !IsOnCooldown;
}
