using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Blocking;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class MedievalBlockStateComponent : Component
{
    [AutoNetworkedField] public EntityUid? ActiveItem;
    // Keep the last presentation interval after the simulation expires ActiveItem.
    [AutoNetworkedField] public EntityUid? VisualItem;
    [AutoNetworkedField] public int BlockDisplayWidth;
    [AutoNetworkedField] public bool Hasty;
    [AutoNetworkedField] public bool ActivationPending;
    [AutoNetworkedField, AutoPausedField] public TimeSpan ActiveFrom;
    [AutoNetworkedField, AutoPausedField] public TimeSpan ActiveUntil;
    [AutoNetworkedField, AutoPausedField] public TimeSpan NextActiveBlockTime;
    // The block key remains held after the timed active window so the server can
    // transition to passive blocking without relying on key-repeat messages.
    [AutoNetworkedField] public bool BlockInputHeld;
    [AutoNetworkedField] public uint HeldBlockInputId;
    [AutoNetworkedField] public EntityUid? HeldBlockItem;
    [AutoNetworkedField, AutoPausedField] public TimeSpan HeldPassiveFrom;
    [AutoNetworkedField] public uint LastBlockInputId;
    [AutoNetworkedField] public bool InterceptedAttack;
    [AutoNetworkedField] public bool AwaitingBlockOutcome;
    [AutoNetworkedField, AutoPausedField] public TimeSpan OffBalanceFrom;
    [AutoNetworkedField, AutoPausedField] public TimeSpan OffBalanceUntil;
    [AutoNetworkedField] public float BlockMovementMultiplier = 1f;
    [AutoNetworkedField] public float BlockTurningMultiplier = 1f;
    [AutoNetworkedField] public bool StanceCollisionSuspended;
    public int PendingMeleeContacts;
    [AutoNetworkedField] public EntityUid? StanceShield;
    [AutoNetworkedField] public bool AddedClimbable;

    // Resource checkpoints are prediction state. Between checkpoints both sides
    // derive the balance from simulation time, without dirtying it every tick.
    [ViewVariables, AutoNetworkedField] public float GuardPowerCapacity;
    [ViewVariables, AutoNetworkedField] public float GuardPowerAtCheckpoint;
    [ViewVariables, AutoNetworkedField, AutoPausedField] public TimeSpan GuardPowerCheckpointTime;
    [ViewVariables, AutoNetworkedField] public float GuardPowerRate;
    // Separate from the time interval: recovery must run exactly once, even if
    // no blocking item is equipped when the debuff expires.
    [ViewVariables, AutoNetworkedField] public bool GuardPowerBroken;
    [ViewVariables, AutoNetworkedField] public float GuardPowerBreakRecoveryFraction = 1f;
}
