using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.CollegiumGate;

[Prototype]
public sealed class CollegiumBiomePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public string Name = string.Empty;
    [DataField(required: true)] public string Summary = string.Empty;
    [DataField(required: true)] public string Floor = string.Empty;
    [DataField(required: true)] public EntProtoId AccentWall;
    [DataField(required: true)] public List<EntProtoId> Scenery = new();
    [DataField(required: true)] public Color Color;
    [DataField(required: true)] public List<EntProtoId> Enemies = new();
    [DataField(required: true)] public List<EntProtoId> Loot = new();
    [DataField] public string TrapDamage = "Piercing";
}

[Serializable, NetSerializable]
public enum CollegiumGateUiKey : byte { Key, Device }

[Serializable, NetSerializable]
public sealed class GateDeviceState(int number, GateMechanismKind kind, int limit, int[] entered,
    int cooldown, int powered, int prepared, int hazard, int request) : BoundUserInterfaceState
{
    public readonly int Number = number;
    public readonly GateMechanismKind Kind = kind;
    public readonly int Limit = limit;
    public readonly int[] Entered = entered;
    public readonly int Cooldown = cooldown;
    public readonly int Powered = powered;
    public readonly int Prepared = prepared;
    public readonly int Hazard = hazard;
    public readonly int Request = request;
}

[Serializable, NetSerializable]
public enum GateDeviceAction : byte { Rune, Clear, Activate, Request }

[Serializable, NetSerializable]
public sealed class GateDeviceInput(GateDeviceAction action, int step = 0, int rune = 0) : BoundUserInterfaceMessage
{
    public readonly GateDeviceAction Action = action;
    public readonly int Step = step;
    public readonly int Rune = rune;
}

// Only the current operator receives this message. Never put solutions in a shared UI state.
[Serializable, NetSerializable]
public sealed class GateSolutions(int revision, Dictionary<int, string> answers) : BoundUserInterfaceMessage
{
    public readonly int Revision = revision;
    public readonly Dictionary<int, string> Answers = answers;
}

[Serializable, NetSerializable]
public enum CollegiumGateVisual : byte { EntryOpen }

[Serializable, NetSerializable]
public enum CollegiumGatePhase : byte { Idle, Entry, Expedition, Rescue, Closing }

[Serializable, NetSerializable]
public enum GateModifier : byte { ShortFuse, Plentiful, Reinforcements, Trapped, Blackout, Warded, Relays, Cryptic, LowPower, SignalLag }

[Serializable, NetSerializable]
public enum GateMechanismKind : byte { Seal, Trap, Relay, Cipher, Shutter, Alarm, Mine, Arc, Vent }

[Serializable, NetSerializable]
public enum GateCommand : byte { Open, Claim, Release, Enter, OperateDevice, Rescue, Ping, StartPuzzle, SubmitPuzzle }

[Serializable, NetSerializable]
public enum GatePuzzleKind : byte { Sum, Sequence, Wires }

[Serializable, NetSerializable]
public sealed record GateOffer(string Biome, int Size, int Danger, int Seconds, GateModifier[] Modifiers);

[Serializable, NetSerializable]
public sealed record GateRoom(Vector2i Cell, List<Vector2i> Passages, string Feature);

[Serializable, NetSerializable]
public sealed record GateMechanismView(int Id, Vector2i Cell, Vector2i? OtherSide, GateMechanismKind Kind, bool Enabled,
    int PoweredSeconds, int HazardSeconds, int CodeProgress, GatePuzzleView? Puzzle, bool Poisoning, Vector2i Direction, int PreparedSeconds, int RequestSeconds);

[Serializable, NetSerializable]
public sealed record GatePuzzleView(GatePuzzleKind Kind, int Ticket, int First, int Second, int Progress,
    string Preview, int PreviewSeconds, int A, int B, int C, int D);

[Serializable, NetSerializable]
public sealed record GateExplorer(NetEntity Entity, string Name, Vector2i? Cell, bool Alive, int? Health, bool Critical);

[Serializable, NetSerializable]
public sealed class CollegiumGateState(
    int level, int revision, CollegiumGatePhase phase, int seconds, string operatorName, GateOffer[] offers,
    GateOffer? destination, List<GateRoom> rooms, List<GateMechanismView> mechanisms, List<GateExplorer> explorers,
    Vector2i? ping, int remoteCharges, NetEntity? operatorEntity) : BoundUserInterfaceState
{
    public readonly int Level = level;
    public readonly int Revision = revision;
    public readonly CollegiumGatePhase Phase = phase;
    public readonly int Seconds = seconds;
    public readonly NetEntity? Operator = operatorEntity;
    public readonly string OperatorName = operatorName;
    public readonly GateOffer[] Offers = offers;
    public readonly GateOffer? Destination = destination;
    public readonly List<GateRoom> Rooms = rooms;
    public readonly List<GateMechanismView> Mechanisms = mechanisms;
    public readonly List<GateExplorer> Explorers = explorers;
    public readonly Vector2i? Ping = ping;
    public readonly int RemoteCharges = remoteCharges;
}

[Serializable, NetSerializable]
public sealed class GateSpeechMessage(string text) : BoundUserInterfaceMessage
{
    public readonly string Text = text;
}

[Serializable, NetSerializable]
public sealed class CollegiumGateMessage(GateCommand command, int revision, int index = 0,
    NetEntity explorer = default, Vector2i cell = default, int ticket = 0, int choice = 0) : BoundUserInterfaceMessage
{
    public readonly GateCommand Command = command;
    public readonly int Revision = revision;
    public readonly int Index = index;
    public readonly NetEntity Explorer = explorer;
    public readonly Vector2i Cell = cell;
    public readonly int Ticket = ticket;
    public readonly int Choice = choice;
}
