using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Blocking;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class MedievalBlockStateComponent : Component
{
    [AutoNetworkedField] public EntityUid? ActiveItem;
    // Keep the last presentation interval after the simulation expires ActiveItem.
    [AutoNetworkedField] public EntityUid? VisualItem;
    [AutoNetworkedField, AutoPausedField] public TimeSpan ActiveFrom;
    [AutoNetworkedField, AutoPausedField] public TimeSpan ActiveUntil;
    [AutoNetworkedField, AutoPausedField] public TimeSpan NextActiveBlockTime;
    [AutoNetworkedField] public uint LastBlockInputId;
    public bool LingeringAfterHit;
    [AutoNetworkedField] public EntityUid? StanceShield;
    [AutoNetworkedField] public bool AddedClimbable;
}
