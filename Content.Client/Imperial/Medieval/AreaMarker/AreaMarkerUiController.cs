using Content.Shared.Imperial.Medieval.AreaMarker;
using Robust.Client.UserInterface.Controllers;

namespace Content.Client.Imperial.Medieval.AreaMarker;

public sealed class AreaMarkerUiController : UIController, IOnSystemLoaded<AreaMarkerSystem>
{
    public event Action<string>? AreaEntered;

    // The client recreates event subscriptions on each connection.
    public void OnSystemLoaded(AreaMarkerSystem system)
    {
        SubscribeLocalEvent<AreaMarkerAnnounceEvent>(OnAreaMarkerAnnounce);
    }

    private void OnAreaMarkerAnnounce(ref AreaMarkerAnnounceEvent ev)
    {
        AreaEntered?.Invoke(ev.Message);
    }
}
