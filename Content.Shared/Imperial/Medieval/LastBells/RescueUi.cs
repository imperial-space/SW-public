using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.LastBells;

[Serializable, NetSerializable]
public enum RescueUiKey : byte { Board }

[Serializable, NetSerializable]
public enum RescueAction : byte
{
    Read, Survey, Plan, Supply, Substitute, Fit, Trial, Correct, First, Second, Third,
    Launch, Emergency, Maintain, Expand, Signal, Depart, Enter, Cancel, Transfer,
    Load, Brace, TurnWest, TurnEast, Star, Flame, Wave, Campaign, CampaignLabor,
    Descend, Ascend, Sow, Sift,
    Caulk, Refit, Patch, Rig, JoinSkiff, LeaveSkiff,
    ReflectStar, ReflectFlame, ReflectWave, HoldLight, Redirect,
    Probe, WindCoil, Ground, SendCart, WitnessStone, WitnessTable, WitnessRelic,
}

[Serializable, NetSerializable]
public sealed class RescueCommand(RescueAction action, int revision, NetEntity? subject = null) : BoundUserInterfaceMessage
{
    public readonly RescueAction Action = action;
    public readonly NetEntity? Subject = subject;
    public readonly int Revision = revision;
}

[Serializable, NetSerializable]
public sealed record RescueOption(RescueAction Action, string Text, NetEntity? Subject);

[Serializable, NetSerializable]
public sealed record CityReport(int West, int Centre, int East, bool WestTurn, bool Ventilated, bool Due,
    bool Sprouted, bool Sheltered);

[Serializable, NetSerializable]
public sealed record SolarChart(int Branch, Vector2 Direction, Vector2? Alternative, Vector2? Fading,
    bool Dark, int Mirror, bool Due);

[Serializable, NetSerializable]
public sealed record PierReport(int Leak, bool Broken, int Davit, bool Rigged, int Boarding, int Capacity,
    int Sailing, int BoatCrew, int BoatCapacity, int BoatSailing, int Station);

[Serializable, NetSerializable]
public sealed record GateReport(int Station, int First, int Second, int Step, int FreightSide,
    bool Grounded, bool Sent, bool Resting, int Seats);

[Serializable, NetSerializable]
public sealed record GroveReport(int Station, int West, int East, bool WestLit, bool EastLit,
    bool Live, bool Sheltered, int Residents, int Capacity);

[Serializable, NetSerializable]
public sealed class RescueReport(string title, string phase, int progress, string instruction, string[] details,
    RescueOption[] options, int revision, CityReport? city, SolarChart? sun, PierReport? pier,
    GateReport? gate, GroveReport? grove) : BoundUserInterfaceMessage
{
    public readonly GateReport? Gate = gate;
    public readonly GroveReport? Grove = grove;
    public readonly CityReport? City = city;
    public readonly SolarChart? Sun = sun;
    public readonly PierReport? Pier = pier;
    public readonly string Title = title;
    public readonly string Phase = phase;
    public readonly int Progress = progress;
    public readonly string Instruction = instruction;
    public readonly string[] Details = details;
    public readonly RescueOption[] Options = options;
    public readonly int Revision = revision;
}
