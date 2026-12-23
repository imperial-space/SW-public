using Content.Shared.DoAfter;

namespace Content.Server.Imperial.Medieval.SkeletonInvasion;

[RegisterComponent]
public sealed partial class SkullBossStandPartComponent : Component
{
    [DataField]
    public int Idx = 0;

    [DataField]
    public bool Purified = false;

    public DoAfterId? Ritual;
    [DataField] public TimeSpan SealSignalDuration = TimeSpan.FromSeconds(6);
    public EntityUid? SealOwner;
    public TimeSpan SealExpires;
    public EntityUid? SealVisual;
    public bool Installed;
}
