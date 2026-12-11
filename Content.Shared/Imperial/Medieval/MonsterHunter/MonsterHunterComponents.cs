using System;
using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.MonsterHunter;

[RegisterComponent, NetworkedComponent]
public sealed partial class MonsterHunterComponent : Component
{
    public bool ProfileApplied;

    public TimeSpan NextShopMoveTime = TimeSpan.Zero;

    [DataField]
    public TimeSpan ShopMoveCooldown = TimeSpan.FromMinutes(10);

    [DataField]
    public Dictionary<string, int> MinimumStartingSkills = new()
    {
        ["Strength"] = 16,
        ["Agility"] = 16,
    };
}

[RegisterComponent]
public sealed partial class MonsterHunterSpawnerComponent : Component
{
}
