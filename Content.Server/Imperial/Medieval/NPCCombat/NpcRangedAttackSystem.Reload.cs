using Content.Shared.ActionBlocker;
using Content.Shared.DoAfter;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;

namespace Content.Server.Imperial.Medieval.NPCCombat;

public sealed partial class NpcRangedAttackSystem
{
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;

    private void ConfigureAmmoReload(Entity<NpcRangedAttackComponent> npc, SoundSpecifier? rechargeSound)
    {
        if (npc.Comp.WindupAnimation == NpcRangedWindupAnimation.Crossbow)
        {
            RemComp<RechargeBasicEntityAmmoComponent>(npc);
            EnsureComp<DoAfterComponent>(npc);
            var reload = EnsureComp<NpcCrossbowReloadComponent>(npc);
            reload.Delay = TimeSpan.FromSeconds(npc.Comp.RechargeCooldown);
            reload.Sound = rechargeSound;
            return;
        }

        var recharge = EnsureComp<RechargeBasicEntityAmmoComponent>(npc);
        recharge.RechargeCooldown = npc.Comp.RechargeCooldown;
        recharge.RechargeSound = rechargeSound;
        if (npc.Comp.WindupAnimation == NpcRangedWindupAnimation.Biological)
            recharge.ShowExamineText = false;

        Dirty(npc, recharge);
    }

    private void UpdateCrossbowReloads()
    {
        var query = EntityQueryEnumerator<NpcCrossbowReloadComponent, BasicEntityAmmoProviderComponent>();
        while (query.MoveNext(out var uid, out var reload, out var ammo))
        {
            if (_doAfter.IsRunning(reload.ActiveReload))
                continue;

            if (ammo.Count is not { } count || ammo.Capacity is not { } capacity || count >= capacity)
                continue;

            if (!_actionBlocker.CanInteract(uid, null))
                continue;

            var args = new DoAfterArgs(EntityManager, uid, reload.Delay, new NpcCrossbowReloadDoAfterEvent(), uid);
            if (_doAfter.TryStartDoAfter(args, out var id) && _doAfter.IsRunning(id))
                reload.ActiveReload = id;
        }
    }

    private void OnCrossbowReloadFinished(Entity<NpcCrossbowReloadComponent> npc, ref NpcCrossbowReloadDoAfterEvent args)
    {
        if (npc.Comp.ActiveReload is { } active && active != args.DoAfter.Id)
            return;

        npc.Comp.ActiveReload = null;
        if (args.Cancelled || !TryComp<BasicEntityAmmoProviderComponent>(npc, out var ammo))
            return;

        if (_guns.ChangeBasicEntityAmmoCount(npc, 1, ammo))
            _audio.PlayPvs(npc.Comp.Sound, npc.Owner);
    }

    private void OnCrossbowReloadShutdown(Entity<NpcCrossbowReloadComponent> npc, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(npc))
            _doAfter.Cancel(npc.Comp.ActiveReload);
    }
}

[RegisterComponent]
public sealed partial class NpcCrossbowReloadComponent : Component
{
    internal TimeSpan Delay;
    internal SoundSpecifier? Sound;
    internal DoAfterId? ActiveReload;
}
