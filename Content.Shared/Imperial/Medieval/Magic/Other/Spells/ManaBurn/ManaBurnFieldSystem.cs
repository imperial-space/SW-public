using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Popups;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Magic.ManaBurn;

public sealed partial class ManaBurnFieldSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedPopupSystem _popupSystem = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ManaSystem _mana = default!;

    [Dependency] private readonly SharedBossArenaRulesSystem _arena = default!;

    private static readonly TimeSpan MembershipInterval = TimeSpan.FromSeconds(0.25);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ManaBurnFieldComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_net.IsServer)
            return;

        var query = EntityQueryEnumerator<ManaBurnFieldComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_timing.CurTime < comp.BurnTime || comp.BurnDelay <= TimeSpan.Zero)
                continue;

            comp.BurnTime = _timing.CurTime + MembershipInterval;
            var source = new ManaSource(uid, "mana-burn");
            var rate = comp.BurnQuantity / (float) comp.BurnDelay.TotalSeconds;
            var targets = new HashSet<EntityUid>();
            foreach (var entity in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, comp.Radius))
            {
                if (_arena.BlocksFriendlyEffect(entity, uid, BossArenaDamageKind.Spells))
                    continue;

                if (!_mana.SetManaConsumption(entity, source, rate, false))
                    continue;

                targets.Add(entity);
                if (!comp.Affected.Contains(entity) && comp.BurnPopup != string.Empty)
                    _popupSystem.PopupEntity(Loc.GetString(comp.BurnPopup), entity);
            }

            foreach (var previous in comp.Affected)
            {
                if (!targets.Contains(previous))
                    _mana.RemoveManaConsumption(previous, source);
            }

            comp.Affected = targets;
        }
    }

    private void OnShutdown(EntityUid uid, ManaBurnFieldComponent comp, ComponentShutdown args)
    {
        if (!_net.IsServer)
            return;
        foreach (var target in comp.Affected)
            _mana.RemoveManaConsumption(target, new ManaSource(uid, "mana-burn"));
        comp.Affected.Clear();
    }
}
