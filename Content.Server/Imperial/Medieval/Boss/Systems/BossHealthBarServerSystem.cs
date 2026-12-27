using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.Medieval.Boss;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;

namespace Content.Server.Imperial.Medieval.Boss;

public sealed class BossHealthBarServerSystem : EntitySystem
{
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BossComponent, ComponentStartup>(OnBossStartup);

        SubscribeLocalEvent<BossHealthBarComponent, ComponentStartup>(OnBarStartup);
        SubscribeLocalEvent<BossHealthBarComponent, MapInitEvent>(OnBarMapInit);
        SubscribeLocalEvent<BossHealthBarComponent, DamageChangedEvent>(OnBarDamageChanged);
        SubscribeLocalEvent<BossHealthBarComponent, MobStateChangedEvent>(OnBarMobStateChanged);
    }

    private void OnBossStartup(EntityUid uid, BossComponent boss, ComponentStartup args)
    {
        var bar = EnsureComp<BossHealthBarComponent>(uid);
        bar.MaxHp = boss.Health;
        bar.CurrentHp = boss.Health;
        bar.Active = boss.Active;
        Dirty(uid, bar);
        EntityManager.System<BossSystem>().InitializeBossHealth(uid, boss);
    }

    private void OnBarStartup(EntityUid uid, BossHealthBarComponent bar, ComponentStartup args)
    {
        SyncNonBossHealth(uid, bar);
    }

    private void OnBarMapInit(EntityUid uid, BossHealthBarComponent bar, MapInitEvent args)
    {
        SyncNonBossHealth(uid, bar);
    }

    private void OnBarDamageChanged(EntityUid uid, BossHealthBarComponent bar, DamageChangedEvent args)
    {
        SyncNonBossHealth(uid, bar);
    }

    private void OnBarMobStateChanged(EntityUid uid, BossHealthBarComponent bar, MobStateChangedEvent args)
    {
        SyncNonBossHealth(uid, bar);
    }

    public void SyncNonBossHealth(EntityUid uid, BossHealthBarComponent? bar = null)
    {
        if (!Resolve(uid, ref bar, false) || HasComp<BossComponent>(uid))
            return;

        var maxHp = bar.MaxHp;
        if (_mobThreshold.TryGetThresholdForState(uid, MobState.Dead, out var deadThreshold) &&
            deadThreshold is { } dead &&
            dead > FixedPoint2.Zero)
        {
            maxHp = dead.Float();
        }
        else if (_mobThreshold.TryGetThresholdForState(uid, MobState.Critical, out var critThreshold) &&
                 critThreshold is { } crit &&
                 crit > FixedPoint2.Zero)
        {
            maxHp = crit.Float();
        }

        bar.MaxHp = MathF.Max(1f, maxHp);

        var totalDamage = TryComp<DamageableComponent>(uid, out var damageable)
            ? _damage.GetTotalDamage((uid, damageable)).Float()
            : 0f;

        var isDead = _mobState.IsDead(uid);
        bar.CurrentHp = isDead ? 0f : MathF.Max(0f, bar.MaxHp - totalDamage);
        bar.Active = !isDead;
        bar.Visible = !isDead && bar.CurrentHp > 0f;
        Dirty(uid, bar);
    }

    public void SyncBossHealth(EntityUid uid, BossComponent boss, BossHealthBarComponent? bar = null)
    {
        if (!Resolve(uid, ref bar, false))
            return;

        bar.MaxHp = Math.Max(0f, boss.MaxHealth);
        bar.CurrentHp = Math.Clamp(boss.Health, 0f, bar.MaxHp);
        bar.Active = boss.Active && !boss.Finished;
        bar.Visible = !boss.Finished && boss.Health > 0f;
        Dirty(uid, bar);
    }
}
