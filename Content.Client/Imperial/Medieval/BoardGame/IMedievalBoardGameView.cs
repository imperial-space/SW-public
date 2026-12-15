using Content.Shared.Imperial.Medieval.BoardGame;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.BoardGame;

public interface IMedievalBoardGameView
{
    Control Root { get; }

    event Action<MedievalBoardGameAction>? OnAction;

    void Update(MedievalBoardGameUiState state, int? localSeat);
}

public static class MedievalBoardGameViews
{
    private static readonly Dictionary<string, Func<IMedievalBoardGameView>> Factories = new();

    public static void Register(string id, Func<IMedievalBoardGameView> factory)
    {
        Factories[id] = factory;
    }

    public static bool TryCreate(string id, out IMedievalBoardGameView? view)
    {
        if (!Factories.TryGetValue(id, out var factory))
        {
            view = null;
            return false;
        }

        view = factory();
        return true;
    }
}
