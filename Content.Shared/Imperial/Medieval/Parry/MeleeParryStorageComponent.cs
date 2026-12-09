using Robust.Shared.GameStates;

namespace Content.Shared.MeleeParry.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class MeleeParryStorageComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan NextParryTime = TimeSpan.Zero;

    [DataField, AutoNetworkedField]
    public float CooldownParry = 0.5f;

    [AutoNetworkedField, AutoPausedField]
    public TimeSpan VisualStarts;

    [AutoNetworkedField, AutoPausedField]
    public TimeSpan VisualEnds;

    /// <summary>The item that started this visual, even if the actor changes hands afterward.</summary>
    [AutoNetworkedField]
    public EntityUid? VisualWeapon;

    /// <summary>
    /// Last accepted input, restored with authoritative state during prediction.
    /// The engine's predictive event queue owns timing; this ID only rejects replays.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public uint LastParryInputId;
}

