using Content.Shared.Imperial.Medieval.CollegiumGate;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.CollegiumGate;

[RegisterComponent]
public sealed partial class CollegiumGateComponent : Component
{
    [DataField] public int Level = 1;
    public int Revision;
    public EntityUid? Operator;
    public GateOffer[] Offers = [];
    public CollegiumGateRun? Run;
}

public sealed class CollegiumGateRun(
    GateOffer offer, CollegiumLabyrinth layout, MapId map, EntityUid mapEntity, EntityUid grid,
    EntityCoordinates returns, TimeSpan entryDeadline)
{
    public readonly GateOffer Offer = offer;
    public readonly CollegiumLabyrinth Layout = layout;
    public readonly MapId Map = map;
    public readonly EntityUid MapEntity = mapEntity;
    public readonly EntityUid Grid = grid;
    public readonly EntityCoordinates Return = returns;
    public readonly HashSet<EntityUid> Inside = new();
    public readonly HashSet<Vector2i> Discovered = new();
    public readonly Dictionary<int, EntityUid> Mechanisms = new();
    public readonly HashSet<Vector2i> Treasure = new();
    public CollegiumGatePhase Phase = CollegiumGatePhase.Entry;
    public TimeSpan Deadline = entryDeadline;
    public int Returned;
    public bool ExitUnlocked;
    public readonly HashSet<int> SentWarnings = new();
    public Vector2i? Ping;
    public TimeSpan PingExpires;
    public EntityUid? PingMarker;
    public int RemoteCharges = Array.Exists(offer.Modifiers, modifier => modifier == GateModifier.LowPower) ? 2 : -1;
    public readonly Dictionary<EntityUid, Vector2i> Tracking = new();
    public TimeSpan NextTracking;
}

[RegisterComponent]
public sealed partial class CollegiumGateOpeningKeyComponent : Component;

[RegisterComponent]
public sealed partial class CollegiumGateExitKeyComponent : Component
{
    public EntityUid Gate;
    public int Revision;
}

[RegisterComponent]
public sealed partial class CollegiumGateEndpointComponent : Component
{
    public EntityUid Gate;
    public int Revision;
}

[RegisterComponent]
public sealed partial class CollegiumGateMechanismComponent : Component
{
    [DataField] public GateMechanismKind Kind;
    public EntityUid Gate;
    public int Revision;
    public int Id;
    public Vector2i Cell;
    public Vector2i? OtherSide;
    public int Rune;
    public bool Enabled = true;
    public TimeSpan Cooldown;
    public TimeSpan PoweredUntil;
    public EntityUid? Blocker;
    public TimeSpan RequestUntil;
    public TimeSpan PreparedUntil;
    public TimeSpan FiresAt;
    public TimeSpan ActiveUntil;
    public TimeSpan NextPulse;
    public EntityUid? BackDial;
    public int[] Code = [];
    public readonly List<int> Entered = new();
    public int CodeProgress => Entered.Count;
    public GateOperatorPuzzle? Puzzle;
    public int PuzzleSerial;
}

public sealed class GateOperatorPuzzle(GatePuzzleKind kind, int ticket, int[] answers, int[] choices)
{
    public readonly GatePuzzleKind Kind = kind;
    public readonly int Ticket = ticket;
    public readonly int[] Answers = answers;
    public readonly int[] Choices = choices;
    public int First;
    public int Second;
    public int Progress;
    public TimeSpan PreviewUntil;
    public TimeSpan RetryAt;
}

[RegisterComponent]
public sealed partial class CollegiumGatePoisonRoomComponent : Component
{
    public bool Triggered;
    public readonly Dictionary<Vector2i, EntityUid> Bars = new();
    public EntityUid? Effect;
}

[RegisterComponent]
public sealed partial class CollegiumGateClueComponent : Component
{
    public EntityUid Mechanism;
}
