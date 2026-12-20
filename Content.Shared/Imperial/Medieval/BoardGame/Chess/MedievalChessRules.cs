using Content.Shared.Imperial.Medieval.BoardGame;

namespace Content.Shared.Imperial.Medieval.BoardGame.Chess;

/// <summary>
/// Standard chess: turns, check, checkmate, stalemate, insufficient material, castling, en passant and promotion.
/// A move action uses <see cref="MedievalBoardGameAction.A"/> as the origin square,
/// <see cref="MedievalBoardGameAction.B"/> as the destination and <see cref="MedievalBoardGameAction.C"/> as the
/// promotion piece (<see cref="MedievalChessPiece"/>). Seat 0 is white, seat 1 is black.
/// Highlights are the legal moves of the piece on <see cref="MedievalBoardGameAction.A"/>.
/// </summary>
public sealed class MedievalChessRules : MedievalBoardGameRules
{
    public const string GameId = "Chess";

    public static readonly MedievalChessRules Instance = new();

    private static readonly (int File, int Rank)[] KnightJumps =
    {
        (1, 2), (2, 1), (2, -1), (1, -2), (-1, -2), (-2, -1), (-2, 1), (-1, 2),
    };

    private static readonly (int File, int Rank)[] KingSteps =
    {
        (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1),
    };

    private static readonly (int File, int Rank)[] RookDirections =
    {
        (1, 0), (-1, 0), (0, 1), (0, -1),
    };

    private static readonly (int File, int Rank)[] BishopDirections =
    {
        (1, 1), (1, -1), (-1, 1), (-1, -1),
    };

    public override string Id => GameId;

    public override byte[] CreateInitial()
    {
        return MedievalChessCodec.Write(MedievalChessPosition.Initial());
    }

    public override bool TryApply(MedievalBoardGameSnapshot session, int seat, MedievalBoardGameAction action)
    {
        var position = MedievalChessCodec.Read(session.Data);
        if (position.Result != MedievalChessResult.Playing)
            return false;

        var expectedSeat = position.WhiteToMove ? 0 : 1;
        if (seat != expectedSeat)
            return false;

        var move = new MedievalChessMove(action.A, action.B, (MedievalChessPiece)action.C);
        if (!IsLegal(position, move))
            return false;

        ApplyUnchecked(position, move);
        Refresh(position);
        WriteSession(session, position);
        return true;
    }

    public override IEnumerable<MedievalBoardGameAction> Highlights(MedievalBoardGameSnapshot session, MedievalBoardGameAction selection)
    {
        var position = MedievalChessCodec.Read(session.Data);
        if (position.Result != MedievalChessResult.Playing)
            yield break;

        var moves = new List<MedievalChessMove>();
        AddLegal(position, selection.A, moves);
        foreach (var move in moves)
        {
            yield return new MedievalBoardGameAction
            {
                A = move.From,
                B = move.To,
                C = (int)move.Promotion,
            };
        }
    }

    public override IEnumerable<string> MoveLog(IReadOnlyList<MedievalBoardGameAction> moves)
    {
        var position = MedievalChessPosition.Initial();
        foreach (var action in moves)
        {
            yield return ToSan(position, action);
            ApplyUnchecked(position, new MedievalChessMove(action.A, action.B, (MedievalChessPiece)action.C));
            Refresh(position);
        }
    }

    public override string StatusLoc(MedievalBoardGameSnapshot session)
    {
        var position = MedievalChessCodec.Read(session.Data);
        return position.Result switch
        {
            MedievalChessResult.WhiteWin => "medieval-chess-status-white-win",
            MedievalChessResult.BlackWin => "medieval-chess-status-black-win",
            MedievalChessResult.Stalemate => "medieval-chess-status-stalemate",
            MedievalChessResult.Insufficient => "medieval-chess-status-insufficient",
            _ => position.WhiteToMove
                ? position.InCheck ? "medieval-chess-status-white-check" : "medieval-chess-status-white"
                : position.InCheck ? "medieval-chess-status-black-check" : "medieval-chess-status-black",
        };
    }

    private static string ToSan(MedievalChessPosition position, MedievalBoardGameAction action)
    {
        var from = action.A;
        var to = action.B;
        var promotion = (MedievalChessPiece)action.C;
        var piece = MedievalChess.Piece(position.Squares[from]);
        var toFile = MedievalChess.File(to);
        var toRank = MedievalChess.Rank(to);
        string text;

        if (piece == MedievalChessPiece.King && Math.Abs(toFile - MedievalChess.File(from)) == 2)
        {
            text = Loc.GetString(toFile == 6 ? "medieval-chess-castle-king" : "medieval-chess-castle-queen");
        }
        else
        {
            var capture = position.Squares[to] != 0 || piece == MedievalChessPiece.Pawn && to == position.EnPassant;
            var destination = $"{FileChar(toFile)}{RankChar(toRank)}";
            if (piece == MedievalChessPiece.Pawn)
            {
                text = capture ? $"{FileChar(MedievalChess.File(from))}x{destination}" : destination;
            }
            else
            {
                text = PieceLetter(piece) + Disambiguate(position, from, to, piece) + (capture ? "x" : "") + destination;
            }

            if (piece == MedievalChessPiece.Pawn && promotion != MedievalChessPiece.None)
                text += "=" + PieceLetter(promotion);
        }

        var copy = position.Copy();
        ApplyUnchecked(copy, new MedievalChessMove(from, to, promotion));
        Refresh(copy);
        if (copy.Result is MedievalChessResult.WhiteWin or MedievalChessResult.BlackWin)
            text += "#";
        else if (copy.InCheck)
            text += "+";

        return text;
    }

    private static string Disambiguate(MedievalChessPosition position, int from, int to, MedievalChessPiece piece)
    {
        var black = MedievalChess.IsBlack(position.Squares[from]);
        var sameFile = false;
        var sameRank = false;
        var ambiguous = false;
        for (var square = 0; square < 64; square++)
        {
            if (square == from || MedievalChess.Piece(position.Squares[square]) != piece || MedievalChess.IsBlack(position.Squares[square]) != black)
                continue;

            var moves = new List<MedievalChessMove>();
            AddLegal(position, square, moves);
            foreach (var move in moves)
            {
                if (move.To != to)
                    continue;

                ambiguous = true;
                if (MedievalChess.File(square) == MedievalChess.File(from))
                    sameFile = true;
                if (MedievalChess.Rank(square) == MedievalChess.Rank(from))
                    sameRank = true;
            }
        }

        if (!ambiguous)
            return "";
        if (!sameFile)
            return FileChar(MedievalChess.File(from)).ToString();
        if (!sameRank)
            return RankChar(MedievalChess.Rank(from)).ToString();

        return $"{FileChar(MedievalChess.File(from))}{RankChar(MedievalChess.Rank(from))}";
    }

    private static string PieceLetter(MedievalChessPiece piece)
    {
        var key = piece switch
        {
            MedievalChessPiece.Knight => "medieval-chess-letter-knight",
            MedievalChessPiece.Bishop => "medieval-chess-letter-bishop",
            MedievalChessPiece.Rook => "medieval-chess-letter-rook",
            MedievalChessPiece.Queen => "medieval-chess-letter-queen",
            MedievalChessPiece.King => "medieval-chess-letter-king",
            _ => "",
        };

        return key.Length == 0 ? "" : Loc.GetString(key);
    }

    private static char FileChar(int file)
    {
        return (char)('a' + file);
    }

    private static char RankChar(int rank)
    {
        return (char)('1' + rank);
    }

    public static void Verify()
    {
        var initial = MedievalChessPosition.Initial();
        Expect(CountLegal(initial) == 20, "the starting position has 20 legal moves");
        Expect(!IsKingInCheck(initial, true) && !IsKingInCheck(initial, false), "neither king starts in check");
        Expect(Evaluate(initial) == MedievalChessResult.Playing, "the starting position is still being played");

        var castle = Empty();
        Set(castle, 4, 0, MedievalChessPiece.King, false);
        Set(castle, 0, 0, MedievalChessPiece.Rook, false);
        Set(castle, 7, 0, MedievalChessPiece.Rook, false);
        Set(castle, 4, 7, MedievalChessPiece.King, true);
        Expect(HasMove(castle, 4, 6, MedievalChessPiece.None), "white can castle kingside");
        Expect(HasMove(castle, 4, 2, MedievalChessPiece.None), "white can castle queenside");

        Set(castle, 5, 7, MedievalChessPiece.Rook, true);
        Expect(!HasMove(castle, 4, 6, MedievalChessPiece.None), "white cannot castle through check");
        Expect(HasMove(castle, 4, 2, MedievalChessPiece.None), "queenside castling stays available");

        var inCheck = Empty();
        Set(inCheck, 4, 0, MedievalChessPiece.King, false);
        Set(inCheck, 7, 0, MedievalChessPiece.Rook, false);
        Set(inCheck, 4, 7, MedievalChessPiece.Rook, true);
        Set(inCheck, 0, 7, MedievalChessPiece.King, true);
        Expect(IsKingInCheck(inCheck, true), "a rook on the king's file is check");
        Expect(!HasMove(inCheck, 4, 6, MedievalChessPiece.None), "white cannot castle out of check");

        var walked = castle.Copy();
        ApplyUnchecked(walked, new MedievalChessMove(4, 12, MedievalChessPiece.None));
        Expect((walked.Castling & (MedievalChessCastling.WhiteKing | MedievalChessCastling.WhiteQueen)) == 0,
            "moving the king spends both white castling rights");
        Expect((walked.Castling & MedievalChessCastling.BlackKing) != 0, "black keeps castling rights");

        var castled = Empty();
        Set(castled, 4, 0, MedievalChessPiece.King, false);
        Set(castled, 7, 0, MedievalChessPiece.Rook, false);
        Set(castled, 4, 7, MedievalChessPiece.King, true);
        ApplyUnchecked(castled, new MedievalChessMove(4, 6, MedievalChessPiece.None));
        Expect(MedievalChess.Piece(castled.Squares[6]) == MedievalChessPiece.King, "the king lands on g1");
        Expect(MedievalChess.Piece(castled.Squares[5]) == MedievalChessPiece.Rook, "the rook lands on f1");
        Expect(castled.Squares[7] == 0, "h1 is empty after castling");

        var passant = Empty();
        Set(passant, 0, 0, MedievalChessPiece.King, false);
        Set(passant, 7, 7, MedievalChessPiece.King, true);
        Set(passant, 4, 4, MedievalChessPiece.Pawn, false);
        Set(passant, 3, 4, MedievalChessPiece.Pawn, true);
        passant.EnPassant = Square(3, 5);
        passant.Castling = MedievalChessCastling.None;
        Expect(HasMove(passant, Square(4, 4), Square(3, 5), MedievalChessPiece.None), "en passant is legal");
        ApplyUnchecked(passant, new MedievalChessMove(Square(4, 4), Square(3, 5), MedievalChessPiece.None));
        Expect(passant.Squares[Square(3, 4)] == 0, "en passant removes the passed pawn");
        Expect(MedievalChess.Piece(passant.Squares[Square(3, 5)]) == MedievalChessPiece.Pawn, "the capturing pawn lands on the passed square");

        var promotion = Empty();
        Set(promotion, 0, 0, MedievalChessPiece.King, false);
        Set(promotion, 7, 7, MedievalChessPiece.King, true);
        Set(promotion, 4, 6, MedievalChessPiece.Pawn, false);
        promotion.Castling = MedievalChessCastling.None;
        Expect(HasMove(promotion, Square(4, 6), Square(4, 7), MedievalChessPiece.Queen), "a pawn can promote to a queen");
        Expect(HasMove(promotion, Square(4, 6), Square(4, 7), MedievalChessPiece.Knight), "a pawn can promote to a knight");
        Expect(!HasMove(promotion, Square(4, 6), Square(4, 7), MedievalChessPiece.None), "promotion is not optional");

        var mate = Empty();
        Set(mate, 0, 0, MedievalChessPiece.King, false);
        Set(mate, 0, 7, MedievalChessPiece.Rook, false);
        Set(mate, 6, 7, MedievalChessPiece.King, true);
        Set(mate, 5, 6, MedievalChessPiece.Pawn, true);
        Set(mate, 6, 6, MedievalChessPiece.Pawn, true);
        Set(mate, 7, 6, MedievalChessPiece.Pawn, true);
        mate.WhiteToMove = false;
        mate.Castling = MedievalChessCastling.None;
        Expect(Evaluate(mate) == MedievalChessResult.WhiteWin, "back-rank mate is a win for white");

        var stalemate = Empty();
        Set(stalemate, 5, 1, MedievalChessPiece.King, false);
        Set(stalemate, 6, 2, MedievalChessPiece.Queen, false);
        Set(stalemate, 7, 0, MedievalChessPiece.King, true);
        stalemate.WhiteToMove = false;
        stalemate.Castling = MedievalChessCastling.None;
        Expect(Evaluate(stalemate) == MedievalChessResult.Stalemate, "a king with no moves and no check is stalemate");

        var step = Empty();
        Set(step, 4, 0, MedievalChessPiece.King, false);
        Set(step, 0, 1, MedievalChessPiece.Rook, true);
        Set(step, 7, 7, MedievalChessPiece.King, true);
        step.Castling = MedievalChessCastling.None;
        Expect(!HasMove(step, 4, 12, MedievalChessPiece.None), "the king cannot step onto an attacked square");
        Expect(HasMove(step, 4, 3, MedievalChessPiece.None), "the king can step aside");

        var bare = Empty();
        Set(bare, 4, 0, MedievalChessPiece.King, false);
        Set(bare, 4, 7, MedievalChessPiece.King, true);
        Expect(Evaluate(bare) == MedievalChessResult.Insufficient, "king versus king is a draw");
    }

    private readonly record struct MedievalChessMove(int From, int To, MedievalChessPiece Promotion);

    private static void WriteSession(MedievalBoardGameSnapshot session, MedievalChessPosition position)
    {
        session.Data = MedievalChessCodec.Write(position);
        session.TurnSeat = position.WhiteToMove ? 0 : 1;
        session.WinnerSeat = position.Result switch
        {
            MedievalChessResult.WhiteWin => 0,
            MedievalChessResult.BlackWin => 1,
            _ => -1,
        };
        session.Outcome = position.Result switch
        {
            MedievalChessResult.WhiteWin or MedievalChessResult.BlackWin => MedievalBoardGameOutcome.Win,
            MedievalChessResult.Stalemate or MedievalChessResult.Insufficient => MedievalBoardGameOutcome.Draw,
            _ => MedievalBoardGameOutcome.Playing,
        };
    }

    private static MedievalChessResult Evaluate(MedievalChessPosition position)
    {
        var copy = position.Copy();
        Refresh(copy);
        return copy.Result;
    }

    private static void Refresh(MedievalChessPosition position)
    {
        var any = HasAnyLegal(position);
        var check = IsKingInCheck(position, position.WhiteToMove);
        if (!any && check)
        {
            position.Result = position.WhiteToMove ? MedievalChessResult.BlackWin : MedievalChessResult.WhiteWin;
            position.InCheck = true;
            return;
        }

        if (!any)
        {
            position.Result = MedievalChessResult.Stalemate;
            position.InCheck = false;
            return;
        }

        if (Insufficient(position))
        {
            position.Result = MedievalChessResult.Insufficient;
            position.InCheck = false;
            return;
        }

        position.Result = MedievalChessResult.Playing;
        position.InCheck = check;
    }

    private static bool IsLegal(MedievalChessPosition position, MedievalChessMove move)
    {
        var moves = new List<MedievalChessMove>();
        AddLegal(position, move.From, moves);
        foreach (var legal in moves)
        {
            if (legal == move)
                return true;
        }

        return false;
    }

    private static bool HasMove(MedievalChessPosition position, int from, int to, MedievalChessPiece promotion)
    {
        return IsLegal(position, new MedievalChessMove(from, to, promotion));
    }

    private static int CountLegal(MedievalChessPosition position)
    {
        var moves = new List<MedievalChessMove>();
        for (var square = 0; square < 64; square++)
            AddLegal(position, square, moves);
        return moves.Count;
    }

    private static bool HasAnyLegal(MedievalChessPosition position)
    {
        var moves = new List<MedievalChessMove>();
        for (var square = 0; square < 64; square++)
        {
            AddLegal(position, square, moves);
            if (moves.Count > 0)
                return true;
        }

        return false;
    }

    private static void AddLegal(MedievalChessPosition position, int from, List<MedievalChessMove> destination)
    {
        if (from < 0 || from > 63 || !BelongsToMover(position, from))
            return;

        var pseudo = new List<MedievalChessMove>();
        AddPseudo(position, from, pseudo);
        foreach (var move in pseudo)
        {
            if (!LeavesKingInCheck(position, move))
                destination.Add(move);
        }
    }

    private static bool LeavesKingInCheck(MedievalChessPosition position, MedievalChessMove move)
    {
        var copy = position.Copy();
        ApplyUnchecked(copy, move);
        return IsKingInCheck(copy, !copy.WhiteToMove);
    }

    private static void AddPseudo(MedievalChessPosition position, int from, List<MedievalChessMove> moves)
    {
        var encoded = position.Squares[from];
        var piece = MedievalChess.Piece(encoded);
        var black = MedievalChess.IsBlack(encoded);
        var file = MedievalChess.File(from);
        var rank = MedievalChess.Rank(from);

        switch (piece)
        {
            case MedievalChessPiece.Pawn:
                AddPawn(position, from, file, rank, black, moves);
                break;
            case MedievalChessPiece.Knight:
                AddLeaper(position, from, file, rank, black, KnightJumps, moves);
                break;
            case MedievalChessPiece.Bishop:
                AddSlider(position, from, file, rank, black, BishopDirections, moves);
                break;
            case MedievalChessPiece.Rook:
                AddSlider(position, from, file, rank, black, RookDirections, moves);
                break;
            case MedievalChessPiece.Queen:
                AddSlider(position, from, file, rank, black, RookDirections, moves);
                AddSlider(position, from, file, rank, black, BishopDirections, moves);
                break;
            case MedievalChessPiece.King:
                AddLeaper(position, from, file, rank, black, KingSteps, moves);
                AddCastling(position, from, file, rank, black, moves);
                break;
        }
    }

    private static void AddPawn(MedievalChessPosition position, int from, int file, int rank, bool black, List<MedievalChessMove> moves)
    {
        var direction = black ? -1 : 1;
        var forward = rank + direction;
        if (forward is >= 0 and <= 7 && position.Squares[Square(file, forward)] == 0)
        {
            AddPawnMove(from, Square(file, forward), moves);
            var start = black ? 6 : 1;
            var jumped = rank + direction * 2;
            if (rank == start && position.Squares[Square(file, jumped)] == 0)
                AddPawnMove(from, Square(file, jumped), moves);
        }

        foreach (var fileDelta in new[] { -1, 1 })
        {
            var targetFile = file + fileDelta;
            if (forward is < 0 or > 7 || targetFile is < 0 or > 7)
                continue;

            var target = Square(targetFile, forward);
            var occupant = position.Squares[target];
            if (occupant != 0 && MedievalChess.IsBlack(occupant) != black)
                AddPawnMove(from, target, moves);
            else if (occupant == 0 && target == position.EnPassant)
                AddPawnMove(from, target, moves);
        }
    }

    private static void AddPawnMove(int from, int to, List<MedievalChessMove> moves)
    {
        var rank = MedievalChess.Rank(to);
        if (rank is 0 or 7)
        {
            moves.Add(new MedievalChessMove(from, to, MedievalChessPiece.Queen));
            moves.Add(new MedievalChessMove(from, to, MedievalChessPiece.Rook));
            moves.Add(new MedievalChessMove(from, to, MedievalChessPiece.Bishop));
            moves.Add(new MedievalChessMove(from, to, MedievalChessPiece.Knight));
            return;
        }

        moves.Add(new MedievalChessMove(from, to, MedievalChessPiece.None));
    }

    private static void AddLeaper(
        MedievalChessPosition position,
        int from,
        int file,
        int rank,
        bool black,
        (int File, int Rank)[] jumps,
        List<MedievalChessMove> moves)
    {
        foreach (var (fileDelta, rankDelta) in jumps)
        {
            var targetFile = file + fileDelta;
            var targetRank = rank + rankDelta;
            if (targetFile is < 0 or > 7 || targetRank is < 0 or > 7)
                continue;

            var occupant = position.Squares[Square(targetFile, targetRank)];
            if (occupant != 0 && MedievalChess.IsBlack(occupant) == black)
                continue;

            moves.Add(new MedievalChessMove(from, Square(targetFile, targetRank), MedievalChessPiece.None));
        }
    }

    private static void AddSlider(
        MedievalChessPosition position,
        int from,
        int file,
        int rank,
        bool black,
        (int File, int Rank)[] directions,
        List<MedievalChessMove> moves)
    {
        foreach (var (fileDelta, rankDelta) in directions)
        {
            var targetFile = file + fileDelta;
            var targetRank = rank + rankDelta;
            while (targetFile is >= 0 and <= 7 && targetRank is >= 0 and <= 7)
            {
                var occupant = position.Squares[Square(targetFile, targetRank)];
                if (occupant != 0 && MedievalChess.IsBlack(occupant) == black)
                    break;

                moves.Add(new MedievalChessMove(from, Square(targetFile, targetRank), MedievalChessPiece.None));
                if (occupant != 0)
                    break;

                targetFile += fileDelta;
                targetRank += rankDelta;
            }
        }
    }

    private static void AddCastling(MedievalChessPosition position, int from, int file, int rank, bool black, List<MedievalChessMove> moves)
    {
        if (IsKingInCheck(position, !black))
            return;

        var kingSide = black ? MedievalChessCastling.BlackKing : MedievalChessCastling.WhiteKing;
        var queenSide = black ? MedievalChessCastling.BlackQueen : MedievalChessCastling.WhiteQueen;
        var enemyBlack = !black;

        if ((position.Castling & kingSide) != 0
            && file == 4
            && Empty(position, 5, rank)
            && Empty(position, 6, rank)
            && IsRook(position, 7, rank, black)
            && !IsAttacked(position, Square(5, rank), enemyBlack)
            && !IsAttacked(position, Square(6, rank), enemyBlack))
            moves.Add(new MedievalChessMove(from, Square(6, rank), MedievalChessPiece.None));

        if ((position.Castling & queenSide) != 0
            && file == 4
            && Empty(position, 1, rank)
            && Empty(position, 2, rank)
            && Empty(position, 3, rank)
            && IsRook(position, 0, rank, black)
            && !IsAttacked(position, Square(3, rank), enemyBlack)
            && !IsAttacked(position, Square(2, rank), enemyBlack))
            moves.Add(new MedievalChessMove(from, Square(2, rank), MedievalChessPiece.None));
    }

    private static void ApplyUnchecked(MedievalChessPosition position, MedievalChessMove move)
    {
        var from = move.From;
        var to = move.To;
        var moving = position.Squares[from];
        var captured = position.Squares[to];
        var piece = MedievalChess.Piece(moving);
        var black = MedievalChess.IsBlack(moving);
        var fromFile = MedievalChess.File(from);
        var toFile = MedievalChess.File(to);
        var fromRank = MedievalChess.Rank(from);
        var toRank = MedievalChess.Rank(to);

        ClearCastling(position, from, to, moving, captured);

        if (piece == MedievalChessPiece.Pawn && to == position.EnPassant && fromFile != toFile && captured == 0)
        {
            var capturedRank = black ? toRank + 1 : toRank - 1;
            position.Squares[Square(toFile, capturedRank)] = 0;
        }

        position.Squares[from] = 0;
        position.Squares[to] = moving;

        if (piece == MedievalChessPiece.Pawn && toRank is 0 or 7)
        {
            var promotion = move.Promotion is MedievalChessPiece.Queen or MedievalChessPiece.Rook or MedievalChessPiece.Bishop or MedievalChessPiece.Knight
                ? move.Promotion
                : MedievalChessPiece.Queen;
            position.Squares[to] = MedievalChess.Encode(promotion, black);
        }

        if (piece == MedievalChessPiece.King && Math.Abs(toFile - fromFile) == 2)
        {
            var rookFromFile = toFile == 6 ? 7 : 0;
            var rookToFile = toFile == 6 ? 5 : 3;
            position.Squares[Square(rookToFile, fromRank)] = position.Squares[Square(rookFromFile, fromRank)];
            position.Squares[Square(rookFromFile, fromRank)] = 0;
        }

        position.EnPassant = -1;
        if (piece == MedievalChessPiece.Pawn && Math.Abs(toRank - fromRank) == 2)
            position.EnPassant = Square(fromFile, (fromRank + toRank) / 2);

        position.WhiteToMove = !position.WhiteToMove;
    }

    private static void ClearCastling(MedievalChessPosition position, int from, int to, byte moving, byte captured)
    {
        if (MedievalChess.Piece(moving) == MedievalChessPiece.Rook)
            ClearRookRight(position, from);
        if (MedievalChess.Piece(captured) == MedievalChessPiece.Rook)
            ClearRookRight(position, to);

        if (MedievalChess.Piece(moving) != MedievalChessPiece.King)
            return;

        if (MedievalChess.IsBlack(moving))
            position.Castling = (MedievalChessCastling)((byte)position.Castling & ~(byte)(MedievalChessCastling.BlackKing | MedievalChessCastling.BlackQueen));
        else
            position.Castling = (MedievalChessCastling)((byte)position.Castling & ~(byte)(MedievalChessCastling.WhiteKing | MedievalChessCastling.WhiteQueen));
    }

    private static void ClearRookRight(MedievalChessPosition position, int square)
    {
        var mask = square switch
        {
            0 => MedievalChessCastling.WhiteQueen,
            7 => MedievalChessCastling.WhiteKing,
            56 => MedievalChessCastling.BlackQueen,
            63 => MedievalChessCastling.BlackKing,
            _ => MedievalChessCastling.None,
        };

        if (mask == MedievalChessCastling.None)
            return;

        position.Castling = (MedievalChessCastling)((byte)position.Castling & ~(byte)mask);
    }

    private static bool IsKingInCheck(MedievalChessPosition position, bool white)
    {
        var king = FindKing(position, !white);
        if (king < 0)
            return false;

        // The white king is attacked by black pieces. The black king is attacked by white pieces.
        return IsAttacked(position, king, byBlack: white);
    }

    private static bool IsAttacked(MedievalChessPosition position, int square, bool byBlack)
    {
        var file = MedievalChess.File(square);
        var rank = MedievalChess.Rank(square);
        if (AttackedByPawn(position, file, rank, byBlack) || AttackedByLeaper(position, file, rank, byBlack, KnightJumps, MedievalChessPiece.Knight))
            return true;

        if (AttackedBySlider(position, file, rank, byBlack, RookDirections, MedievalChessPiece.Rook))
            return true;
        if (AttackedBySlider(position, file, rank, byBlack, BishopDirections, MedievalChessPiece.Bishop))
            return true;

        return AttackedByLeaper(position, file, rank, byBlack, KingSteps, MedievalChessPiece.King);
    }

    private static bool AttackedByPawn(MedievalChessPosition position, int file, int rank, bool byBlack)
    {
        var originRank = byBlack ? rank + 1 : rank - 1;
        if (originRank is < 0 or > 7)
            return false;

        foreach (var fileDelta in new[] { -1, 1 })
        {
            var originFile = file + fileDelta;
            if (originFile is < 0 or > 7)
                continue;

            var encoded = position.Squares[Square(originFile, originRank)];
            if (MedievalChess.Piece(encoded) == MedievalChessPiece.Pawn && MedievalChess.IsBlack(encoded) == byBlack)
                return true;
        }

        return false;
    }

    private static bool AttackedByLeaper(
        MedievalChessPosition position,
        int file,
        int rank,
        bool byBlack,
        (int File, int Rank)[] jumps,
        MedievalChessPiece piece)
    {
        foreach (var (fileDelta, rankDelta) in jumps)
        {
            var targetFile = file + fileDelta;
            var targetRank = rank + rankDelta;
            if (targetFile is < 0 or > 7 || targetRank is < 0 or > 7)
                continue;

            var encoded = position.Squares[Square(targetFile, targetRank)];
            if (MedievalChess.Piece(encoded) == piece && MedievalChess.IsBlack(encoded) == byBlack)
                return true;
        }

        return false;
    }

    private static bool AttackedBySlider(
        MedievalChessPosition position,
        int file,
        int rank,
        bool byBlack,
        (int File, int Rank)[] directions,
        MedievalChessPiece minor)
    {
        foreach (var (fileDelta, rankDelta) in directions)
        {
            var targetFile = file + fileDelta;
            var targetRank = rank + rankDelta;
            while (targetFile is >= 0 and <= 7 && targetRank is >= 0 and <= 7)
            {
                var encoded = position.Squares[Square(targetFile, targetRank)];
                if (encoded != 0)
                {
                    if (MedievalChess.IsBlack(encoded) == byBlack)
                    {
                        var piece = MedievalChess.Piece(encoded);
                        if (piece == MedievalChessPiece.Queen || piece == minor)
                            return true;
                    }

                    break;
                }

                targetFile += fileDelta;
                targetRank += rankDelta;
            }
        }

        return false;
    }

    private static bool Insufficient(MedievalChessPosition position)
    {
        var whiteBishops = 0;
        var blackBishops = 0;
        var whiteKnights = 0;
        var blackKnights = 0;
        int? whiteBishopColor = null;
        int? blackBishopColor = null;

        for (var square = 0; square < 64; square++)
        {
            var encoded = position.Squares[square];
            var piece = MedievalChess.Piece(encoded);
            if (piece is MedievalChessPiece.None or MedievalChessPiece.King)
                continue;

            if (piece is not (MedievalChessPiece.Bishop or MedievalChessPiece.Knight))
                return false;

            var black = MedievalChess.IsBlack(encoded);
            var color = (MedievalChess.File(square) + MedievalChess.Rank(square)) % 2;
            if (piece == MedievalChessPiece.Bishop && !black)
            {
                whiteBishops++;
                whiteBishopColor = color;
            }
            else if (piece == MedievalChessPiece.Bishop)
            {
                blackBishops++;
                blackBishopColor = color;
            }
            else if (!black)
            {
                whiteKnights++;
            }
            else
            {
                blackKnights++;
            }
        }

        var whiteMinors = whiteBishops + whiteKnights;
        var blackMinors = blackBishops + blackKnights;
        if (whiteMinors == 0 && blackMinors == 0)
            return true;
        if (whiteMinors == 1 && blackMinors == 0)
            return true;
        if (blackMinors == 1 && whiteMinors == 0)
            return true;

        return whiteBishops == 1
               && blackBishops == 1
               && whiteKnights == 0
               && blackKnights == 0
               && whiteBishopColor == blackBishopColor;
    }

    private static bool BelongsToMover(MedievalChessPosition position, int square)
    {
        var encoded = position.Squares[square];
        if (encoded == 0)
            return false;

        return MedievalChess.IsBlack(encoded) != position.WhiteToMove;
    }

    private static int FindKing(MedievalChessPosition position, bool black)
    {
        var target = MedievalChess.Encode(MedievalChessPiece.King, black);
        for (var square = 0; square < 64; square++)
        {
            if (position.Squares[square] == target)
                return square;
        }

        return -1;
    }

    private static bool Empty(MedievalChessPosition position, int file, int rank)
    {
        return position.Squares[Square(file, rank)] == 0;
    }

    private static bool IsRook(MedievalChessPosition position, int file, int rank, bool black)
    {
        var encoded = position.Squares[Square(file, rank)];
        return MedievalChess.Piece(encoded) == MedievalChessPiece.Rook && MedievalChess.IsBlack(encoded) == black;
    }

    private static int Square(int file, int rank)
    {
        return rank * 8 + file;
    }

    private static MedievalChessPosition Empty()
    {
        return new MedievalChessPosition();
    }

    private static void Set(MedievalChessPosition position, int file, int rank, MedievalChessPiece piece, bool black)
    {
        position.Squares[Square(file, rank)] = MedievalChess.Encode(piece, black);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Chess rules: " + message);
    }
}

public sealed class MedievalChessGameSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        MedievalBoardGameRulesRegistry.Register(MedievalChessRules.Instance);
        MedievalChessRules.Verify();
    }
}
