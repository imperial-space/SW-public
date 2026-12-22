using Robust.Server.GameStates;
using Robust.Shared.Player;

namespace Content.Server.Imperial.Medieval.Boss;

public sealed partial class BossFighterSystem : EntitySystem
{
    [Dependency] private readonly PvsOverrideSystem _pvsOverrideSystem = default!;

    /// <summary>
    /// Adds BossFighterComponent, Adds boss in BossFighterComponent.Bosses, Adds player to BossComponent.Player, adds boss override PVS to player
    /// </summary>
    /// <param name="playerUid"></param>
    /// <param name="bossUid"></param>
    public void AddBossFighter(EntityUid playerUid, EntityUid bossUid)
    {
        if (!TryComp<BossComponent>(bossUid, out var bossComponent))
            return;

        var bossFighterComponent = EnsureComp<BossFighterComponent>(playerUid);

        if (!bossFighterComponent.Bosses.Contains(GetNetEntity(bossUid)))
        {
            bossFighterComponent.Bosses.Add(GetNetEntity(bossUid));
            Dirty(playerUid, bossFighterComponent);
        }

        if (!bossComponent.Players.Contains(playerUid))
            bossComponent.Players.Add(playerUid);


        if (!TryComp<ActorComponent>(playerUid, out var actorComponent))
            return;
        _pvsOverrideSystem.AddSessionOverride(bossUid, actorComponent.PlayerSession);
    }

    /// <summary>
    /// Removes boss in BossFighterComponent.Bosses, Removes BossFighterComponent if no bosses in BossFighterComponent, removes player from BossComponent.Players, removes boss override PVS to player
    /// </summary>
    /// <param name="playerUid"></param>
    /// <param name="bossUid"></param>

    public void RemoveBossFighter(EntityUid playerUid, EntityUid bossUid)
    {
        if (!TryComp<BossFighterComponent>(playerUid, out var bossFighterComponent))
            return;

        if (!TryComp<BossComponent>(bossUid, out var bossComponent))
            return;

        bossFighterComponent.Bosses.Remove(GetNetEntity(bossUid));

        if (bossFighterComponent.Bosses.Count == 0)
            RemComp<BossFighterComponent>(playerUid);

        bossComponent.Players.Remove(playerUid);

        if (!TryComp<ActorComponent>(playerUid, out var actorComponent))
            return;
        _pvsOverrideSystem.RemoveSessionOverride(bossUid, actorComponent.PlayerSession);
    }

}
