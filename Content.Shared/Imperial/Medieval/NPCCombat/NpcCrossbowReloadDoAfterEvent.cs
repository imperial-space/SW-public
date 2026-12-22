using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

[Serializable, NetSerializable]
public sealed partial class NpcCrossbowReloadDoAfterEvent : SimpleDoAfterEvent;
