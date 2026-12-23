using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.SkeletonInvasion;

public sealed partial class MorbiusGiftEvent : InstantActionEvent;

public sealed partial class MorbiusPlaceGiftEvent : WorldTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class MorbiusPsalmDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class MorbiusTransferDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed class MorbiusRecipientsEvent(Dictionary<NetEntity, string> recipients) : EntityEventArgs
{
    public readonly Dictionary<NetEntity, string> Recipients = recipients;
}

[Serializable, NetSerializable]
public sealed class MorbiusChooseRecipientEvent(NetEntity recipient) : EntityEventArgs
{
    public readonly NetEntity Recipient = recipient;
}

[Serializable, NetSerializable]
public sealed class MorbiusOfferEvent(NetEntity sender, string name, uint request) : EntityEventArgs
{
    public readonly NetEntity Sender = sender;
    public readonly string Name = name;
    public readonly uint Request = request;
}

[Serializable, NetSerializable]
public sealed class MorbiusAcceptEvent(NetEntity sender, uint request) : EntityEventArgs
{
    public readonly NetEntity Sender = sender;
    public readonly uint Request = request;
}

[Serializable, NetSerializable]
public sealed class MorbiusCompassEvent(string text) : EntityEventArgs
{
    public readonly string Text = text;
}
