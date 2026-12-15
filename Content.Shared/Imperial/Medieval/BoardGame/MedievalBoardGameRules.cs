using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.BoardGame;

public static class MedievalBoardGameControls
{
    public const string Restart = "restart";
}

public enum MedievalBoardGameOutcome : byte
{
    Playing = 0,
    Win = 1,
    Draw = 2,
}

/// <summary>
/// One payload a client can send. Games choose what <see cref="Kind"/>, <see cref="A"/>, <see cref="B"/> and <see cref="C"/> mean.
/// </summary>
[Serializable, NetSerializable]
public struct MedievalBoardGameAction
{
    public byte Kind;
    public int A;
    public int B;
    public int C;
}

/// <summary>
/// Authoritative session passed into rules. Rules replace <see cref="Data"/> and the turn fields; they do not touch seats.
/// </summary>
public sealed class MedievalBoardGameSnapshot
{
    public byte[] Data = Array.Empty<byte>();
    public int TurnSeat;
    public MedievalBoardGameOutcome Outcome;
    public int WinnerSeat = -1;

    public static MedievalBoardGameSnapshot FromUi(MedievalBoardGameUiState state)
    {
        return new MedievalBoardGameSnapshot
        {
            Data = state.Data,
            TurnSeat = state.TurnSeat,
            Outcome = state.Outcome,
            WinnerSeat = state.WinnerSeat,
        };
    }
}

/// <summary>
/// Rules for one turn-based game.
/// A new game adds a rules class registered from a shared entity system, a client view registered in
/// <c>MedievalBoardGameViews</c>, a <c>medievalBoardGame</c> prototype with the same id, and an item with
/// <c>MedievalBoardGame</c>. The shell already lays the item out, opens the window, assigns seats and restarts.
/// <see cref="TryApply"/> runs only for the player sitting in <see cref="MedievalBoardGameSnapshot.TurnSeat"/>
/// when <see cref="RequiresTurn"/> is true. The rules themselves advance the turn.
/// </summary>
public abstract class MedievalBoardGameRules
{
    public abstract string Id { get; }

    public virtual int InitialTurnSeat => 0;

    public virtual bool RequiresTurn => true;

    public abstract byte[] CreateInitial();

    /// <summary>
    /// Fresh session after the restart control. <paramref name="previous"/> is the session being replaced.
    /// </summary>
    public virtual byte[] Restarted(byte[]? previous) => CreateInitial();

    public abstract bool TryApply(MedievalBoardGameSnapshot session, int seat, MedievalBoardGameAction action);

    public abstract IEnumerable<MedievalBoardGameAction> Highlights(MedievalBoardGameSnapshot session, MedievalBoardGameAction selection);

    public abstract string StatusLoc(MedievalBoardGameSnapshot session);

    /// <summary>
    /// Text for each recorded action, in order. The shell shows this beside the board.
    /// Called on the client, so the text can be localized.
    /// </summary>
    public virtual IEnumerable<string> MoveLog(IReadOnlyList<MedievalBoardGameAction> moves)
    {
        yield break;
    }

    public virtual bool TryControl(MedievalBoardGameSnapshot session, int? seat, string controlId)
    {
        return false;
    }
}

public static class MedievalBoardGameRulesRegistry
{
    private static readonly Dictionary<string, MedievalBoardGameRules> Rules = new();

    public static void Register(MedievalBoardGameRules rules)
    {
        Rules[rules.Id] = rules;
    }

    public static bool TryGet(string id, [NotNullWhen(true)] out MedievalBoardGameRules? rules)
    {
        return Rules.TryGetValue(id, out rules);
    }
}
