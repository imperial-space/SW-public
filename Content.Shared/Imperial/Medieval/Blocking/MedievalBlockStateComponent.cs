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
    [AutoNetworkedField] public uint LastBlockInputId;
    [AutoNetworkedField] public bool InterceptedAttack;
    [AutoNetworkedField] public bool AwaitingBlockOutcome;
    [AutoNetworkedField, AutoPausedField] public TimeSpan OffBalanceFrom;
    [AutoNetworkedField, AutoPausedField] public TimeSpan OffBalanceUntil;
    [AutoNetworkedField] public float BlockMovementMultiplier = 1f;
    [AutoNetworkedField] public float BlockTurningMultiplier = 1f;
    [AutoNetworkedField] public bool StanceCollisionSuspended;
    public bool LingeringAfterHit;
    public int PendingMeleeContacts;
    [AutoNetworkedField] public EntityUid? StanceShield;
    [AutoNetworkedField] public bool AddedClimbable;
}
