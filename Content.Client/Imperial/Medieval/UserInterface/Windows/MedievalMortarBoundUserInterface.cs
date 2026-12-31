using Content.Shared.Containers.ItemSlots;
using Content.Shared.Kitchen;
using Content.Shared.Kitchen.Components;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client.Imperial.Medieval.UserInterface.Windows;

/// <summary>
///     imperial medieval - drives <see cref="MedievalMortarMenu"/>. Sends the stock reagent grinder messages,
///     so the grinding itself is untouched.
/// </summary>
[UsedImplicitly]
public sealed class MedievalMortarBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private MedievalMortarMenu? _menu;

    public MedievalMortarBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<MedievalMortarMenu>();
        _menu.SetMortar(Owner);
        _menu.UpdateUi();

        _menu.OnGrind += () => SendPredictedMessage(new ReagentGrinderStartMessage(GrinderProgram.Grind));
        _menu.OnJuice += () => SendPredictedMessage(new ReagentGrinderStartMessage(GrinderProgram.Juice));
        _menu.OnToggleAuto += () => SendPredictedMessage(new ReagentGrinderToggleAutoModeMessage());

        // with a vessel in the slot this takes it out, with an empty slot it puts in the one from the hand
        _menu.OnVesselPressed += () => SendPredictedMessage(new ItemSlotButtonPressedEvent(ReagentGrinderComponent.BeakerSlotId));

        _menu.OnIngredientPressed += uid =>
            SendPredictedMessage(new ReagentGrinderEjectChamberContentMessage(EntMan.GetNetEntity(uid)));
    }

    public override void Update()
    {
        base.Update();
        _menu?.UpdateUi();
    }
}
