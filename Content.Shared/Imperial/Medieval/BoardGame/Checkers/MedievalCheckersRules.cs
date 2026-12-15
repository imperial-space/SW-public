using Content.Shared.Imperial.Medieval.BoardGame;

namespace Content.Shared.Imperial.Medieval.BoardGame.Checkers;

public enum MedievalCheckersPiece : byte
{
    None = 0,
    Man = 1,
    King = 2,
}

public enum MedievalCheckersResult : byte
{
    Playing = 0,
    WhiteWin = 1,
    BlackWin = 2,
}

public static class MedievalCheckers
{
    public static byte Encode(MedievalCheckersPiece piece, bool black)
    {
        return (byte)((byte)piece | (black ? 0x80 : 0));
    }

    public static MedievalCheckersPiece Piece(byte value)
    {
        return (MedievalCheckersPiece)(value & 0x7F);
    }

    public static bool IsBlack(byte value)
    {
        return (value & 0x80) != 0;
    }

    public static int File(int square)
    {
        return square % 8;
    }

    public static int Rank(int square)
    {
        return square / 8;
    }
}

/// <summary>
/// Russian draughts. Dark squares only. Men move forward, capture in every direction.
/// Kings slide and capture along a diagonal. A capture must be taken and continued with the same piece.
/// A man that reaches the last rank becomes a king at once and keeps capturing as a king.
/// Captured pieces stay on the board until the sequence ends, and the same piece cannot be jumped twice.
/// </summary>
public sealed class MedievalCheckersPosition
{
    public byte[] Squares = new byte[64];
    public bool WhiteToMove = true;
    public MedievalCheckersResult Result;
    public int Chain = -1;
    public ulong Doomed;

    public bool IsDoomed(int square)
    {
        return (Doomed & (1UL << square)) != 0;
    }

    public MedievalCheckersPosition Copy()
    {
        return new MedievalCheckersPosition
        {
            Squares = (byte[])Squares.Clone(),
            WhiteToMove = WhiteToMove,
            Result = Result,
            Chain = Chain,
            Doomed = Doomed,
        };
    }

    public static MedievalCheckersPosition Initial()
    {
        var position = new MedievalCheckersPosition();
        for (var rank = 0; rank < 8; rank++)
        {
            for (var file = 0; file < 8; file++)
            {
                if ((file + rank) % 2 != 0)
                    continue;

                if (rank < 3)
                    position.Squares[rank * 8 + file] = MedievalCheckers.Encode(MedievalCheckersPiece.Man, false);
                else if (rank > 4)
                    position.Squares[rank * 8 + file] = MedievalCheckers.Encode(MedievalCheckersPiece.Man, true);
            }
        }

        return position;
    }
}

public static class MedievalCheckersCodec
{
    public const int Size = 75;

    public static byte[] Write(MedievalCheckersPosition position)
    {
        var data = new byte[Size];
        Array.Copy(position.Squares, data, 64);
        data[64] = position.WhiteToMove ? (byte)1 : (byte)0;
        data[65] = (byte)position.Result;
        data[66] = (byte)(position.Chain + 1);
        for (var i = 0; i < 8; i++)
            data[67 + i] = (byte)((position.Doomed >> (8 * i)) & 0xFF);
        return data;
    }

    public static MedievalCheckersPosition Read(byte[]? data)
    {
        if (data == null || data.Length < Size)
            return MedievalCheckersPosition.Initial();

        var position = new MedievalCheckersPosition
        {
            WhiteToMove = data[64] != 0,
            Result = (MedievalCheckersResult)data[65],
            Chain = data[66] == 0 ? -1 : data[66] - 1,
        };
        Array.Copy(data, position.Squares, 64);
        ulong doomed = 0;
        for (var i = 0; i < 8; i++)
            doomed |= (ulong)data[67 + i] << (8 * i);
        position.Doomed = doomed;
        return position;
    }
}

public sealed class MedievalCheckersRules : MedievalBoardGameRules
{
    public const string GameId = "Checkers";

    public static readonly MedievalCheckersRules Instance = new();

    private static readonly (int File, int Rank)[] Directions =
    {
        (1, 1), (1, -1), (-1, 1), (-1, -1),
    };

    private readonly record struct MedievalCheckersMove(int From, int To);

    public override string Id => GameId;

    public override byte[] CreateInitial()
    {
        return MedievalCheckersCodec.Write(MedievalCheckersPosition.Initial());
    }

    public override bool TryApply(MedievalBoardGameSnapshot session, int seat, MedievalBoardGameAction action)
    {
        var position = MedievalCheckersCodec.Read(session.Data);
        if (position.Result != MedievalCheckersResult.Playing)
            return false;

        if (seat != (position.WhiteToMove ? 0 : 1))
            return false;

        var move = new MedievalCheckersMove(action.A, action.B);
        if (!IsLegal(position, move))
            return false;

        Apply(position, move);
        WriteSession(session, position);
        return true;
    }

    public override IEnumerable<MedievalBoardGameAction> Highlights(MedievalBoardGameSnapshot session, MedievalBoardGameAction selection)
    {
        var position = MedievalCheckersCodec.Read(session.Data);
        if (position.Result != MedievalCheckersResult.Playing)
            yield break;

        if (position.Chain >= 0 && selection.A != position.Chain)
            yield break;

        foreach (var move in LegalFrom(position, selection.A))
        {
            yield return new MedievalBoardGameAction
            {
                A = move.From,
                B = move.To,
            };
        }
    }

    public override string StatusLoc(MedievalBoardGameSnapshot session)
    {
        var position = MedievalCheckersCodec.Read(session.Data);
        return position.Result switch
        {
            MedievalCheckersResult.WhiteWin => "medieval-checkers-status-white-win",
            MedievalCheckersResult.BlackWin => "medieval-checkers-status-black-win",
            _ when position.Chain >= 0 && position.WhiteToMove => "medieval-checkers-status-white-chain",
            _ when position.Chain >= 0 => "medieval-checkers-status-black-chain",
            _ => position.WhiteToMove ? "medieval-checkers-status-white" : "medieval-checkers-status-black",
        };
    }

    public static void Verify()
    {
        var initial = MedievalCheckersPosition.Initial();
        Expect(Count(initial, false) == 12 && Count(initial, true) == 12, "each side starts with 12 men");
        Expect(CountLegal(initial) > 0, "white has an opening move");
        Expect(!AnyCapture(initial), "the opening has no captures");

        var forward = Empty();
        Set(forward, 2, 2, MedievalCheckersPiece.Man, false);
        Set(forward, 3, 3, MedievalCheckersPiece.Man, true);
        Expect(HasMove(forward, Square(2, 2), Square(4, 4)), "a man captures forward");
        Expect(!HasMove(forward, Square(2, 2), Square(1, 3)), "a quiet step is illegal while a capture exists");

        var backward = Empty();
        Set(backward, 4, 4, MedievalCheckersPiece.Man, false);
        Set(backward, 3, 3, MedievalCheckersPiece.Man, true);
        Expect(HasMove(backward, Square(4, 4), Square(2, 2)), "a man captures backward");

        var quiet = Empty();
        Set(quiet, 4, 4, MedievalCheckersPiece.Man, false);
        Set(quiet, 0, 7, MedievalCheckersPiece.Man, true);
        Expect(HasMove(quiet, Square(4, 4), Square(3, 5)), "a man steps forward");
        Expect(!HasMove(quiet, Square(4, 4), Square(3, 3)), "a man does not step backward");

        var chain = Empty();
        Set(chain, 1, 1, MedievalCheckersPiece.Man, false);
        Set(chain, 2, 2, MedievalCheckersPiece.Man, true);
        Set(chain, 4, 4, MedievalCheckersPiece.Man, true);
        Apply(chain, new MedievalCheckersMove(Square(1, 1), Square(3, 3)));
        Expect(chain.WhiteToMove && chain.Chain == Square(3, 3), "a capture continues with the same man");
        Expect(chain.IsDoomed(Square(2, 2)) && chain.Squares[Square(2, 2)] != 0, "a jumped piece stays until the sequence ends");
        Apply(chain, new MedievalCheckersMove(Square(3, 3), Square(5, 5)));
        Expect(!chain.WhiteToMove && chain.Chain < 0, "the turn passes when the sequence ends");
        Expect(Count(chain, true) == 0 && chain.Result == MedievalCheckersResult.WhiteWin, "taking the last piece wins");

        var promote = Empty();
        Set(promote, 2, 6, MedievalCheckersPiece.Man, false);
        Set(promote, 0, 0, MedievalCheckersPiece.Man, true);
        Apply(promote, new MedievalCheckersMove(Square(2, 6), Square(3, 7)));
        Expect(MedievalCheckers.Piece(promote.Squares[Square(3, 7)]) == MedievalCheckersPiece.King, "a man promotes on the last rank");

        var flying = Empty();
        Set(flying, 3, 5, MedievalCheckersPiece.Man, false);
        Set(flying, 4, 6, MedievalCheckersPiece.Man, true);
        Set(flying, 6, 6, MedievalCheckersPiece.Man, true);
        Apply(flying, new MedievalCheckersMove(Square(3, 5), Square(5, 7)));
        Expect(MedievalCheckers.Piece(flying.Squares[Square(5, 7)]) == MedievalCheckersPiece.King, "promotion happens before the next jump");
        Expect(flying.WhiteToMove && HasMove(flying, Square(5, 7), Square(7, 5)), "the new king keeps capturing");

        var king = Empty();
        Set(king, 0, 0, MedievalCheckersPiece.King, false);
        Set(king, 2, 2, MedievalCheckersPiece.Man, true);
        Expect(HasMove(king, Square(0, 0), Square(3, 3)), "a king can land beyond a captured piece");
        Expect(HasMove(king, Square(0, 0), Square(7, 7)), "a king can choose a farther landing square");
        Expect(!HasMove(king, Square(0, 0), Square(1, 1)), "a king cannot stop in front of the captured piece");
    }

    private static void WriteSession(MedievalBoardGameSnapshot session, MedievalCheckersPosition position)
    {
        session.Data = MedievalCheckersCodec.Write(position);
        session.TurnSeat = position.WhiteToMove ? 0 : 1;
        session.WinnerSeat = position.Result switch
        {
            MedievalCheckersResult.WhiteWin => 0,
            MedievalCheckersResult.BlackWin => 1,
            _ => -1,
        };
        session.Outcome = position.Result == MedievalCheckersResult.Playing
            ? MedievalBoardGameOutcome.Playing
            : MedievalBoardGameOutcome.Win;
    }

    private static bool IsLegal(MedievalCheckersPosition position, MedievalCheckersMove move)
    {
        foreach (var legal in LegalFrom(position, move.From))
        {
            if (legal == move)
                return true;
        }

        return false;
    }

    private static int CountLegal(MedievalCheckersPosition position)
    {
        var count = 0;
        for (var square = 0; square < 64; square++)
            count += LegalFrom(position, square).Count;
        return count;
    }

    private static bool AnyCapture(MedievalCheckersPosition position)
    {
        for (var square = 0; square < 64; square++)
        {
            if (CapturesFrom(position, square).Count > 0)
                return true;
        }

        return false;
    }

    private static List<MedievalCheckersMove> LegalFrom(MedievalCheckersPosition position, int from)
    {
        var moves = new List<MedievalCheckersMove>();
        if (from < 0 || from > 63 || position.Result != MedievalCheckersResult.Playing || !BelongsToMover(position, from))
            return moves;

        if (position.Chain >= 0)
        {
            if (from == position.Chain)
                moves.AddRange(CapturesFrom(position, from));
            return moves;
        }

        var captures = new List<MedievalCheckersMove>();
        for (var square = 0; square < 64; square++)
        {
            if (BelongsToMover(position, square))
                captures.AddRange(CapturesFrom(position, square));
        }

        if (captures.Count > 0)
        {
            foreach (var move in captures)
            {
                if (move.From == from)
                    moves.Add(move);
            }

            return moves;
        }

        moves.AddRange(QuietFrom(position, from));
        return moves;
    }

    private static List<MedievalCheckersMove> CapturesFrom(MedievalCheckersPosition position, int from)
    {
        var moves = new List<MedievalCheckersMove>();
        if (!BelongsToMover(position, from))
            return moves;

        var piece = MedievalCheckers.Piece(position.Squares[from]);
        var file = MedievalCheckers.File(from);
        var rank = MedievalCheckers.Rank(from);
        if (piece == MedievalCheckersPiece.Man)
        {
            foreach (var (fileDelta, rankDelta) in Directions)
            {
                var midFile = file + fileDelta;
                var midRank = rank + rankDelta;
                var landFile = file + fileDelta * 2;
                var landRank = rank + rankDelta * 2;
                if (!OnBoard(midFile, midRank) || !OnBoard(landFile, landRank))
                    continue;

                var mid = Square(midFile, midRank);
                var land = Square(landFile, landRank);
                if (position.Squares[land] != 0 || !IsCapturable(position, mid))
                    continue;

                moves.Add(new MedievalCheckersMove(from, land));
            }

            return moves;
        }

        foreach (var (fileDelta, rankDelta) in Directions)
        {
            var scanFile = file + fileDelta;
            var scanRank = rank + rankDelta;
            var jumped = -1;
            while (OnBoard(scanFile, scanRank))
            {
                var square = Square(scanFile, scanRank);
                if (position.Squares[square] == 0)
                {
                    if (jumped >= 0)
                        moves.Add(new MedievalCheckersMove(from, square));
                }
                else if (jumped < 0 && IsCapturable(position, square))
                {
                    jumped = square;
                }
                else
                {
                    break;
                }

                scanFile += fileDelta;
                scanRank += rankDelta;
            }
        }

        return moves;
    }

    private static List<MedievalCheckersMove> QuietFrom(MedievalCheckersPosition position, int from)
    {
        var moves = new List<MedievalCheckersMove>();
        var piece = MedievalCheckers.Piece(position.Squares[from]);
        var black = MedievalCheckers.IsBlack(position.Squares[from]);
        var file = MedievalCheckers.File(from);
        var rank = MedievalCheckers.Rank(from);

        if (piece == MedievalCheckersPiece.Man)
        {
            var rankDelta = black ? -1 : 1;
            foreach (var fileDelta in new[] { -1, 1 })
            {
                var targetFile = file + fileDelta;
                var targetRank = rank + rankDelta;
                if (!OnBoard(targetFile, targetRank))
                    continue;

                var target = Square(targetFile, targetRank);
                if (position.Squares[target] == 0)
                    moves.Add(new MedievalCheckersMove(from, target));
            }

            return moves;
        }

        foreach (var (fileDelta, rankDelta) in Directions)
        {
            var scanFile = file + fileDelta;
            var scanRank = rank + rankDelta;
            while (OnBoard(scanFile, scanRank) && position.Squares[Square(scanFile, scanRank)] == 0)
            {
                moves.Add(new MedievalCheckersMove(from, Square(scanFile, scanRank)));
                scanFile += fileDelta;
                scanRank += rankDelta;
            }
        }

        return moves;
    }

    private static void Apply(MedievalCheckersPosition position, MedievalCheckersMove move)
    {
        var moving = position.Squares[move.From];
        var jumped = JumpedSquare(position, move.From, move.To);
        position.Squares[move.From] = 0;
        position.Squares[move.To] = moving;

        var piece = MedievalCheckers.Piece(moving);
        var black = MedievalCheckers.IsBlack(moving);
        var rank = MedievalCheckers.Rank(move.To);
        if (piece == MedievalCheckersPiece.Man && (black ? rank == 0 : rank == 7))
            position.Squares[move.To] = MedievalCheckers.Encode(MedievalCheckersPiece.King, black);

        if (jumped >= 0)
            position.Doomed |= 1UL << jumped;

        if (jumped >= 0 && CapturesFrom(position, move.To).Count > 0)
        {
            position.Chain = move.To;
            return;
        }

        FinishSequence(position);
        position.WhiteToMove = !position.WhiteToMove;
        Resolve(position);
    }

    private static void FinishSequence(MedievalCheckersPosition position)
    {
        if (position.Doomed != 0)
        {
            for (var square = 0; square < 64; square++)
            {
                if (position.IsDoomed(square))
                    position.Squares[square] = 0;
            }
        }

        position.Doomed = 0;
        position.Chain = -1;
    }

    private static void Resolve(MedievalCheckersPosition position)
    {
        if (Count(position, position.WhiteToMove) > 0 && HasAnyMove(position))
            return;

        position.Result = position.WhiteToMove ? MedievalCheckersResult.BlackWin : MedievalCheckersResult.WhiteWin;
    }

    private static bool HasAnyMove(MedievalCheckersPosition position)
    {
        for (var square = 0; square < 64; square++)
        {
            if (LegalFrom(position, square).Count > 0)
                return true;
        }

        return false;
    }

    private static int JumpedSquare(MedievalCheckersPosition position, int from, int to)
    {
        var fileDelta = Math.Sign(MedievalCheckers.File(to) - MedievalCheckers.File(from));
        var rankDelta = Math.Sign(MedievalCheckers.Rank(to) - MedievalCheckers.Rank(from));
        if (fileDelta == 0 || Math.Abs(MedievalCheckers.File(to) - MedievalCheckers.File(from)) != Math.Abs(MedievalCheckers.Rank(to) - MedievalCheckers.Rank(from)))
            return -1;

        var file = MedievalCheckers.File(from) + fileDelta;
        var rank = MedievalCheckers.Rank(from) + rankDelta;
        var jumped = -1;
        while (file != MedievalCheckers.File(to) || rank != MedievalCheckers.Rank(to))
        {
            var square = Square(file, rank);
            if (position.Squares[square] != 0)
            {
                if (jumped >= 0)
                    return -1;
                jumped = square;
            }

            file += fileDelta;
            rank += rankDelta;
        }

        return jumped;
    }

    private static bool BelongsToMover(MedievalCheckersPosition position, int square)
    {
        var piece = position.Squares[square];
        return piece != 0 && MedievalCheckers.IsBlack(piece) != position.WhiteToMove;
    }

    private static bool IsCapturable(MedievalCheckersPosition position, int square)
    {
        var piece = position.Squares[square];
        return piece != 0 && MedievalCheckers.IsBlack(piece) == position.WhiteToMove && !position.IsDoomed(square);
    }

    private static int Count(MedievalCheckersPosition position, bool black)
    {
        var count = 0;
        for (var square = 0; square < 64; square++)
        {
            var piece = position.Squares[square];
            if (piece != 0 && MedievalCheckers.IsBlack(piece) == black && !position.IsDoomed(square))
                count++;
        }

        return count;
    }

    private static bool HasMove(MedievalCheckersPosition position, int from, int to)
    {
        return IsLegal(position, new MedievalCheckersMove(from, to));
    }

    private static bool OnBoard(int file, int rank)
    {
        return file is >= 0 and <= 7 && rank is >= 0 and <= 7;
    }

    private static int Square(int file, int rank)
    {
        return rank * 8 + file;
    }

    private static MedievalCheckersPosition Empty()
    {
        return new MedievalCheckersPosition();
    }

    private static void Set(MedievalCheckersPosition position, int file, int rank, MedievalCheckersPiece piece, bool black)
    {
        position.Squares[Square(file, rank)] = MedievalCheckers.Encode(piece, black);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Checkers rules: " + message);
    }
}

public sealed class MedievalCheckersGameSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        MedievalBoardGameRulesRegistry.Register(MedievalCheckersRules.Instance);
        MedievalCheckersRules.Verify();
    }
}
