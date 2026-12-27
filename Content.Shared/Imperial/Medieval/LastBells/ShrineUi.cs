using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.LastBells;

[Serializable, NetSerializable]
public enum ShrineKey : byte { Oaths }

[Serializable, NetSerializable]
public enum ShrineAction : byte
{
    Read, Browse, Bind, Work, Confirm, Cancel, Consent, Withdraw, Invoke, Reserve, SignA, SignB, SignC,
    Reissue, Abandon, JoinGuard, JoinTable, EatLate, SupplyFood,
    TraceTool, TraceSeal, WriteA, WriteB, WriteC, WriteD, Toll, Warn,
    MarkFruit, SeedFund, FieldKitchen,
    StrikeLeft, StrikeCenter, StrikeRight, RepairKits, ReliefClamps,
    DelayLens, WardLens, ShareLens,
}

[Serializable, NetSerializable]
public sealed class ShrineRequest(ShrineAction action, int page, int version) : BoundUserInterfaceMessage
{
    public readonly ShrineAction Action = action;
    public readonly int Page = page;
    public readonly int Version = version;
}

[Serializable, NetSerializable]
public sealed record ShrineOption(ShrineAction Action, string Label, string? Note = null);

[Serializable, NetSerializable]
public sealed record ShrineDelivery(string Cargo, string Status, string Destination, bool Nearby, bool Ready);

[Serializable, NetSerializable]
public sealed record ShrineInvitation(string Message, ShrineOption? Option);

[Serializable, NetSerializable]
public sealed class ShrineReport(int page, int version, string heading, string clock, string task,
    string[] paragraphs, ShrineOption[] options, ShrineDelivery? delivery, ShrineInvitation[] invitations) : BoundUserInterfaceMessage
{
    public readonly ShrineInvitation[] Invitations = invitations;
    public readonly ShrineDelivery? Delivery = delivery;
    public readonly int Page = page;
    public readonly int Version = version;
    public readonly string Heading = heading;
    public readonly string Clock = clock;
    public readonly string Task = task;
    public readonly string[] Paragraphs = paragraphs;
    public readonly ShrineOption[] Options = options;
}
