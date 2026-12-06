using Content.Shared.DoAfter;
using Content.Shared.Movement.Systems;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Shared.Imperial.Medieval.Archery;

public sealed class MobileCrossbowReloadSystem : EntitySystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;

    private readonly List<ushort> _finishedReloads = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(SharedDoAfterSystem));
        SubscribeLocalEvent<CrossbowReloadSlowdownComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    internal void ApplySlowdown(DoAfterId reload, float multiplier)
    {
        var slowdown = EnsureComp<CrossbowReloadSlowdownComponent>(reload.Uid);
        slowdown.ActiveReloads[reload.Index] = multiplier;
        Dirty(reload.Uid, slowdown);
        _movement.RefreshMovementSpeedModifiers(reload.Uid);
    }

    private void OnRefreshSpeed(Entity<CrossbowReloadSlowdownComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var speed = 1f;
        foreach (var (index, multiplier) in ent.Comp.ActiveReloads)
        {
            if (_doAfter.IsRunning(ent, index))
                speed = MathF.Min(speed, multiplier);
        }

        args.ModifySpeed(speed);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<CrossbowReloadSlowdownComponent>();
        while (query.MoveNext(out var user, out var slowdown))
        {
            if (_net.IsClient && user != _players.LocalEntity)
                continue;

            _finishedReloads.Clear();
            foreach (var index in slowdown.ActiveReloads.Keys)
            {
                if (!_doAfter.IsRunning(user, index))
                    _finishedReloads.Add(index);
            }

            if (_finishedReloads.Count == 0)
                continue;

            foreach (var index in _finishedReloads)
                slowdown.ActiveReloads.Remove(index);

            if (slowdown.ActiveReloads.Count == 0)
                RemComp(user, slowdown);
            else
                Dirty(user, slowdown);

            _movement.RefreshMovementSpeedModifiers(user);
        }
    }
}
