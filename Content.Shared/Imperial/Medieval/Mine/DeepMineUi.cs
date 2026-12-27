using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Mine;

[Serializable, NetSerializable]
public enum DeepMineUiKey : byte { Board }

[Serializable, NetSerializable]
public enum MineAction : byte
{
    Ready, Select, Walk, Call, Ride, Repair, Recover, Ring, Bind, Mark, Material, Quantity, Place,
    Post, Claim, Store, Withdraw, Ship, Cancel, Suggest, Confirm, Vote,
}

[Serializable, NetSerializable]
public sealed class MineCommand(MineAction action, int value) : BoundUserInterfaceMessage
{
    public readonly MineAction Action = action;
    public readonly int Value = value;
}

[Serializable, NetSerializable]
public sealed record MineButton(string Title, MineAction Action, int Value = 0);

[Serializable, NetSerializable]
public sealed class MineReport(int selected, string title, string[] wings, string[] chart,
    string[] info, MineButton[][] controls) : BoundUserInterfaceMessage
{
    public readonly int Selected = selected;
    public readonly string Title = title;
    public readonly string[] Wings = wings;
    public readonly string[] Chart = chart;
    public readonly string[] Info = info;
    public readonly MineButton[][] Controls = controls;
}
