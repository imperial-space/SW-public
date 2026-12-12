using Content.Shared.Imperial.Medieval.ItemChoiceKit;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.ItemChoiceKit;

public sealed class ItemChoiceKitBoundUserInterface : BoundUserInterface
{
    private ItemChoiceKitWindow? _window;

    public ItemChoiceKitBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<ItemChoiceKitWindow>();
        _window.OnConfirmSelection += optionId => SendMessage(new ItemChoiceKitSelectMessage(optionId));
        _window.Populate(Owner);
    }
}
