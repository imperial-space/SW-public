using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.BoardGame;

/// <summary>
/// Declares a turn-based game: how many sides it has and which confirmed buttons the shell shows.
/// The rules class and the client view register themselves under the same id.
/// </summary>
[Prototype("medievalBoardGame")]
public sealed partial class MedievalBoardGamePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public List<MedievalBoardGameSeat> Seats = new();

    /// <summary>
    /// Buttons under the board. The id <see cref="MedievalBoardGameControls.Restart"/> is handled by the session
    /// and keeps the current seats. Any other id is forwarded to the rules.
    /// </summary>
    [DataField]
    public List<MedievalBoardGameControl> Controls = new();

    /// <summary>
    /// When false, the shell hides the move list. The game still keeps its position.
    /// </summary>
    [DataField]
    public bool ShowMoves = true;
}

[DataDefinition]
public sealed partial class MedievalBoardGameSeat
{
    [DataField]
    public string Id = "";

    [DataField]
    public LocId Name;

    [DataField]
    public LocId Join;

    [DataField]
    public LocId Leave;

    [DataField]
    public LocId Empty;
}

[DataDefinition]
public sealed partial class MedievalBoardGameControl
{
    [DataField]
    public string Id = "";

    [DataField]
    public LocId Text;

    [DataField]
    public LocId ConfirmText;

    [DataField]
    public bool Confirm;

    /// <summary>
    /// Spectators can see the button, but only someone sitting at the board can press it.
    /// </summary>
    [DataField]
    public bool PlayersOnly;
}
