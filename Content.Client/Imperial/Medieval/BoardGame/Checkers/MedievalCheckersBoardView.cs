using System.Numerics;
using Content.Shared.Imperial.Medieval.BoardGame;
using Content.Shared.Imperial.Medieval.BoardGame.Checkers;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.BoardGame.Checkers;

public sealed class MedievalCheckersBoardView : IMedievalBoardGameView
{
    private readonly MedievalCheckersBoardControl _board;
    private readonly List<MedievalBoardGameAction> _highlights = new();

    private MedievalBoardGameUiState? _state;
    private int? _localSeat;
    private int? _selected;

    public Control Root => _board;

    public event Action<MedievalBoardGameAction>? OnAction;

    public MedievalCheckersBoardView()
    {
        _board = new MedievalCheckersBoardControl();
        _board.OnSquare += OnSquare;
    }

    public void Update(MedievalBoardGameUiState state, int? localSeat)
    {
        _state = state;
        _localSeat = localSeat;
        var position = MedievalCheckersCodec.Read(state.Data);
        _selected = position.Chain >= 0 ? position.Chain : null;
        RefreshHighlights();
        Redraw();
    }

    private void OnSquare(int square)
    {
        if (_state == null)
            return;

        var position = MedievalCheckersCodec.Read(_state.Data);
        if (position.Chain >= 0)
        {
            TrySend(square);
            return;
        }

        if (_selected is int && TrySend(square))
            return;

        var occupied = square is >= 0 and <= 63 ? position.Squares[square] : (byte)0;
        if (occupied == 0 || MedievalCheckers.IsBlack(occupied) == position.WhiteToMove)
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

    private bool TrySend(int square)
    {
        if (!CanPlay)
            return false;

        foreach (var move in _highlights)
        {
            if (move.B != square)
                continue;

            _selected = null;
            _highlights.Clear();
            Redraw();
            OnAction?.Invoke(move);
            return true;
        }

        return false;
    }

    private void RefreshHighlights()
    {
        _highlights.Clear();
        if (_state == null || _selected is not int square)
            return;

        if (!MedievalBoardGameRulesRegistry.TryGet(MedievalCheckersRules.GameId, out var rules))
            return;

        foreach (var move in rules.Highlights(MedievalBoardGameSnapshot.FromUi(_state), new MedievalBoardGameAction { A = square }))
            _highlights.Add(move);
    }

    private void Redraw()
    {
        _board.Show(MedievalCheckersCodec.Read(_state?.Data), _localSeat == 1, _selected, _highlights);
    }

    private bool CanPlay =>
        _state != null
        && _state.Outcome == MedievalBoardGameOutcome.Playing
        && _localSeat == _state.TurnSeat;
}

public sealed class MedievalCheckersBoardControl : Control
{
    private const float BoardSize = 384f;

    private static readonly Color Light = Color.FromHex("#F0D9B5");
    private static readonly Color Dark = Color.FromHex("#B58863");
    private static readonly Color Selected = Color.FromHex("#F6E58D");
    private static readonly Color Capture = Color.FromHex("#E07A5F");
    private static readonly Color Frame = Color.FromHex("#5C3A21");
    private static readonly Color Dot = new(0f, 0f, 0f, 0.4f);
    private static readonly Color Taken = new(1f, 1f, 1f, 0.35f);

    [Dependency] private readonly IResourceCache _cache = default!;

    private readonly Dictionary<byte, Texture> _textures = new();
    private MedievalCheckersPosition _position = MedievalCheckersPosition.Initial();
    private readonly bool[] _quiet = new bool[64];
    private readonly bool[] _capture = new bool[64];
    private bool _flipped;
    private int? _selected;

    public event Action<int>? OnSquare;

    public MedievalCheckersBoardControl()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Stop;
        MinSize = new Vector2(BoardSize, BoardSize);
        LoadTextures();
    }

    public void Show(MedievalCheckersPosition position, bool flipped, int? selected, IReadOnlyList<MedievalBoardGameAction> highlights)
    {
        _position = position;
        _flipped = flipped;
        _selected = selected;
        Array.Clear(_quiet);
        Array.Clear(_capture);
        foreach (var move in highlights)
        {
            if (move.B is < 0 or > 63)
                continue;

            if (Jumped(position, move.A, move.B))
                _capture[move.B] = true;
            else
                _quiet[move.B] = true;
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

                var piece = square * 0.92f;
                var origin = new Vector2(frame + col * square, frame + row * square);
                var pieceOrigin = origin + new Vector2((square - piece) / 2f, (square - piece) / 2f);
                var tint = _position.IsDoomed(index) ? Taken : Color.White;
                handle.DrawTextureRect(texture, UIBox2.FromDimensions(pieceOrigin, new Vector2(piece, piece)), tint);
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

    private static bool Jumped(MedievalCheckersPosition position, int from, int to)
    {
        var fileDelta = Math.Sign(MedievalCheckers.File(to) - MedievalCheckers.File(from));
        var rankDelta = Math.Sign(MedievalCheckers.Rank(to) - MedievalCheckers.Rank(from));
        if (fileDelta == 0)
            return false;

        var file = MedievalCheckers.File(from) + fileDelta;
        var rank = MedievalCheckers.Rank(from) + rankDelta;
        while (file != MedievalCheckers.File(to) || rank != MedievalCheckers.Rank(to))
        {
            if (!OnBoard(file, rank))
                return false;

            if (position.Squares[rank * 8 + file] != 0)
                return true;

            file += fileDelta;
            rank += rankDelta;
        }

        return false;
    }

    private static bool OnBoard(int file, int rank)
    {
        return file is >= 0 and <= 7 && rank is >= 0 and <= 7;
    }

    private void LoadTextures()
    {
        if (!_cache.TryGetResource<RSIResource>(new ResPath("/Textures/Objects/Fun/Tabletop/checker_pieces.rsi"), out var resource))
            return;

        Add(resource, MedievalCheckersPiece.Man, false, "w_checker_piece");
        Add(resource, MedievalCheckersPiece.King, false, "w_checker_crown");
        Add(resource, MedievalCheckersPiece.Man, true, "b_checker_piece");
        Add(resource, MedievalCheckersPiece.King, true, "b_checker_crown");
    }

    private void Add(RSIResource resource, MedievalCheckersPiece piece, bool black, string state)
    {
        if (resource.RSI.TryGetState(state, out var rsiState))
            _textures[MedievalCheckers.Encode(piece, black)] = rsiState.Frame0;
    }
}

public sealed class MedievalCheckersUiSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        MedievalBoardGameViews.Register(MedievalCheckersRules.GameId, () => new MedievalCheckersBoardView());
    }
}
