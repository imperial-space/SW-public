namespace Content.Shared.Imperial.Medieval.BoardGame.Chess;

public enum MedievalChessPiece : byte
{
    None = 0,
    Pawn = 1,
    Knight = 2,
    Bishop = 3,
    Rook = 4,
    Queen = 5,
    King = 6,
}

[Flags]
public enum MedievalChessCastling : byte
{
    None = 0,
    WhiteKing = 1,
    WhiteQueen = 2,
    BlackKing = 4,
    BlackQueen = 8,
    All = WhiteKing | WhiteQueen | BlackKing | BlackQueen,
}

public enum MedievalChessResult : byte
{
    Playing = 0,
    WhiteWin = 1,
    BlackWin = 2,
    Stalemate = 3,
    Insufficient = 4,
}

public static class MedievalChess
{
    public static byte Encode(MedievalChessPiece piece, bool black)
    {
        return (byte)((byte)piece | (black ? 0x80 : 0));
    }

    public static MedievalChessPiece Piece(byte value)
    {
        return (MedievalChessPiece)(value & 0x7F);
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
/// Squares are 0..63, a1 = 0, h1 = 7, a8 = 56. White starts at the bottom.
/// </summary>
public sealed class MedievalChessPosition
{
    public byte[] Squares = new byte[64];
    public bool WhiteToMove = true;
    public MedievalChessCastling Castling = MedievalChessCastling.All;
    public int EnPassant = -1;
    public MedievalChessResult Result;
    public bool InCheck;

    public MedievalChessPosition Copy()
    {
        return new MedievalChessPosition
        {
            Squares = (byte[])Squares.Clone(),
            WhiteToMove = WhiteToMove,
            Castling = Castling,
            EnPassant = EnPassant,
            Result = Result,
            InCheck = InCheck,
        };
    }

    public static MedievalChessPosition Initial()
    {
        var position = new MedievalChessPosition();
        PlaceBackRank(position, 0, false);
        PlaceBackRank(position, 7, true);
        for (var file = 0; file < 8; file++)
        {
            position.Squares[8 + file] = MedievalChess.Encode(MedievalChessPiece.Pawn, false);
            position.Squares[48 + file] = MedievalChess.Encode(MedievalChessPiece.Pawn, true);
        }

        return position;
    }

    private static void PlaceBackRank(MedievalChessPosition position, int rank, bool black)
    {
        MedievalChessPiece[] row =
        {
            MedievalChessPiece.Rook,
            MedievalChessPiece.Knight,
            MedievalChessPiece.Bishop,
            MedievalChessPiece.Queen,
            MedievalChessPiece.King,
            MedievalChessPiece.Bishop,
            MedievalChessPiece.Knight,
            MedievalChessPiece.Rook,
        };

        for (var file = 0; file < 8; file++)
            position.Squares[rank * 8 + file] = MedievalChess.Encode(row[file], black);
    }
}

public static class MedievalChessCodec
{
    public const int Size = 69;

    public static byte[] Write(MedievalChessPosition position)
    {
        var data = new byte[Size];
        Array.Copy(position.Squares, data, 64);
        data[64] = position.WhiteToMove ? (byte)1 : (byte)0;
        data[65] = (byte)position.Castling;
        data[66] = (byte)(position.EnPassant + 1);
        data[67] = (byte)position.Result;
        data[68] = position.InCheck ? (byte)1 : (byte)0;
        return data;
    }

    public static MedievalChessPosition Read(byte[]? data)
    {
        if (data == null || data.Length < Size)
            return MedievalChessPosition.Initial();

        var position = new MedievalChessPosition
        {
            WhiteToMove = data[64] != 0,
            Castling = (MedievalChessCastling)data[65],
            EnPassant = data[66] == 0 ? -1 : data[66] - 1,
            Result = (MedievalChessResult)data[67],
            InCheck = data[68] != 0,
        };
        Array.Copy(data, position.Squares, 64);
        return position;
    }
}
