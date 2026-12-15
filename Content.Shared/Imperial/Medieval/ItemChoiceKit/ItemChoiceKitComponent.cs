using System;
using System.Collections.Generic;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.ItemChoiceKit;

/// <summary>
/// Universal single-choice (or multi-item bundle) kit component that lets a user pick one option
/// through a medieval folio UI and confirm their choice.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ItemChoiceKitComponent : Component
{
    [DataField, AutoNetworkedField]
    public string TitleLocId = string.Empty;

    [DataField, AutoNetworkedField]
    public string HintLocId = string.Empty;

    [DataField, AutoNetworkedField]
    public string EmptySelectionLocId = "ui-item-choice-kit-empty-selection";

    [DataField, AutoNetworkedField]
    public string ConfirmLocId = "ui-item-choice-kit-confirm";

    [DataField, AutoNetworkedField]
    public string FoliantTheme = "wanderer";

    [DataField]
    public EntityWhitelist? UserWhitelist;

    [DataField]
    public string? WhitelistDeniedLocId;

    [DataField]
    public string? ClaimedLocId = "popup-item-choice-kit-claimed";

    [DataField]
    public bool ConsumeOnSelect = true;

    [DataField]
    public SoundSpecifier? SelectSound;

    [DataField, AutoNetworkedField]
    public List<ItemChoiceKitOption> Options = new();

    public bool Redeemed;
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class ItemChoiceKitOption
{
    [DataField(required: true)]
    public string Id = string.Empty;

    [DataField]
    public string? NameLocId;

    [DataField]
    public string? DescriptionLocId;

    [DataField(required: true)]
    public EntProtoId PreviewPrototype;

    [DataField(required: true)]
    public List<EntProtoId> Items = new();
}

[Serializable, NetSerializable]
public enum ItemChoiceKitUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class ItemChoiceKitSelectMessage : BoundUserInterfaceMessage
{
    public string OptionId;

    public ItemChoiceKitSelectMessage(string optionId)
    {
        OptionId = optionId;
    }
}
