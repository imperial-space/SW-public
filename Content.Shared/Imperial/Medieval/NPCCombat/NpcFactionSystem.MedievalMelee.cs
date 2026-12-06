using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Robust.Shared.Player;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    internal bool AllowsNpcMeleeTarget(EntityUid attacker, EntityUid target)
    {
        if (IsEntityFriendly(attacker, target))
            return false;

        if (_exceptionQuery.TryGetComponent(attacker, out var exception))
        {
            if (exception.Ignored.Contains(target))
                return false;
            if (exception.Hostiles.Contains(target))
                return true;
        }

        if (TryComp<NpcFactionMemberComponent>(target, out var member))
            return TryComp<NpcFactionMemberComponent>(attacker, out var source) &&
                source.HostileFactions.Overlaps(member.Factions);

        // Factionless obstacles and props retain ordinary melee contact.
        return !HasComp<MobStateComponent>(target) && !HasComp<ActorComponent>(target);
    }
}
