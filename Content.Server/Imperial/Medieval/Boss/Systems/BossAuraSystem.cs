using System.Linq;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Boss;

public sealed partial class BossAuraSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookupSystem = default!;
    [Dependency] private readonly BossFighterSystem _bossFighterSystem = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    TimeSpan _nextCheckTime = TimeSpan.Zero;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_nextCheckTime > _timing.CurTime)
            return;

        var query = EntityManager.EntityQueryEnumerator<BossAuraComponent>();
        while (query.MoveNext(out var uid, out var auraComponent))
        {
            SyncBossFighter((uid, auraComponent));
        }

        _nextCheckTime += _timing.CurTime + TimeSpan.FromSeconds(1f);
    }

    private void SyncBossFighter(Entity<BossAuraComponent> bossEntity)
    {
        if (!TryComp<BossComponent>(bossEntity, out var bossComponent))
            return;

        var playersInRange = _lookupSystem.GetEntitiesInRange<ActorComponent>(Transform(bossEntity).Coordinates, bossEntity.Comp.Radius);


        AddBossFighter((bossEntity.Owner, bossEntity.Comp, bossComponent), playersInRange);
        RemoveBossFighter((bossEntity.Owner, bossEntity.Comp, bossComponent), playersInRange);
    }

    private void AddBossFighter(Entity<BossAuraComponent, BossComponent> bossEntity, HashSet<Entity<ActorComponent>> playersInRange)
    {
        foreach (var player in playersInRange)
        {
            _bossFighterSystem.AddBossFighter(player, bossEntity);
        }
    }

    private void RemoveBossFighter(Entity<BossAuraComponent, BossComponent> bossEntity, HashSet<Entity<ActorComponent>> playersInRange)
    {
        foreach (var player in bossEntity.Comp2.Players.ToArray())
        {
            if (!playersInRange.Any(p => p.Owner == player))
            {
                _bossFighterSystem.RemoveBossFighter(player, bossEntity);
            }
        }
    }
}
