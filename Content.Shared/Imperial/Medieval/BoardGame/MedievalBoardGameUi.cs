using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.BoardGame;

[Serializable, NetSerializable]
public enum MedievalBoardGameUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class MedievalBoardGameUiState : BoundUserInterfaceState
{
    public string GameId = "";
    public byte[] Data = Array.Empty<byte>();
    public int TurnSeat;
    public MedievalBoardGameOutcome Outcome;
    public int WinnerSeat = -1;
    public NetEntity[] Seats = Array.Empty<NetEntity>();
    public string[] SeatNames = Array.Empty<string>();
    public MedievalBoardGameAction[] Moves = Array.Empty<MedievalBoardGameAction>();
}

[Serializable, NetSerializable]
public sealed class MedievalBoardGameSitMessage(int seat) : BoundUserInterfaceMessage
{
    public int Seat = seat;
}

[Serializable, NetSerializable]
public sealed class MedievalBoardGameActionMessage(MedievalBoardGameAction action) : BoundUserInterfaceMessage
{
    public MedievalBoardGameAction Action = action;
}

[Serializable, NetSerializable]
public sealed class MedievalBoardGameControlMessage(string controlId) : BoundUserInterfaceMessage
{
    public string ControlId = controlId;
}
