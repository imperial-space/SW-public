using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Shared constants for the ifrit possession minigame.
/// </summary>
public static class IfritPossessionMinigame
{
    public const float PlayerRadius = 0.035f;
    public const float SpikeRadius = 0.022f;
    public const float StateSendInterval = 0.033f;
}

public static class IfritPossessionOutcome
{
    public const int Ongoing = 0;
    public const int HostWon = 1;
    public const int IfritWon = 2;
    public const int Cancelled = 3;
}

public static class IfritPossessionAdvantage
{
    public const int None = 0;
    public const int Host = 1;
    public const int Ifrit = 2;
}

public static class IfritPossessionSoundCue
{
    public const byte SpikeSpawn = 0;
}

/// <summary>
/// Server -> client snapshot of the ifrit possession minigame for one of its two participants.
/// All positions are normalized to the 0..1 minigame box.
/// </summary>
[Serializable, NetSerializable]
public sealed class IfritPossessionStateEvent : EntityEventArgs
{
    public bool Active;
    public bool LocalIsHost;

    public float LocalX;
    public float LocalY;
    public float OpponentX;
    public float OpponentY;

    public int LocalLives;
    public int OpponentLives;
    public int LocalMaxLives;
    public int OpponentMaxLives;

    /// <summary>
    /// Flat spike array: x, y, velocityX, velocityY per spike.
    /// </summary>
    public float[] Spikes = System.Array.Empty<float>();

    public float TimeLeft;
    public float Countdown;
    /// <summary>
    /// Current spike acceleration/difficulty ramp, from 0 to 1.
    /// </summary>
    public float Difficulty;
    public float CursorMoveSpeed;
    public int Outcome;
    public int Advantage;
}

/// <summary>
/// Server -> client one-shot sound cue for the ifrit possession minigame.
/// </summary>
[Serializable, NetSerializable]
public sealed class IfritPossessionSoundEvent : EntityEventArgs
{
    public byte Cue;
}

/// <summary>
/// Client -> server cursor position inside the minigame box, normalized to 0..1.
/// </summary>
[Serializable, NetSerializable]
public sealed class IfritPossessionInputEvent : EntityEventArgs
{
    public float X;
    public float Y;
}

/// <summary>
/// Performed by the ifrit player to deliberately start a possession attempt.
/// </summary>
public sealed partial class IfritGuardianPossessionActionEvent : InstantActionEvent
{
}

/// <summary>
/// Performed by the disembodied owner of a possessed body to challenge the ifrit for it.
/// </summary>
public sealed partial class IfritGuardianReclaimBodyEvent : InstantActionEvent
{
}
