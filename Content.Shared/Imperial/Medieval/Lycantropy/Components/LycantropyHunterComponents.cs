using System;
using System.Collections.Generic;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent]
public sealed partial class LycantropyHunterShopPlacerComponent : Component
{
    [DataField]
    public EntProtoId ShopPrototype = "MedievalHunterShopHole";

    [DataField]
    public float CheckRadius = 0.4f;

    public bool HasSavedBalance;

    public int SavedBalance;
}

[RegisterComponent]
public sealed partial class LycantropyHunterShopComponent : Component
{
    [DataField]
    public EntProtoId RuinedPrototype = "MedievalHunterShopHoleRuined";

    [DataField]
    public EntProtoId DirewolfLairPrototype = "MedievalLycantropyDirewolfLair";

    [DataField]
    public EntProtoId PlacerPrototype = "MedievalHunterShopPlacer";

    [DataField]
    public float MaxDamagePerHit = 65f;

    [DataField]
    public float RegenPerSecond = 1f;

    [DataField]
    public float MaxHealth = 300f;

    public TimeSpan NextRegenTime = TimeSpan.Zero;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LycantropyCrossHuntComponent : Component
{
    [DataField]
    public int PointsOnExecute = 16;

    [DataField]
    public int PointsOnKiss = 32;

    [DataField]
    public int PointsOnInfectionAttempt = 4;

    [DataField]
    public float ExecuteDamage = 100f;

    [DataField]
    public TimeSpan ExecuteDuration = TimeSpan.FromSeconds(7);

    [DataField]
    public SoundSpecifier ExecuteSound = new SoundPathSpecifier("/Audio/Weapons/bladeslice.ogg");

    [ViewVariables, AutoNetworkedField]
    public int StoredPoints;
}

[Serializable, NetSerializable]
public sealed partial class LycantropyCrossExecuteDoAfterEvent : SimpleDoAfterEvent
{
}

[RegisterComponent]
public sealed partial class LycantropyHunterReinforcementComponent : Component
{
    [DataField]
    public EntProtoId SpawnerPrototype = "MedievalMonsterHunterWerewolfGhostRoleSpawner";

    [DataField]
    public string MarkerId = "LycantropyMonsterHunterSpawn";
}

public sealed class LycantropyInfectionAttemptEvent : EntityEventArgs
{
    public readonly EntityUid Attacker;
    public readonly EntityUid Victim;

    public LycantropyInfectionAttemptEvent(EntityUid attacker, EntityUid victim)
    {
        Attacker = attacker;
        Victim = victim;
    }
}

[RegisterComponent]
public sealed partial class LycantropyHunterShopRuinedComponent : Component
{
    [DataField]
    public EntProtoId DirewolfLairPrototype = "MedievalLycantropyDirewolfLair";

    [DataField]
    public float MaxHealth = 150f;

    public bool TransformedToLair;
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
    public EntProtoId SpawnEffectPrototype = "MedievalLateMobSpawnEffect";

    [DataField]
    public TimeSpan SpawnEffectDelay = TimeSpan.FromSeconds(2);

    [DataField]
    public SoundSpecifier SpawnSound = new SoundPathSpecifier("/Audio/Imperial/Medieval/mob_spawn_effect.ogg");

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
    public int PendingSpawns;
    public List<EntityUid> Defenders = new();
}
