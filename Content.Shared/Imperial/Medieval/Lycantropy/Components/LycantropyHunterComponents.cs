using System;
using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent, NetworkedComponent]
public sealed partial class LycantropyMonsterHunterComponent : Component
{
    public bool ProfileApplied;
}

[RegisterComponent]
public sealed partial class LycantropyMonsterHunterSpawnerComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyHunterShopPlacerComponent : Component
{
    [DataField]
    public EntProtoId ShopPrototype = "MedievalHunterShopHole";

    [DataField]
    public float CheckRadius = 0.4f;
}

[RegisterComponent]
public sealed partial class LycantropyHunterShopComponent : Component
{
    [DataField]
    public EntProtoId DirewolfLairPrototype = "MedievalLycantropyDirewolfLair";

    public EntityUid? LastAttacker;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class LycantropyDirewolfComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyDirewolfLairComponent : Component
{
    [DataField]
    public EntProtoId DirewolfPrototype = "MedievalMobDirewolf";

    [DataField]
    public int InitialSpawnMin = 3;

    [DataField]
    public int InitialSpawnMax = 4;

    [DataField]
    public int MaxDefenders = 15;

    [DataField]
    public float DetectionRadius = 35f;

    [DataField]
    public TimeSpan SpawnInterval = TimeSpan.FromSeconds(15);

    public TimeSpan NextSpawnCheck = TimeSpan.Zero;
    public List<EntityUid> Defenders = new();
}
