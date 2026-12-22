using System.Linq;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Robust.Shared.Player;

namespace Content.Shared.Imperial.Medieval.Poise.MeleeLockOn;

public sealed partial class MeleeLockOnSystem
{
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly NpcFactionSystem _npcFactions = default!;

    public bool UsesNpcMeleeTargeting(EntityUid user) =>
        _net.IsServer && HasComp<ActiveNPCComponent>(user) &&
        !_players.TryGetSessionByEntity(user, out _);

    public bool CanNpcHit(EntityUid user, EntityUid target)
    {
        if (target == user || TerminatingOrDeleted(target))
            return false;

        return _npcFactions.AllowsNpcMeleeTarget(user, target);
    }

    public bool CanHitMeleeTarget(EntityUid user, EntityUid target) =>
        !UsesNpcMeleeTargeting(user) || CanNpcHit(user, target);

    public NetEntity? GetChargedPlayerTarget(EntityUid user)
    {
        if (UsesNpcMeleeTargeting(user) || GetTarget(user) is not { } target)
            return null;

        // The client only supports TryGetSessionByEntity for its own actor.
        var isPlayer = _net.IsServer
            ? _players.TryGetSessionByEntity(target, out _)
            : _players.Sessions.Any(session => session.AttachedEntity == target);
        return isPlayer ? GetNetEntity(target) : null;
    }
}
