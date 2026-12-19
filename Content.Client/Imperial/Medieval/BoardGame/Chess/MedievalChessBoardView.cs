using System.Numerics;
using Content.Shared.Imperial.Medieval.BoardGame;
using Content.Shared.Imperial.Medieval.BoardGame.Chess;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.BoardGame.Chess;

public sealed class MedievalChessBoardView : IMedievalBoardGameView
{
    private readonly BoxContainer _root;
    private readonly MedievalChessBoardControl _board;
    private readonly Label _promotionLabel;
    private readonly BoxContainer _promotion;
    private readonly List<MedievalBoardGameAction> _highlights = new();
    private readonly List<MedievalBoardGameAction> _pending = new();

    private MedievalBoardGameUiState? _state;
    private int? _localSeat;
    private int? _selected;

    public Control Root => _root;

    public event Action<MedievalBoardGameAction>? OnAction;

    public MedievalChessBoardView()
    {
        _board = new MedievalChessBoardControl();
        _board.OnSquare += OnSquare;
        _promotionLabel = new Label
        {
            Text = Loc.GetString("medieval-chess-promotion"),
            Visible = false,
            Margin = new Thickness(0, 6, 0, 0),
        };
        _promotion = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 4,
            Visible = false,
        };
        _root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Children = { _board, _promotionLabel, _promotion },
        };
    }

    public void Update(MedievalBoardGameUiState state, int? localSeat)
    {
        _state = state;
        _localSeat = localSeat;
        _selected = null;
        _highlights.Clear();
        ClearPromotion();
        Redraw();
    }

    private void OnSquare(int square)
    {
        if (_state == null)
            return;

        if (_pending.Count > 0)
            ClearPromotion();

        if (_selected is int from)
        {
            MedievalBoardGameAction? chosen = null;
            var choices = 0;
            foreach (var move in _highlights)
            {
                if (move.B != square)
                    continue;

                choices++;
                chosen = move;
            }

            if (choices > 1 && CanPlay)
            {
                ShowPromotion(square);
                return;
            }

            if (choices == 1 && chosen is { } only && CanPlay)
            {
                _selected = null;
                _highlights.Clear();
                Redraw();
                OnAction?.Invoke(only);
                return;
            }
        }

        var position = MedievalChessCodec.Read(_state.Data);
        var occupied = square is >= 0 and <= 63 ? position.Squares[square] : (byte)0;
        if (occupied == 0 || MedievalChess.IsBlack(occupied) == position.WhiteToMove)
        {
            _selected = null;
            _highlights.Clear();
            Redraw();
            return;
        }

        _selected = _selected == square ? null : square;
        RefreshHighlights();
        Redraw();
    }

    private void ShowPromotion(int target)
    {
        _pending.Clear();
        _promotion.RemoveAllChildren();
        foreach (var move in _highlights)
        {
            if (move.B != target)
                continue;

            _pending.Add(move);
            var button = new TextureButton
            {
                TextureNormal = _board.TextureFor((byte)move.C, _state?.TurnSeat == 1),
                MinSize = new Vector2(40, 40),
                ToolTip = PieceName((MedievalChessPiece)move.C),
            };
            var chosen = move;
            button.OnPressed += _ =>
            {
                ClearPromotion();
                _selected = null;
                _highlights.Clear();
                Redraw();
                OnAction?.Invoke(chosen);
            };
            _promotion.AddChild(button);
        }

        var visible = _pending.Count > 0;
        _promotion.Visible = visible;
        _promotionLabel.Visible = visible;
    }

    private void RefreshHighlights()
    {
        _highlights.Clear();
        if (_state == null || _selected is not int square)
            return;

        if (!MedievalBoardGameRulesRegistry.TryGet(MedievalChessRules.GameId, out var rules))
            return;

        foreach (var move in rules.Highlights(MedievalBoardGameSnapshot.FromUi(_state), new MedievalBoardGameAction { A = square }))
            _highlights.Add(move);
    }

    private void Redraw()
    {
        var position = MedievalChessCodec.Read(_state?.Data);
        var check = position.InCheck ? KingSquare(position) : -1;
        _board.Show(position, _localSeat == 1, _selected, _highlights, check);
    }

    private bool CanPlay =>
        _state != null
        && _state.Outcome == MedievalBoardGameOutcome.Playing
        && _localSeat == _state.TurnSeat;

    private void ClearPromotion()
    {
        _pending.Clear();
        _promotion.RemoveAllChildren();
        _promotion.Visible = false;
        _promotionLabel.Visible = false;
    }

    private static int KingSquare(MedievalChessPosition position)
    {
        var black = !position.WhiteToMove;
        var target = MedievalChess.Encode(MedievalChessPiece.King, black);
        for (var square = 0; square < 64; square++)
        {
            if (position.Squares[square] == target)
                return square;
        }

        return -1;
    }

    private static string PieceName(MedievalChessPiece piece)
    {
        var key = piece switch
        {
            MedievalChessPiece.Queen => "medieval-chess-piece-queen",
            MedievalChessPiece.Rook => "medieval-chess-piece-rook",
            MedievalChessPiece.Bishop => "medieval-chess-piece-bishop",
            MedievalChessPiece.Knight => "medieval-chess-piece-knight",
            _ => "",
        };

        return key.Length == 0 ? string.Empty : Loc.GetString(key);
    }
}

public sealed class MedievalChessBoardControl : Control
{
    private const float BoardSize = 384f;

    private static readonly Color Light = Color.FromHex("#F0D9B5");
    private static readonly Color Dark = Color.FromHex("#B58863");
    private static readonly Color Selected = Color.FromHex("#F6E58D");
    private static readonly Color Capture = Color.FromHex("#E07A5F");
    private static readonly Color Check = Color.FromHex("#E06A6A");
    private static readonly Color Frame = Color.FromHex("#5C3A21");
    private static readonly Color Dot = new(0f, 0f, 0f, 0.4f);

    [Dependency] private readonly IResourceCache _cache = default!;

    private readonly Dictionary<byte, Texture> _textures = new();
    private MedievalChessPosition _position = MedievalChessPosition.Initial();
    private readonly bool[] _quiet = new bool[64];
    private readonly bool[] _capture = new bool[64];
    private bool _flipped;
    private int? _selected;
    private int _check = -1;

    public event Action<int>? OnSquare;

    public MedievalChessBoardControl()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Stop;
        MinSize = new Vector2(BoardSize, BoardSize);
        LoadTextures();
    }

    public Texture? TextureFor(byte piece, bool black)
    {
        var encoded = piece > 0x7F ? piece : MedievalChess.Encode((MedievalChessPiece)piece, black);
        return _textures.TryGetValue(encoded, out var texture) ? texture : null;
    }

    public void Show(
        MedievalChessPosition position,
        bool flipped,
        int? selected,
        IReadOnlyList<MedievalBoardGameAction> highlights,
        int checkSquare)
    {
        _position = position;
        _flipped = flipped;
        _selected = selected;
        _check = checkSquare;
        Array.Clear(_quiet);
        Array.Clear(_capture);
        foreach (var move in highlights)
        {
            if (move.B is < 0 or > 63)
                continue;

            if (_position.Squares[move.B] == 0 && move.B != _position.EnPassant)
                _quiet[move.B] = true;
            else
                _capture[move.B] = true;
        }
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        return new Vector2(BoardSize, BoardSize);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (PixelSize.X <= 0 || PixelSize.Y <= 0)
            return;

        handle.DrawRect(PixelSizeBox, Frame);
        var frame = PixelSize.X * 0.03f;
        var square = (PixelSize.X - frame * 2f) / 8f;
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                var index = Index(row, col);
                var color = (row + col) % 2 == 0 ? Light : Dark;
                if (index == _check)
                    color = Check;
                if (_capture[index])
                    color = Capture;
                if (_selected == index)
                    color = Selected;

                var origin = new Vector2(frame + col * square, frame + row * square);
                handle.DrawRect(UIBox2.FromDimensions(origin, new Vector2(square, square)), color);

                if (_quiet[index])
                    handle.DrawCircle(origin + new Vector2(square / 2f, square / 2f), square * 0.16f, Dot);
            }
        }

        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                var index = Index(row, col);
                if (_position.Squares[index] == 0 || !_textures.TryGetValue(_position.Squares[index], out var texture))
                    continue;

                var pawn = MedievalChess.Piece(_position.Squares[index]) == MedievalChessPiece.Pawn;
                var piece = square * (pawn ? 0.82f : 1.18f);
                var origin = new Vector2(frame + col * square, frame + row * square);
                var offsetY = pawn ? (square - piece) / 2f : square - piece;
                var pieceOrigin = origin + new Vector2((square - piece) / 2f, offsetY);
                handle.DrawTextureRect(texture, UIBox2.FromDimensions(pieceOrigin, new Vector2(piece, piece)));
            }
        }
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || PixelSize.X <= 0)
            return;

        var local = args.PointerLocation.Position - GlobalPixelPosition;
        var frame = PixelSize.X * 0.03f;
        var square = (PixelSize.X - frame * 2f) / 8f;
        var col = (int)((local.X - frame) / square);
        var row = (int)((local.Y - frame) / square);
        if (col is < 0 or > 7 || row is < 0 or > 7)
            return;

        var x = local.X - frame;
        var y = local.Y - frame;
        if (x < 0 || y < 0 || x >= square * 8f || y >= square * 8f)
            return;

        OnSquare?.Invoke(Index(row, col));
        args.Handle();
    }

    private int Index(int row, int col)
    {
        if (_flipped)
            return row * 8 + (7 - col);

        return (7 - row) * 8 + col;
    }

    private void LoadTextures()
    {
        if (!_cache.TryGetResource<RSIResource>(new ResPath("/Textures/Objects/Fun/Tabletop/chess_pieces.rsi"), out var resource))
            return;

        Add(resource, MedievalChessPiece.Pawn, false, "w_pawn");
        Add(resource, MedievalChessPiece.Rook, false, "w_rook");
        Add(resource, MedievalChessPiece.Knight, false, "w_knight");
        Add(resource, MedievalChessPiece.Bishop, false, "w_bishop");
        Add(resource, MedievalChessPiece.Queen, false, "w_queen");
        Add(resource, MedievalChessPiece.King, false, "w_king");
        Add(resource, MedievalChessPiece.Pawn, true, "b_pawn");
        Add(resource, MedievalChessPiece.Rook, true, "b_rook");
        Add(resource, MedievalChessPiece.Knight, true, "b_knight");
        Add(resource, MedievalChessPiece.Bishop, true, "b_bishop");
        Add(resource, MedievalChessPiece.Queen, true, "b_queen");
        Add(resource, MedievalChessPiece.King, true, "b_king");
    }

    private void Add(RSIResource resource, MedievalChessPiece piece, bool black, string state)
    {
        if (resource.RSI.TryGetState(state, out var rsiState))
            _textures[MedievalChess.Encode(piece, black)] = rsiState.Frame0;
    }
}

public sealed class MedievalChessUiSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        MedievalBoardGameViews.Register(MedievalChessRules.GameId, () => new MedievalChessBoardView());
    }
}
