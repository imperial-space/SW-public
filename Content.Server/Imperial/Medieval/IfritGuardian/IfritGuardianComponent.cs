namespace Content.Server.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Drives periodic attempts by a bound ifrit guardian to break free and take over its host's body.
/// </summary>
[RegisterComponent]
public sealed partial class IfritGuardianComponent : Component
{
    /// <summary>
    /// Automatic possession attempt interval when no player controls the ifrit.
    /// </summary>
    [DataField]
    public float AutoAttemptInterval = 900f;

    /// <summary>
    /// Countdown before spikes start appearing, in seconds.
    /// </summary>
    [DataField]
    public float CountdownDuration = 3f;

    /// <summary>
    /// Maximum duration of one possession minigame in seconds.
    /// </summary>
    [DataField]
    public float MinigameDuration = 60f;

    /// <summary>
    /// How fast cursors follow the mouse target, in normalized box units per second.
    /// </summary>
    [DataField]
    public float CursorMoveSpeed = 6f;

    /// <summary>
    /// Base number of lives each side has in the minigame.
    /// </summary>
    [DataField]
    public int BaseLives = 3;

    /// <summary>
    /// Extra lives granted to the side with the advantage.
    /// </summary>
    [DataField]
    public int AdvantageBonusLives = 2;

    /// <summary>
    /// Intelligence level at or above which the host is considered highly intelligent.
    /// </summary>
    [DataField]
    public int HighIntelligenceThreshold = 12;

    /// <summary>
    /// Intelligence level at or below which the host is considered low intelligent.
    /// </summary>
    [DataField]
    public int LowIntelligenceThreshold = 8;

    /// <summary>
    /// Total damage at or below which the host is considered unwounded.
    /// </summary>
    [DataField]
    public float UnwoundedMaxDamage;

    /// <summary>
    /// Total damage at or above which the host is considered heavily wounded.
    /// </summary>
    [DataField]
    public float WoundedDamageThreshold = 40f;

    [DataField]
    public float SpikeSpeedMin = 0.35f;

    [DataField]
    public float SpikeSpeedMax = 0.7f;

    [DataField]
    public float SpikeSpawnIntervalStart = 0.9f;

    [DataField]
    public float SpikeSpawnIntervalEnd = 0.45f;

    /// <summary>
    /// How long nobody needs to lose a life before the minigame starts getting harder.
    /// </summary>
    [DataField]
    public float DifficultyRampDelay = 6f;

    /// <summary>
    /// How long it takes to reach maximum difficulty after the ramp delay expires.
    /// </summary>
    [DataField]
    public float DifficultyRampDuration = 18f;

    /// <summary>
    /// Maximum spike speed multiplier reached at full difficulty.
    /// </summary>
    [DataField]
    public float DifficultyMaxSpeedMultiplier = 1.9f;

    /// <summary>
    /// Minimum spike spawn interval multiplier reached at full difficulty.
    /// </summary>
    [DataField]
    public float DifficultyMinIntervalMultiplier = 0.5f;

    [ViewVariables]
    public TimeSpan? NextAutoAttemptTime;
}
