using Content.Shared.Imperial.Medieval.BoardGame;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.BoardGame;

public sealed class MedievalBoardGameBoundUserInterface : BoundUserInterface
{
    private MedievalBoardGameWindow? _window;

    public MedievalBoardGameBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<MedievalBoardGameWindow>();
        if (EntMan.TryGetComponent<MetaDataComponent>(Owner, out var metadata))
            _window.Title = metadata.EntityName;

        _window.OnSit += seat => SendMessage(new MedievalBoardGameSitMessage(seat));
        _window.OnAction += action => SendMessage(new MedievalBoardGameActionMessage(action));
        _window.OnControl += control => SendMessage(new MedievalBoardGameControlMessage(control));
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (_window != null && state is MedievalBoardGameUiState game)
            _window.UpdateState(game);
    }
}
