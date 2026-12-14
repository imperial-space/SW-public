using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.BoardGame;

/// <summary>
/// A portable board. While it is folded it is an ordinary item. Once it is laid out on the ground the players can
/// open it and sit down. The match itself stays on this component, so closing the window does not reset it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalBoardGameComponent : Component
{
    [DataField(required: true)]
    public ProtoId<MedievalBoardGamePrototype> Game;

    [DataField, AutoNetworkedField]
    public bool LaidOut;

    public EntityUid?[] Seats = Array.Empty<EntityUid?>();

    public byte[] Data = Array.Empty<byte>();

    public int TurnSeat;

    public MedievalBoardGameOutcome Outcome;

    public int WinnerSeat = -1;

    public List<MedievalBoardGameAction> Moves = new();
}
