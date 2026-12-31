using System.Collections.Generic;
using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Ships.NpcShip;

/// <summary>
/// Marks a ship grid as controlled by the NPC ship AI.
/// </summary>
[RegisterComponent]
public sealed partial class NpcShipComponent : Component
{
    /// <summary>
    /// Distance at which the ship notices player ships.
    /// </summary>
    [DataField]
    public float AggroRange = 200f;

    /// <summary>
    /// Distance at which the ship gives up chasing its current target.
    /// </summary>
    [DataField]
    public float LeashRange = 320f;

    /// <summary>
    /// Preferred distance to keep from the target while firing.
    /// </summary>
    [DataField]
    public float PreferredDistance = 14f;

    /// <summary>
    /// Maximum distance at which the ship's cannons will fire.
    /// </summary>
    [DataField]
    public float FireRange = 90f;

    /// <summary>
    /// Half-angle cone in which a cannon may fire at the target.
    /// </summary>
    [DataField]
    public float FireConeDegrees = 16f;

    /// <summary>
    /// Delay between shots from the same cannon.
    /// </summary>
    [DataField]
    public float FireCooldown = 8f;

    /// <summary>
    /// How long an operator stays assigned to a cannon after it last had a firing solution.
    /// Prevents crew from abandoning a cannon (and cancelling a shot) while the ship turns.
    /// </summary>
    [DataField]
    public float CannonAimGraceSeconds = 2f;

    /// <summary>
    /// Buff to walk/sprint speed for every crew member while the captain is alive.
    /// </summary>
    [DataField]
    public float CaptainAliveSpeedMultiplier = 1.5f;

    /// <summary>
    /// Time a crew member spends taking a station after arriving at it.
    /// </summary>
    [DataField]
    public float StationManSeconds = 0.5f;

    /// <summary>
    /// Distance from a station at which a crew member starts operating it.
    /// Must cover diagonal stand tiles as well as cardinal ones.
    /// </summary>
    [DataField]
    public float StationInteractRange = 1.5f;

    /// <summary>
    /// Distance from a station at which a crew member stops operating it.
    /// </summary>
    [DataField]
    public float StationLeaveRange = 2.75f;

    /// <summary>
    /// Maximum time a crew member may spend walking to an assigned station.
    /// </summary>
    [DataField]
    public float StationMoveTimeoutSeconds = 15f;

    /// <summary>
    /// Delay before an empty station is assigned to another crew member after a failed attempt.
    /// </summary>
    [DataField]
    public float StationRetrySeconds = 0.5f;

    /// <summary>
    /// Time a cannon operator spends preparing a shot before the cannon fires.
    /// Kept short so the ship does not turn off the firing arc before the shot goes off.
    /// </summary>
    [DataField]
    public float CannonFireDoAfterSeconds = 0.5f;

    /// <summary>
    /// How far past the orbit radius the ship keeps closing in before it starts orbiting.
    /// </summary>
    [DataField]
    public float RangeTolerance = 4f;

    /// <summary>
    /// Extra distance beyond the target radius and the ship's half beam kept while orbiting.
    /// Leaves enough room for a large hull to turn broadside without clipping the target.
    /// </summary>
    [DataField]
    public float OrbitClearance = 3f;

    /// <summary>
    /// Extra distance beyond the target radius and the ship's half length at which the ship starts turning broadside.
    /// </summary>
    [DataField]
    public float ApproachClearance = 10f;

    /// <summary>
    /// How far ahead of the orbit radius the ship starts its final turn, per unit of current speed.
    /// Gives a slow-turning ship room to brake and swing broadside instead of overshooting the target.
    /// </summary>
    [DataField]
    public float OrbitTransitionSeconds = 15f;

    /// <summary>
    /// Minimum lead before the orbit radius at which the ship starts turning broadside.
    /// </summary>
    [DataField]
    public float OrbitTransitionMinLead = 10f;

    /// <summary>
    /// Extra distance beyond the transition distance before the ship stops orbiting and chases again.
    /// </summary>
    [DataField]
    public float OrbitExitHysteresis = 25f;

    /// <summary>
    /// How accurately the ship leads moving targets, from 0 to 1.
    /// Values below 1 smooth the target velocity estimate.
    /// </summary>
    [DataField]
    public float LeadingAccuracy = 0.8f;

    /// <summary>
    /// Maximum projectile flight time the AI considers worth firing at.
    /// </summary>
    [DataField]
    public float ProjectileLifetime = 10f;

    /// <summary>
    /// How often the list of cannons on the ship is refreshed.
    /// </summary>
    [DataField]
    public float WeaponRefreshInterval = 3f;

    /// <summary>
    /// Multiplier applied to the steering error.
    /// </summary>
    [DataField]
    public float TurnGain = 2f;

    /// <summary>
    /// How strongly the steering controller damps the ship's current angular velocity.
    /// </summary>
    [DataField]
    public float TurnDamping = 0.5f;

    /// <summary>
    /// Heading error above which the sails are turned neutral (sideways to the wind) while turning.
    /// </summary>
    [DataField]
    public float SailNeutralErrorDegrees = 85f;

    /// <summary>
    /// Heading error below which the sails are trimmed to the wind again.
    /// </summary>
    [DataField]
    public float SailForwardErrorDegrees = 55f;

    /// <summary>
    /// Assumed projectile speed used to lead moving targets.
    /// </summary>
    [DataField]
    public float ProjectileSpeed = 20f;

    /// <summary>
    /// Number of crew members spawned on the ship.
    /// </summary>
    [DataField]
    public int CrewCount = 10;

    /// <summary>
    /// How many of the spawned sailors wear an iron cuirass.
    /// </summary>
    [DataField]
    public int ArmoredCrewCount = 10;

    /// <summary>
    /// Prototype spawned as crew.
    /// </summary>
    [DataField]
    public EntProtoId CrewPrototype = "MedievalNpcShipPirate";

    /// <summary>
    /// Prototype spawned as the ship captain in the lower cabin.
    /// </summary>
    [DataField]
    public EntProtoId CaptainPrototype = "MedievalNpcShipCaptain";

    /// <summary>
    /// Local grid position where the captain is spawned (the lower cabin).
    /// </summary>
    [DataField]
    public Vector2 CaptainSpawnLocal = new(1.5f, -15.5f);

    /// <summary>
    /// Ammunition prototype loaded into the ship's cannons by the AI.
    /// </summary>
    [DataField]
    public EntProtoId AmmoPrototype = "MedievalCannonballShip";

    /// <summary>
    /// Whether this ship may target other NPC ships. Used by the duel test command.
    /// </summary>
    [DataField]
    public bool TargetNpcShips;

    /// <summary>
    /// Seconds without meaningful movement before the ship tries to turn away from whatever blocks it.
    /// </summary>
    [DataField]
    public float StuckSeconds = 6f;

    /// <summary>
    /// Distance the ship must cover within <see cref="StuckSeconds"/> to count as moving.
    /// </summary>
    [DataField]
    public float StuckDistance = 1.5f;

    /// <summary>
    /// Heading change within <see cref="StuckSeconds"/> that also counts as making progress.
    /// </summary>
    [DataField]
    public float StuckRotationDegrees = 1f;

    /// <summary>
    /// Time range for choosing a new random patrol heading.
    /// </summary>
    [DataField]
    public float PatrolTurnMinSeconds = 8f;

    [DataField]
    public float PatrolTurnMaxSeconds = 15f;

    /// <summary>
    /// Soft boundary around the spawn point for random patrol without enemies.
    /// </summary>
    [DataField]
    public float PatrolRadius = 60f;

    /// <summary>
    /// Fraction of the maximum ship speed the ship tries to keep while patrolling without enemies.
    /// </summary>
    [DataField]
    public float PatrolSpeedFactor = 1f;

    /// <summary>
    /// How far above the patrol cruise speed the ship goes before actively braking with the sails.
    /// </summary>
    [DataField]
    public float PatrolBrakeMargin = 1.5f;

    /// <summary>
    /// How far below the patrol cruise speed the ship goes before it stops braking.
    /// </summary>
    [DataField]
    public float PatrolResumeMargin = 1f;

    /// <summary>
    /// Fraction of the maximum ship speed the ship tries to keep while fighting a target.
    /// </summary>
    [DataField]
    public float CombatSpeedFactor = 1f;

    /// <summary>
    /// How far above the combat cruise speed the ship goes before actively braking with the sails.
    /// </summary>
    [DataField]
    public float CombatBrakeMargin = 1.5f;

    /// <summary>
    /// How far below the combat cruise speed the ship goes before it stops braking.
    /// </summary>
    [DataField]
    public float CombatResumeMargin = 1f;

    [DataField]
    public float BreakdownIntervalSeconds = 2f;

    [DataField]
    public int BreakdownTilesPerTick = 12;

    [DataField]
    public float BreakdownFloodPerDamagedTile = 12f;

    /// <summary>
    /// Maximum time spent turning away and backing off after a collision or getting stuck.
    /// </summary>
    [DataField]
    public float RecoveryMaxSeconds = 12f;

    /// <summary>
    /// How far the ship must move away from the collision point before normal navigation resumes.
    /// </summary>
    [DataField]
    public float RecoveryMinDistance = 5f;

    /// <summary>
    /// Heading error (in degrees) at which the ship is considered turned away and can raise its sails.
    /// </summary>
    [DataField]
    public float RecoveryAlignmentDegrees = 25f;

    /// <summary>
    /// How long the ship may try to turn away without moving before it starts rocking free with the sails.
    /// </summary>
    [DataField]
    public float RecoveryJostleAfterSeconds = 4f;

    /// <summary>
    /// How often the ship alternates forward and reverse thrust while trying to rock itself free.
    /// </summary>
    [DataField]
    public float RecoveryJostleSwitchSeconds = 2.5f;

    [ViewVariables]
    public bool AiInitialized;

    [ViewVariables]
    public bool Disabled;

    [ViewVariables]
    public bool HomeSet;

    [ViewVariables]
    public MapId HomeMap = MapId.Nullspace;

    [ViewVariables]
    public Vector2 HomePosition;

    [ViewVariables]
    public TimeSpan NextRetarget;

    [ViewVariables]
    public TimeSpan NextSteer;

    [ViewVariables]
    public TimeSpan NextStuckCheck;

    [ViewVariables]
    public Vector2 PatrolHeading;

    [ViewVariables]
    public bool PatrolReturning;

    [ViewVariables]
    public TimeSpan NextPatrolTurn;

    [ViewVariables]
    public TimeSpan NextWeaponRefresh;

    [ViewVariables]
    public bool Orbiting;

    [ViewVariables]
    public float OrbitSign = 1f;

    [ViewVariables]
    public float OrbitTransitionDistance;

    [ViewVariables]
    public int PreferredBroadsideSide;

    [ViewVariables]
    public Vector2 CurrentLeadingVelocity;

    [ViewVariables]
    public bool Recovering;

    [ViewVariables]
    public TimeSpan RecoveryStarted;

    [ViewVariables]
    public Vector2 RecoveryHeading;

    [ViewVariables]
    public EntityUid? RecoveryObstacle;

    [ViewVariables]
    public bool RecoveryReverse;

    [ViewVariables]
    public bool RecoveryJostling;

    [ViewVariables]
    public TimeSpan NextRecoveryJostleSwitch;

    [ViewVariables]
    public int StuckAttempts;

    [ViewVariables]
    public bool PatrolBraking;

    [ViewVariables]
    public bool CombatBraking;

    [ViewVariables]
    public bool SailsForward = true;

    [ViewVariables]
    public bool HelmBoostApplied;

    [ViewVariables]
    public bool HelmEverReady;

    [ViewVariables]
    public float BaseHelmTurnImpulseScalar = 20f;

    [ViewVariables]
    public float BaseHelmStabilizingImpulseScalar = 80f;

    [ViewVariables]
    public float BaseHelmMinMotionFactor = 0.25f;

    [ViewVariables]
    public float AvoidSign = 1f;

    [ViewVariables]
    public Vector2 RecoveryStartPosition;

    [ViewVariables]
    public TimeSpan RecoveryUntil;

    [ViewVariables]
    public Vector2 StuckCheckPosition;

    [ViewVariables]
    public float StuckCheckRotation;

    [ViewVariables]
    public EntityUid? Target;

    [ViewVariables]
    public readonly HashSet<EntityUid> Cannons = new();

    [ViewVariables]
    public readonly Dictionary<EntityUid, TimeSpan> CannonNextShot = new();

    [ViewVariables]
    public readonly Dictionary<EntityUid, TimeSpan> CannonAimValidUntil = new();

    [ViewVariables]
    public readonly List<EntityUid> Crew = new();

    /// <summary>
    /// Station entity -> crew member operating it.
    /// </summary>
    [ViewVariables]
    public readonly Dictionary<EntityUid, EntityUid> StationOperators = new();

    [ViewVariables]
    public readonly Dictionary<EntityUid, TimeSpan> StationRetryAfter = new();

    [ViewVariables]
    public readonly Dictionary<EntityUid, float> TreasureChestLifetimes = new();

    [ViewVariables]
    public EntityUid? Intruder;

    [ViewVariables]
    public EntityUid? Captain;

    [ViewVariables]
    public readonly List<EntityUid> TreasureChests = new();

    [ViewVariables]
    public readonly List<EntityUid> FogVisuals = new();

    [ViewVariables]
    public EntityUid? FogCarrier;

    [ViewVariables]
    public readonly List<EntityUid> TargetFogVisuals = new();

    [ViewVariables]
    public EntityUid? TargetFogCarrier;

    [ViewVariables]
    public EntityUid? TargetFogTarget;
}
