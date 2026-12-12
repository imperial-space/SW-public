using Content.Shared.Imperial.Medieval.EventShop;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.EventShop;

public sealed class EventShopBoundUserInterface : BoundUserInterface
{
    private EventShopWindow? _window;

    public EventShopBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<EventShopWindow>();
        _window.OnBuy += (categoryId, itemIndex) => SendMessage(new EventShopBuyMessage(categoryId, itemIndex));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (_window != null && state is EventShopBoundUserInterfaceState cast)
            _window.UpdateState(cast);
    }
}
