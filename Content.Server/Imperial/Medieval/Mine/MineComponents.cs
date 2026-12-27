using Robust.Shared.Maths;

namespace Content.Server.Imperial.Medieval.Mine;

[RegisterComponent]
public sealed partial class DeepMineBoardComponent : Component
{
    public int Depth;
}

[RegisterComponent]
public sealed partial class DeepMineRockComponent : Component
{
    public Vector2i Cell;
    public bool Vein;
    public bool Raw;
    public bool Spent;
    public TimeSpan? Blast;
    public Vector2i? SoundedFrom;
    public EntityUid? Chalk;
}

public enum MineDevice : byte
{
    Capstan, Ladder, Sluice, Rune, Seal, Heart, Vent, Ground, Cocoon, Rubble, Support,
    Journal, Shortcut, Capsule, Fault, Damper, Brake, Note, Ward,
}

[RegisterComponent]
public sealed partial class DeepMineDeviceComponent : Component
{
    [DataField] public MineDevice Kind;
    public int Index;
    public int Taps;
    public TimeSpan Since;
}

[RegisterComponent]
public sealed partial class DeepMineWetComponent : Component;

[RegisterComponent]
public sealed partial class DeepMineProtectedComponent : Component;
