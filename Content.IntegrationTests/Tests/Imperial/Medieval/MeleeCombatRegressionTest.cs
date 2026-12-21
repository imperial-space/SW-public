using System.Collections.Generic;
using Content.Server.Imperial.Medieval.Parry;
using Content.Shared.Actions;
using Content.Shared.CCVar;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.ArmorPiercing;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.MeleeParry;
using Content.Shared.MeleeParry.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MeleeCombatRegressionTest : RobustIntegrationTest
{
    private static readonly ProtoId<MedievalBlockProfilePrototype> LightWeaponProfile = "WeaponBlockLight";
    private readonly object _profileLock = new();
    private Task<IPrototypeManager> _profiles;

    private async Task<MedievalBlockProfilePrototype> GetTestProfile(ProtoId<MedievalBlockProfilePrototype> id)
    {
        Task<IPrototypeManager> profiles;
        lock (_profileLock)
        {
            profiles = _profiles ??= LoadTestProfiles();
        }

        return (await profiles).Index(id);
    }

    private async Task<IPrototypeManager> LoadTestProfiles()
    {
        var server = StartCombatServer("""
            - type: medievalBlockProfile
              id: TestGuardCosts
              guardPowerActiveHitCostMultiplier: 0.25
              guardPowerPassiveHitCostMultiplier: 0.75
              guardPowerPassiveDrain: 3

            - type: medievalBlockProfile
              id: TestGuardResistances
              bruteResistance: 0.4
              elementalResistance: 0.3
              explosionResistance: 0.3
              poiseResistance: 0.25
              activeResistanceMultiplier: 2
              resistanceCap: 0.9
            """);
        await server.WaitIdleAsync();
        return server.ResolveDependency<IPrototypeManager>();
    }

    [Test]
    public async Task ShieldProfileControlsGuardCostsAndPassiveDrain()
    {
        var profile = await GetTestProfile("TestGuardCosts");
        var active = new MedievalBlock(profile, true, Shield: EntityUid.Invalid);
        var passive = active with { Active = false };
        Assert.That(GuardPowerMath.HitCost(active, 20), Is.EqualTo(5f));
        Assert.That(GuardPowerMath.HitCost(passive, 20), Is.EqualTo(15f));
        Assert.That(GuardPowerMath.Rate(passive, 1f, 2f, shieldStance: false), Is.EqualTo(-3f));
        Assert.That(GuardPowerMath.Rate(passive, 1f, 2f, shieldStance: true), Is.Zero);
    }

    [TestCase(true, false, 20f)]
    [TestCase(false, false, 30f)]
    [TestCase(true, true, 10f)]
    [TestCase(false, true, 20f)]
    public async Task GuardPowerCostUsesRawPoise(bool active, bool shield, float expected)
    {
        var profile = await GetTestProfile(shield ? "ShieldBlockLight" : LightWeaponProfile);
        var block = new MedievalBlock(profile, active,
            Shield: shield ? EntityUid.Invalid : null, Weapon: shield ? null : EntityUid.Invalid);
        Assert.That(GuardPowerMath.HitCost(block, 20), Is.EqualTo(expected));
    }

    [TestCase(true, false, true, 0f, 0.7f)]
    [TestCase(false, false, true, 0.6f, 0.7f)]
    [TestCase(true, true, true, 0.6f, 0.7f)]
    [TestCase(true, false, false, 0.2f, 0.4f)]
    [TestCase(false, false, false, 0.6f, 0.7f)]
    public async Task ShieldGuardCoefficientsPreserveElementalAndLegacyRules(bool active, bool broken, bool enabled,
        float brute, float elemental)
    {
        var profile = await GetTestProfile("TestGuardResistances");
        var block = new MedievalBlock(profile, active, Shield: EntityUid.Invalid,
            GuardPowerMode: enabled, GuardBroken: broken);
        Assert.That(block.BruteCoefficient, Is.EqualTo(brute).Within(0.0001f));
        Assert.That(block.ElementalCoefficient, Is.EqualTo(elemental).Within(0.0001f));
        Assert.That(block.ExplosionCoefficient, Is.EqualTo(active ? 0.4f : 0.7f).Within(0.0001f));
        Assert.That(block.PoiseAndStaminaCoefficient, Is.EqualTo(active ? 0.5f : 0.75f));
        Assert.That(block.PoiseCoefficient, Is.EqualTo(enabled ? 1f : block.PoiseAndStaminaCoefficient));
        Assert.That(block.AbsorbsPoise, Is.EqualTo(enabled && !broken));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task GuardBreakKeepsInterceptedHitProtectionAndCannotBreakPoise(bool nearBreak)
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var entities = server.EntMan;
        var poiseSystem = server.System<PoiseSystem>();
        var damage = server.System<DamageableSystem>();

        await server.WaitAssertion(() =>
        {
            config.SetCVar(CCVars.GuardPowerEnabled, true);
            var grid = CreateGrid(server);
            (var defender, _) = SpawnFighter(server, grid, 1);
            (var attacker, _) = SpawnFighter(server, grid, 2);
            var poise = entities.EnsureComponent<PoiseComponent>(defender);
            var armor = entities.EnsureComponent<PoiseArmorComponent>(defender);
            armor.ProvidesArmorBonuses = false;
            armor.DamageCoefficient = 0.5f;
            poise.PoiseDamage = 0;
            var shield = entities.SpawnEntity("MedievalBucklerIron", new EntityCoordinates(grid, 1, 1));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(defender, shield, animate: false), Is.True);
            Assert.That(blocking.TryStartPlayerBlock(defender, shield, timing.CurTime, out var started), Is.True);
            var activation = started!.Value;
            var guard = blocking.GetGuard(defender, timing.CurTime)!.Value;
            var contact = new MedievalBlockContact(shield, guard, guard, activation.Start, true, CapturedActiveItem: shield);
            var order = blocking.BlockInputOrder;
            var impact = timing.CurTime;
            var state = entities.GetComponent<MedievalBlockStateComponent>(defender);
            var first = blocking.ResolveMeleeBlockAtImpact(defender, contact, impact, impact, order, out _);
            Assert.That(first?.AbsorbsPoise, Is.True);
            using (blocking.BeginConfirmedHit(attacker, new Dictionary<EntityUid, MedievalBlock?> { [defender] = first }, impactTime: impact))
                poiseSystem.TakePoiseDamage(defender, 20, source: attacker);
            Assert.That(blocking.TryGetGuardPower(defender, out var current, out var capacity), Is.True);
            Assert.That(current, Is.EqualTo(capacity - 10f), "Armor must not reduce Guard Power cost.");
            Assert.That(poise.PoiseDamage, Is.Zero);

            state.GuardPowerAtCheckpoint = 5f;
            // A 40-poise hit incurs 10 raw penalty, then 5 after armor. Only one
            // point fits without breaking the already damaged poise resource.
            var threshold = PoiseSystem.GetEffectivePoiseThreshold(poise);
            poise.PoiseDamage = nearBreak ? threshold - 2 : 0;
            var breaking = blocking.ResolveMeleeBlockAtImpact(defender, contact, impact, impact, order, out _);
            var shieldBefore = entities.GetComponent<DamageableComponent>(shield).TotalDamage;
            using (blocking.BeginConfirmedHit(attacker, new Dictionary<EntityUid, MedievalBlock?> { [defender] = breaking }, impactTime: impact))
            {
                var applied = damage.TryChangeDamage(defender, new DamageSpecifier { DamageDict = { ["Slash"] = 10 } }, origin: attacker);
                Assert.That(applied?.DamageDict.GetValueOrDefault("Slash").Float() ?? 0f, Is.Zero);
                Assert.That(entities.GetComponent<DamageableComponent>(shield).TotalDamage, Is.GreaterThan(shieldBefore));
                var ap = damage.TryChangeDamage(defender, new DamageSpecifier { DamageDict = { ["Piercing"] = 1 } },
                    ignoreResistances: true, origin: attacker);
                Assert.That(ap?.AnyPositive(), Is.True, "AP must remain an exception.");
                poiseSystem.TakePoiseDamage(defender, 40, source: attacker);
                Assert.That(blocking.GetBlockAgainst(defender, attacker)?.BruteCoefficient, Is.Zero,
                    "The guard-breaking hit keeps its original frozen profile.");
            }
            Assert.That(poise.PoiseDamage, Is.EqualTo(nearBreak ? threshold - 1 : 5));
            Assert.That(poise.PoiseBroken, Is.False);
            Assert.That(state.GuardPowerBroken, Is.True);
            Assert.That(state.OffBalanceUntil - state.OffBalanceFrom, Is.EqualTo(TimeSpan.FromSeconds(15)));
            Assert.That(state.ActiveUntil, Is.EqualTo(activation.End));
            Assert.That(blocking.TryGetGuardPower(defender, out current, out _), Is.True);
            Assert.That(current, Is.Zero);

            // A historical attack still inside that same active interval sees
            // the authoritative depleted resource rather than a fresh guard.
            var next = blocking.ResolveMeleeBlockAtImpact(defender, contact, impact, impact, order, out _);
            Assert.That(next?.GuardBroken, Is.True);
            Assert.That(next?.BruteCoefficient, Is.EqualTo(1f - guard.Profile.BruteResistance).Within(0.0001f));
            using (blocking.BeginConfirmedHit(attacker, new Dictionary<EntityUid, MedievalBlock?> { [defender] = next }, impactTime: impact))
                poiseSystem.TakePoiseDamage(defender, 20, source: attacker);
            Assert.That(poise.PoiseBroken, Is.EqualTo(nearBreak), "Subsequent hits may break actual poise normally.");
            if (!nearBreak)
                Assert.That(poise.PoiseDamage, Is.EqualTo(17), "Later poise damage gets armor and the 1.2x debuff, not the one-time 25% penalty.");
        });
    }

    [Test]
    public async Task PassiveDrainBreaksGuardWithoutPoiseDamageAndRecoversAtDebuffEnd()
    {
        using var server = StartCombatServer("""
            - type: medievalBlockProfile
              id: TestQuickReuse
              guardPower: 50
              regularDuration: 0.4
              reuseInterval: 0.4
              guardPowerWeaponDrain: 1.5
            """);
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var entities = server.EntMan;
        EntityUid user = default;
        EntityUid sword = default;
        int ticks = 0;
        TimeSpan recovery = default;
        await server.WaitAssertion(() =>
        {
            config.SetCVar(CCVars.GuardPowerEnabled, true);
            config.SetCVar(CCVars.GuardPowerOffBalanceDuration, 1f);
            (user, sword) = SpawnFighter(server, CreateGrid(server), 1);
            entities.GetComponent<AdvancedLightAttackComponent>(sword).BlockProfile = "TestQuickReuse";
            entities.EnsureComponent<PoiseComponent>(user).PoiseDamage = 0;
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var started, inputId: 1), Is.True);
            ticks = (int)Math.Ceiling((started!.Value.End - timing.CurTime) / timing.TickPeriod) + 1;
        });
        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            Assert.That(state.GuardPowerRate, Is.EqualTo(-1.5f));
            state.GuardPowerAtCheckpoint = 0.001f;
            state.GuardPowerCheckpointTime = timing.CurTime;
        });
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            Assert.That(state.GuardPowerBroken, Is.True);
            Assert.That(blocking.GetGuard(user, timing.CurTime), Is.Null);
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime), Is.Null,
                "An exhausted held guard must not show usable passive coverage.");
            Assert.That(entities.GetComponent<PoiseComponent>(user).PoiseDamage, Is.Zero);
            Assert.That(blocking.CanStartMeleeAttack(user), Is.True);
            Assert.That(blocking.GetMovementMultiplier(user, timing.CurTime), Is.Null);
            Assert.That(blocking.GetTurningMultiplier(user, timing.CurTime), Is.Null);
            Assert.That(state.GuardPowerRate, Is.EqualTo(1f));
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var started, inputId: 3), Is.True);
            Assert.That(started, Is.Not.Null, "Off Balance permits a timed active block.");
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime)?.Activation, Is.EqualTo(started),
                "The new active block must be visible during Guard Break.");
            Assert.That(state.GuardPowerRate, Is.Zero);
            recovery = state.OffBalanceUntil;
            ticks = (int)Math.Ceiling((recovery - timing.CurTime) / timing.TickPeriod) + 1;
        });
        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            Assert.That(state.GuardPowerBroken, Is.False);
            Assert.That(blocking.IsOffBalanceAt(user, timing.CurTime), Is.False);
            Assert.That(blocking.TryGetGuardPower(user, out var current, out var capacity), Is.True);
            Assert.That(state.GuardPowerBreakRecoveryFraction, Is.EqualTo(1f));
            Assert.That(current, Is.EqualTo(capacity).Within(1.5f * (float) timing.TickPeriod.TotalSeconds + 0.001f),
                "Guard Break restores full capacity, apart from any subsequent passive drain tick.");
            Assert.That(blocking.GetGuard(user, timing.CurTime)?.Active, Is.False);
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime)?.HeldItem, Is.EqualTo(sword));
            Assert.That(state.GuardPowerRate, Is.EqualTo(-1.5f));
        });
    }

    [TestCase(15)]
    [TestCase(30)]
    [TestCase(60)]
    public void GuardPowerCheckpointIsIndependentOfReadFrequency(int tickRate)
    {
        var start = TimeSpan.FromSeconds(10);
        var end = start + TimeSpan.FromSeconds(12);
        var samples = 12 * tickRate;
        for (var i = 0; i <= samples; i++)
        {
            var now = start + TimeSpan.FromSeconds((double) i / tickRate);
            Assert.That(GuardPowerMath.ValueAt(20f, 50f, 1f, start, now),
                Is.EqualTo(20f + (float) (now - start).TotalSeconds).Within(0.0001f));
        }

        Assert.That(GuardPowerMath.ValueAt(20f, 50f, 1f, start, end), Is.EqualTo(32f));
        Assert.That(GuardPowerMath.ValueAt(20f, 50f, -0.5f, start, end), Is.EqualTo(14f));
    }

    [TestCase(45f, 90f, 0f, 0f)]
    [TestCase(40f, 90f, 20f, 45f)]
    [TestCase(90f, 40f, 45f, 20f)]
    [TestCase(0f, 50f, 0f, 50f)]
    public void GuardPowerCapacityChangePreservesFraction(float oldCapacity, float newCapacity,
        float current, float expected)
    {
        Assert.That(GuardPowerMath.WithCapacity(current, oldCapacity, newCapacity), Is.EqualTo(expected));
    }

    [Test]
    public void GuardPowerCheckpointClampsAndDoesNotRewind()
    {
        var start = TimeSpan.FromSeconds(10);
        Assert.That(GuardPowerMath.ValueAt(49f, 50f, 1f, start, start + TimeSpan.FromSeconds(3)), Is.EqualTo(50f));
        Assert.That(GuardPowerMath.ValueAt(1f, 50f, -0.5f, start, start + TimeSpan.FromSeconds(3)), Is.Zero);
        Assert.That(GuardPowerMath.ValueAt(20f, 50f, 1f, start, start - TimeSpan.FromSeconds(1)), Is.EqualTo(20f));
    }

    [TestCase(true, false, 0f)]
    [TestCase(false, false, -0.5f)]
    [TestCase(true, true, 0f)]
    [TestCase(false, true, -0.5f)]
    public async Task GuardPowerNaturalDrainOutsideStanceAppliesOnlyToPassiveBlocks(bool active, bool shield, float expected)
    {
        var profile = await GetTestProfile(shield ? "ShieldBlockLight" : LightWeaponProfile);
        var block = shield
            ? new MedievalBlock(profile, active, Shield: EntityUid.Invalid)
            : new MedievalBlock(profile, active, Weapon: EntityUid.Invalid);

        Assert.That(GuardPowerMath.Rate(block, 1f, 0.5f, shieldStance: false), Is.EqualTo(expected));
        Assert.That(GuardPowerMath.Rate(null, 1f, 0.5f, shieldStance: false), Is.EqualTo(1f));
    }

    [Test]
    public async Task GuardPowerCheckpointUsesExistingBlockingStateAndPreservesCapacityFraction()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var entities = server.EntMan;
        EntityUid user = default;
        EntityUid sword = default;
        TimeSpan recoveryStarted = default;

        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (user, sword) = SpawnFighter(server, grid, 1);
            entities.EnsureComponent<PoiseComponent>(user);
            entities.GetComponent<AdvancedLightAttackComponent>(sword).BlockProfile = "WeaponBlockLight";
            // Explicitly exercise the initial HUD path, regardless of spawn-time components.
            entities.RemoveComponent<MedievalBlockStateComponent>(user);
            config.SetCVar(CCVars.GuardPowerEnabled, true);
            Assert.That(blocking.TryGetGuardPower(user, out _, out _), Is.False);
            Assert.That(blocking.TryGetGuardPowerForDisplay(user, out var initial, out var initialCapacity), Is.True);
            Assert.That(initial, Is.EqualTo(40f));
            Assert.That(initialCapacity, Is.EqualTo(initial));
            Assert.That(entities.HasComponent<MedievalBlockStateComponent>(user), Is.False);
            Assert.That(blocking.TryGetGuardPower(user, out _, out _), Is.False,
                "Opening the HUD must not create or initialize a resource checkpoint.");
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out _), Is.True);
            Assert.That(blocking.TryGetGuardPower(user, out var current, out var capacity), Is.True);
            Assert.That(current, Is.EqualTo(40f));
            Assert.That(capacity, Is.EqualTo(40f));

            // Seed a partial balance; hit consumption belongs to the damage integration phase.
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            state.GuardPowerAtCheckpoint = 20f;
            Assert.That(state.GuardPowerRate, Is.Zero);
            server.System<SharedCombatModeSystem>().SetInCombatMode(user, false);
            recoveryStarted = timing.CurTime;
            Assert.That(state.GuardPowerRate, Is.EqualTo(1f));
        });

        await server.WaitRunTicks((int) timing.TickRate);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            Assert.That(state.GuardPowerCheckpointTime, Is.EqualTo(recoveryStarted));
            Assert.That(state.GuardPowerAtCheckpoint, Is.EqualTo(20f));
            Assert.That(blocking.TryGetGuardPower(user, out var current, out _), Is.True);
            Assert.That(blocking.TryGetGuardPowerForDisplay(user, out var displayed, out _), Is.True);
            Assert.That(displayed, Is.EqualTo(current));
            Assert.That(state.GuardPowerCheckpointTime, Is.EqualTo(recoveryStarted));
            Assert.That(current, Is.EqualTo(20f + (float) (timing.CurTime - recoveryStarted).TotalSeconds).Within(0.001f));
            entities.GetComponent<AdvancedLightAttackComponent>(sword).BlockProfile = "WeaponBlockHeavy";
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(blocking.TryGetGuardPower(user, out var current, out var capacity), Is.True);
            Assert.That(capacity, Is.EqualTo(60f));
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            var beforeSwap = (float) (state.GuardPowerCheckpointTime - recoveryStarted).TotalSeconds;
            var afterSwap = (float) (timing.CurTime - state.GuardPowerCheckpointTime).TotalSeconds;
            Assert.That(current, Is.EqualTo((20f + beforeSwap) * 1.5f + afterSwap).Within(0.001f));
            config.SetCVar(CCVars.GuardPowerEnabled, false);
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(blocking.TryGetGuardPower(user, out _, out _), Is.False);
            Assert.That(blocking.TryGetGuardPowerForDisplay(user, out _, out _), Is.False);
            Assert.That(entities.GetComponent<MedievalBlockStateComponent>(user).GuardPowerCapacity, Is.Zero);
        });
    }

    [TestCase(999, 1200, 2, false)] // before the press: no passive grace
    [TestCase(1000, 1200, 1, false)] // same tick, press processed after contact
    [TestCase(1000, 1200, 2, true)]
    [TestCase(1050, 1099, 2, false)] // press not received before deadline
    [TestCase(1050, 1100, 2, true)]
    [TestCase(1250, 1350, 3, true)] // release not yet received
    [TestCase(1250, 1400, 3, false)] // original release ends coverage
    public void PassiveOnlyPressUsesOriginalInputAndReceiptDeadline(int impactMs, int deadlineMs,
        int inputOrder, bool expected)
    {
        var start = TimeSpan.FromMilliseconds(1000);
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid, start, start, false,
            TimeSpan.FromMilliseconds(1100), 2,
            ReleaseTime: TimeSpan.FromMilliseconds(1200), ReleaseReceivedAt: TimeSpan.FromMilliseconds(1400),
            ReleaseOrder: 3, PassiveOnly: true);
        var impact = TimeSpan.FromMilliseconds(impactMs);
        var deadline = TimeSpan.FromMilliseconds(deadlineMs);
        Assert.That(attempt.IsPassiveAt(impact, deadline, inputOrder), Is.EqualTo(expected));
        Assert.That(attempt.IsActiveAt(impact, deadline, inputOrder, TimeSpan.FromMilliseconds(66), true), Is.False);
    }

    [Test]
    public void RepressDuringActiveWindowDoesNotStartPassiveProtectionEarly()
    {
        var input = TimeSpan.FromMilliseconds(1200);
        var starts = TimeSpan.FromMilliseconds(1600);
        var deadline = TimeSpan.FromMilliseconds(1800);
        var attempt = new MedievalBlockInputAttempt(3, EntityUid.Invalid, starts, starts, false, input, 3,
            InputTime: input, PassiveOnly: true);
        Assert.That(attempt.IsPassiveAt(starts - TimeSpan.FromTicks(1), deadline, 3), Is.False);
        Assert.That(attempt.IsPassiveAt(starts, deadline, 3), Is.True);
        var released = attempt with { ReleaseTime = starts - TimeSpan.FromMilliseconds(100),
            ReleaseReceivedAt = starts, ReleaseOrder = 4 };
        Assert.That(released.IsPassiveAt(starts, deadline, 4), Is.False);
    }

    [Test]
    public async Task GuardPowerHeldBlockKeepsFullWindowAndTransitionsIntoPassive()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var entities = server.EntMan;
        EntityUid user = default;
        EntityUid sword = default;
        MedievalBlockActivation activation = default;
        MedievalBlock active = default;
        TimeSpan reuse = default;
        int ticks = 0;
        await server.WaitAssertion(() =>
        {
            config.SetCVar(CCVars.GuardPowerEnabled, true);
            (user, sword) = SpawnFighter(server, CreateGrid(server), 1);
            entities.EnsureComponent<PoiseComponent>(user);
            entities.GetComponent<AdvancedLightAttackComponent>(sword).BlockProfile = "WeaponBlockLight";
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var started, inputId: 1), Is.True);
            activation = started!.Value;
            active = blocking.GetGuard(user, timing.CurTime)!.Value;
            Assert.That(active.Active, Is.True);
            Assert.That(blocking.CanStartMeleeAttack(user), Is.False);
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            reuse = state.NextActiveBlockTime;
            blocking.LingerAfterActiveHit(user, active, activation.Start, activation.Start + TimeSpan.FromMilliseconds(50));
            Assert.That(state.ActiveUntil, Is.EqualTo(activation.End));
            Assert.That(state.NextActiveBlockTime, Is.EqualTo(reuse));
            ticks = (int)Math.Ceiling((activation.End - timing.CurTime) / timing.TickPeriod) + 1;
        });
        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            var now = timing.CurTime;
            var guard = blocking.GetGuard(user, now)!.Value;
            Assert.That(guard.Active, Is.False);
            Assert.That(guard.HeldInput, Is.True);
            var visual = blocking.GetVisualGuard(user, now);
            Assert.That(visual?.HeldItem, Is.EqualTo(sword));
            Assert.That(visual?.Width, Is.GreaterThan(0));
            Assert.That(visual?.Activation, Is.Null, "Held passive artwork must not show an active window.");
            Assert.That(state.GuardPowerRate, Is.EqualTo(-2f));
            Assert.That(state.AwaitingBlockOutcome, Is.False);
            Assert.That(blocking.IsOffBalanceAt(user, now), Is.False);
            Assert.That(blocking.CanStartMeleeAttack(user), Is.False);
            var contact = new MedievalBlockContact(sword, active, guard, null, true,
                CapturedHeldItem: sword, HeldPotential: guard, AllowsPassive: true);
            var order = blocking.BlockInputOrder;
            var confirmed = blocking.ResolveMeleeBlockAtImpact(user, contact, now, now, order, out var activeStart);
            Assert.That(confirmed?.HeldInput, Is.True);
            Assert.That(activeStart, Is.Null);
            blocking.ReleaseItem(user, sword);
            Assert.That(blocking.GetGuard(user, now), Is.Null);
            Assert.That(blocking.GetVisualGuard(user, now), Is.Null);
            Assert.That(blocking.CanStartMeleeAttack(user), Is.True);
            Assert.That(state.GuardPowerRate, Is.EqualTo(1f));
            Assert.That(blocking.WouldConfirmMeleeBlock(user, contact, now, now, order), Is.True,
                "An interruption after same-tick contact cannot erase its coverage.");
            Assert.That(blocking.WouldConfirmMeleeBlock(user, contact, now, now, blocking.BlockInputOrder), Is.False);
        });
    }

    [Test]
    public async Task GuardPowerCooldownPressStaysPassiveUntilANewPress()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var entities = server.EntMan;
        EntityUid user = default;
        EntityUid sword = default;
        int ticks = 0;
        TimeSpan reuse = default;
        await server.WaitAssertion(() =>
        {
            config.SetCVar(CCVars.GuardPowerEnabled, true);
            (user, sword) = SpawnFighter(server, CreateGrid(server), 1);
            entities.EnsureComponent<PoiseComponent>(user);
            // Direct activation without a held key models a tap released during the window.
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var started), Is.True);
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            reuse = state.NextActiveBlockTime;
            ticks = (int)Math.Ceiling((started!.Value.End - timing.CurTime) / timing.TickPeriod) + 1;
        });
        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            Assert.That(blocking.GetGuard(user, timing.CurTime), Is.Null);
            Assert.That(blocking.IsOffBalanceAt(user, timing.CurTime), Is.False);
            Assert.That(timing.CurTime, Is.LessThan(reuse));
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var started, inputId: 1), Is.True);
            Assert.That(started, Is.Null);
            var guard = blocking.GetGuard(user, timing.CurTime)!.Value;
            Assert.That(guard.HeldInput, Is.True);
            Assert.That(guard.Active, Is.False);
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime)?.HeldItem, Is.EqualTo(sword),
                "A passive-only cooldown press needs a guard cue even without a timed activation.");
            var contact = new MedievalBlockContact(sword, guard with { Active = true, HeldInput = false },
                guard, null, true, CapturedHeldItem: sword, HeldPotential: guard, AllowsPassive: true);
            Assert.That(blocking.WouldConfirmMeleeBlock(user, contact, timing.CurTime, timing.CurTime,
                blocking.BlockInputOrder), Is.True);
            Assert.That(entities.GetComponent<MedievalBlockStateComponent>(user).NextActiveBlockTime, Is.EqualTo(reuse));
            ticks = (int)Math.Ceiling((reuse - timing.CurTime) / timing.TickPeriod) + 1;
        });
        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            Assert.That(blocking.GetGuard(user, timing.CurTime)?.Active, Is.False);
            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var started, inputId: 3), Is.True);
            Assert.That(started, Is.Not.Null);
            Assert.That(blocking.GetGuard(user, timing.CurTime)?.Active, Is.True);
        });
    }

    [Test]
    public async Task HeldShieldDrainsAndHalvesMovementPenaltyOnlyOutsideStance()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var entities = server.EntMan;
        EntityUid user = default;
        EntityUid shield = default;
        int ticks = 0;
        await server.WaitAssertion(() =>
        {
            server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.GuardPowerEnabled, true);
            var grid = CreateGrid(server);
            (user, _) = SpawnFighter(server, grid, 1);
            entities.EnsureComponent<PoiseComponent>(user);
            shield = entities.SpawnEntity("MedievalBucklerWooden", new EntityCoordinates(grid, 1, 1));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, shield, animate: false), Is.True);
            Assert.That(blocking.TryStartPlayerBlock(user, shield, timing.CurTime, out var started, inputId: 1), Is.True);
            var guard = blocking.GetGuard(user, timing.CurTime)!.Value;
            Assert.That(guard.Active, Is.True);
            Assert.That(entities.GetComponent<MedievalBlockStateComponent>(user).GuardPowerRate, Is.Zero);
            Assert.That(blocking.GetMovementMultiplier(user, timing.CurTime), Is.EqualTo(0.9f).Within(0.001f));
            Assert.That(blocking.GetTurningMultiplier(user, timing.CurTime), Is.EqualTo(guard.Profile.TurningMultiplier));
            ticks = (int)Math.Ceiling((started!.Value.End - timing.CurTime) / timing.TickPeriod) + 2;
        });
        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(user);
            var now = timing.CurTime;
            Assert.That(blocking.GetGuard(user, now)?.HeldInput, Is.True);
            Assert.That(state.GuardPowerRate, Is.EqualTo(-0.5f));
            Assert.That(blocking.GetMovementMultiplier(user, now), Is.EqualTo(0.9f).Within(0.001f));
            Assert.That(blocking.SetStance(user, shield, true), Is.True);
            Assert.That(state.GuardPowerRate, Is.Zero);
            Assert.That(blocking.GetMovementMultiplier(user, now), Is.EqualTo(0.8f).Within(0.001f));
            Assert.That(blocking.SetStance(user, shield, false), Is.True);
            Assert.That(state.GuardPowerRate, Is.EqualTo(-0.5f));
            blocking.ReleaseItem(user, shield);
            Assert.That(blocking.GetGuard(user, now), Is.Null);
            Assert.That(state.GuardPowerRate, Is.EqualTo(1f));
            Assert.That(now, Is.LessThan(state.NextActiveBlockTime));
            Assert.That(blocking.TryStartPlayerBlock(user, shield, now, out _, inputId: 3), Is.False);
            Assert.That(blocking.GetGuard(user, now), Is.Null);
        });
    }

    [Test]
    public async Task GuardPowerShieldStancePermitsAttacksAndModeSwitchClearsGuard()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var entities = server.EntMan;
        await server.WaitAssertion(() =>
        {
            config.SetCVar(CCVars.GuardPowerEnabled, true);
            var grid = CreateGrid(server);
            (var user, _) = SpawnFighter(server, grid, 1);
            entities.EnsureComponent<PoiseComponent>(user);
            var shield = entities.SpawnEntity("MedievalBucklerWooden", new EntityCoordinates(grid, 1, 1));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, shield, animate: false), Is.True);
            Assert.That(blocking.SetStance(user, shield, true), Is.True);
            Assert.That(blocking.GetGuard(user, timing.CurTime)?.Active, Is.False);
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime)?.StanceShield, Is.EqualTo(shield));
            Assert.That(blocking.CanStartMeleeAttack(user), Is.True);
            Assert.That(blocking.TryStartPlayerBlock(user, shield, timing.CurTime, out var started, inputId: 1), Is.True);
            Assert.That(started, Is.Not.Null);
            Assert.That(blocking.CanStartMeleeAttack(user), Is.True);
            blocking.EndBlockForCounterattack(user);
            Assert.That(blocking.GetGuard(user, timing.CurTime)?.Active, Is.True);
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime)?.Activation, Is.EqualTo(started));
            config.SetCVar(CCVars.GuardPowerEnabled, false);
            Assert.That(blocking.GetGuard(user, timing.CurTime), Is.Null);
            Assert.That(blocking.HasStance(user), Is.False);
            Assert.That(blocking.GetVisualGuard(user, timing.CurTime), Is.Null);
            Assert.That(entities.GetComponent<MedievalBlockStateComponent>(user).BlockInputHeld, Is.False);
        });
    }

    [Test]
    public void BlockInputReleaseDoesNotShortenTheCommittedActiveWindow()
    {
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.6), false,
            TimeSpan.FromSeconds(1.01), 1,
            TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(1.25), 2);

        Assert.That(attempt.IsActiveAt(TimeSpan.FromSeconds(1.4), TimeSpan.FromSeconds(1.5), 1,
            TimeSpan.Zero, allowGrace: false), Is.True,
            "Releasing block must not cancel the already-committed active window.");
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromSeconds(1.7), TimeSpan.FromSeconds(1.5), 1), Is.False,
            "A release before the passive interval begins must prevent passive blocking.");
    }

    [Test]
    public void PassiveBlockUsesTheOriginalReleaseTimeAndConfirmationDeadline()
    {
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.6), false,
            TimeSpan.FromSeconds(1.01), 1,
            TimeSpan.FromSeconds(1.8), TimeSpan.FromSeconds(1.9), 3);

        Assert.That(attempt.IsPassiveAt(TimeSpan.FromSeconds(1.7), TimeSpan.FromSeconds(2), 2), Is.True,
            "The player was still holding block at impact.");
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromSeconds(1.85), TimeSpan.FromSeconds(2), 2), Is.False,
            "The original release timestamp ends passive coverage.");
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromSeconds(1.7), TimeSpan.FromSeconds(1.8), 2), Is.True,
            "A release received after the confirmation deadline cannot change this hit.");
    }

    [Test]
    public void SameTickReleaseOrderingDeterminesWhetherPassiveBlockCoveredImpact()
    {
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid,
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.6), false,
            TimeSpan.FromSeconds(1.01), 1,
            TimeSpan.FromSeconds(1.7), TimeSpan.FromSeconds(1.8), 3);

        Assert.That(attempt.IsPassiveAt(TimeSpan.FromSeconds(1.7), TimeSpan.FromSeconds(2), 2), Is.True,
            "A release processed after contact in the same tick must not erase the earlier guard.");
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromSeconds(1.7), TimeSpan.FromSeconds(2), 3), Is.False,
            "A release processed before contact in the same tick must end passive blocking.");
    }

    [TestCase(933, 1100, 1, true, false)] // outside grace
    [TestCase(934, 1100, 1, true, true)] // exact grace boundary
    [TestCase(999, 1100, 1, false, false)] // grace disabled
    [TestCase(1000, 1100, 0, false, false)] // input later in same tick
    [TestCase(1000, 1100, 0, true, true)] // same tick through grace
    [TestCase(1000, 1100, 1, false, true)] // input already processed
    [TestCase(1599, 1700, 1, false, true)] // final active instant
    [TestCase(1600, 1700, 1, true, false)] // exclusive end, no grace fallback
    [TestCase(1000, 1009, 1, true, false)] // receipt after deadline
    [TestCase(1000, 1010, 1, true, true)] // receipt exactly at deadline
    public void HistoricalBlockCoveragePreservesTimingBoundaries(int impactMs, int deadlineMs,
        int impactOrder, bool allowGrace, bool expected)
    {
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid,
            TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(1600), false,
            TimeSpan.FromMilliseconds(1010), 1);

        Assert.That(attempt.IsActiveAt(TimeSpan.FromMilliseconds(impactMs),
            TimeSpan.FromMilliseconds(deadlineMs), impactOrder, TimeSpan.FromMilliseconds(66), allowGrace),
            Is.EqualTo(expected));
    }

    [Test]
    public void EmptyBlockWindowCannotProvideActiveOrPassiveCoverage()
    {
        var start = TimeSpan.FromSeconds(1);
        var deadline = TimeSpan.FromSeconds(2);
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid, start, start, false, start, 1);

        Assert.That(attempt.IsActiveAt(start, deadline, 1, TimeSpan.FromMilliseconds(66), true), Is.False);
        Assert.That(attempt.IsPassiveAt(start, deadline, 1), Is.False);
        Assert.That(attempt.LingerAfterHit(start, TimeSpan.FromMilliseconds(100)), Is.EqualTo(attempt));
    }

    [Test]
    public void BlockLingerUsesImpactAndNotConfirmationTime()
    {
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid,
            TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(1600), false,
            TimeSpan.FromMilliseconds(1010), 1);
        var duration = TimeSpan.FromMilliseconds(100);
        var early = attempt.LingerAfterHit(TimeSpan.FromMilliseconds(1200), duration);
        Assert.That(early.EffectiveEnd, Is.EqualTo(TimeSpan.FromMilliseconds(1300)));
        Assert.That(early.IsActiveAt(TimeSpan.FromMilliseconds(1450), TimeSpan.FromMilliseconds(1550), 1,
            TimeSpan.Zero, false), Is.False, "Captured coverage cannot survive a shortened historical window.");
        var late = attempt.LingerAfterHit(TimeSpan.FromMilliseconds(1580), duration);
        Assert.That(late.EffectiveEnd, Is.EqualTo(TimeSpan.FromMilliseconds(1680)));
        Assert.That(late.IsActiveAt(TimeSpan.FromMilliseconds(1650), TimeSpan.FromMilliseconds(1750), 1,
            TimeSpan.Zero, false), Is.True);
        Assert.That(late.LingerAfterHit(TimeSpan.FromMilliseconds(1660), duration), Is.EqualTo(late),
            "Legacy block linger does not refresh on subsequent hits.");
        Assert.That(late.LingerAfterHit(TimeSpan.FromMilliseconds(1200), duration).EffectiveEnd,
            Is.EqualTo(early.EffectiveEnd), "An earlier delayed melee impact owns linger over a later direct hit.");
    }

    [Test]
    public void BlockInterruptionCapsLingerAndPreservesSameTickContactOrder()
    {
        var start = TimeSpan.FromMilliseconds(1000);
        var interruption = TimeSpan.FromMilliseconds(1550);
        var deadline = TimeSpan.FromMilliseconds(1650);
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid, start,
            TimeSpan.FromMilliseconds(1600), false, start, 1).Interrupt(interruption, 3);
        Assert.That(attempt.IsActiveAt(interruption, deadline, 2, TimeSpan.Zero, false), Is.True);
        Assert.That(attempt.IsActiveAt(interruption, deadline, 3, TimeSpan.Zero, false), Is.False);
        var linger = attempt.LingerAfterHit(TimeSpan.FromMilliseconds(1530), TimeSpan.FromMilliseconds(100));
        Assert.That(linger.EffectiveEnd, Is.EqualTo(interruption));
        Assert.That(linger.IsActiveAt(TimeSpan.FromMilliseconds(1560), deadline, 3, TimeSpan.Zero, false), Is.False);
        Assert.That(linger.IsPassiveAt(TimeSpan.FromMilliseconds(1640), deadline, 3), Is.False);
    }

    [Test]
    public void CorrectedReleaseRetainsTheEarlierKnownInferredEndpoint()
    {
        var attempt = new MedievalBlockInputAttempt(1, EntityUid.Invalid,
            TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(1600), false,
            TimeSpan.FromMilliseconds(1010), 1,
            ReleaseTime: TimeSpan.FromMilliseconds(1700), ReleaseReceivedAt: TimeSpan.FromMilliseconds(1890), ReleaseOrder: 4,
            InferredReleaseTime: TimeSpan.FromMilliseconds(1800), InferredReleaseReceivedAt: TimeSpan.FromMilliseconds(1810),
            InferredReleaseOrder: 3);
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromMilliseconds(1750), TimeSpan.FromMilliseconds(1850), 2), Is.True);
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromMilliseconds(1750), TimeSpan.FromMilliseconds(1900), 2), Is.False);
        Assert.That(attempt.IsPassiveAt(TimeSpan.FromMilliseconds(1820), TimeSpan.FromMilliseconds(1850), 3), Is.False,
            "The original inferred endpoint remains valid even if the correction arrived after this deadline.");
    }

    [Test]
    public async Task LateBlockLingerUpdatesLiveAndHistoricalCoverageTogether()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var entities = server.EntMan;
        EntityUid defender = default;
        MedievalBlockActivation activation = default;
        MedievalBlock block = default;
        MedievalBlockContact contact = default;
        TimeSpan impact = default;
        TimeSpan originalReuse = default;
        long inputOrder = 0;
        int ticks = 0;

        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (defender, var sword) = SpawnFighter(server, grid, 1);
            Assert.That(blocking.TryStartPlayerBlock(defender, sword, timing.CurTime, out var started), Is.True);
            activation = started!.Value;
            block = blocking.GetGuard(defender, timing.CurTime)!.Value;
            contact = new MedievalBlockContact(sword, block, block, activation.Start, true,
                CapturedActiveItem: sword);
            impact = activation.End - TimeSpan.FromMilliseconds(10);
            originalReuse = entities.GetComponent<MedievalBlockStateComponent>(defender).NextActiveBlockTime;
            inputOrder = blocking.BlockInputOrder;
            Assert.That(blocking.TrackPendingBlockContact(defender, activation.Start), Is.True);
            ticks = (int)Math.Ceiling((activation.End - timing.CurTime) / timing.TickPeriod) + 1;
        });

        await server.WaitRunTicks(ticks);
        await server.WaitAssertion(() =>
        {
            var state = entities.GetComponent<MedievalBlockStateComponent>(defender);
            Assert.That(state.AwaitingBlockOutcome, Is.True);
            var expectedEnd = impact + TimeSpan.FromMilliseconds(100);
            blocking.LingerAfterActiveHit(defender, block, activation.Start, impact);
            blocking.FinishPendingBlockContact(defender, activation.Start);
            Assert.That(state.ActiveUntil, Is.EqualTo(expectedEnd));
            Assert.That(state.NextActiveBlockTime, Is.EqualTo(originalReuse + expectedEnd - activation.End));
            Assert.That(state.InterceptedAttack, Is.True);
            Assert.That(state.AwaitingBlockOutcome, Is.False);
            Assert.That(blocking.GetOffBalancePresentationInterval(state).End, Is.EqualTo(TimeSpan.Zero));
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, expectedEnd - TimeSpan.FromTicks(1),
                expectedEnd, inputOrder), Is.True);
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, expectedEnd, expectedEnd, inputOrder), Is.False);
            Assert.That(blocking.GetGuard(defender, timing.CurTime) != null,
                Is.EqualTo(timing.CurTime < expectedEnd));
        });
    }

    [Test]
    public async Task ShortenedBlockCannotBeRestoredByCapturedContact()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (var defender, var sword) = SpawnFighter(server, grid, 1);
            Assert.That(blocking.TryStartPlayerBlock(defender, sword, timing.CurTime, out var started), Is.True);
            var activation = started!.Value;
            var block = blocking.GetGuard(defender, timing.CurTime)!.Value;
            var contact = new MedievalBlockContact(sword, block, block, activation.Start, true,
                CapturedActiveItem: sword);
            var impact = activation.Start + TimeSpan.FromMilliseconds(200);
            var laterImpact = impact + TimeSpan.FromMilliseconds(100);
            var deadline = laterImpact + TimeSpan.FromMilliseconds(100);
            var order = blocking.BlockInputOrder;
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, laterImpact, deadline, order), Is.True);
            blocking.LingerAfterActiveHit(defender, block, activation.Start, impact);
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, laterImpact, deadline, order), Is.False);
            Assert.That(server.EntMan.GetComponent<MedievalBlockStateComponent>(defender).ActiveUntil,
                Is.EqualTo(laterImpact));
        });
    }

    [Test]
    public async Task ShieldStanceConfirmationUsesInputTimeAndReceiptDeadline()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (var defender, _) = SpawnFighter(server, grid, 1);
            var shield = server.EntMan.SpawnEntity("MedievalBucklerWooden", new EntityCoordinates(grid, 1, 1));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(defender, shield, animate: false), Is.True);
            var now = timing.CurTime;
            var order = blocking.BlockInputOrder;
            var impact = now - TimeSpan.FromMilliseconds(40);
            Assert.That(blocking.SetStance(defender, shield, true, now - TimeSpan.FromMilliseconds(60)), Is.True);
            var block = blocking.GetGuard(defender, now)!.Value;
            var contact = new MedievalBlockContact(null, null, null, null, false, false,
                StanceCandidates: [block]);
            Assert.That(blocking.SetStance(defender, shield, false, now - TimeSpan.FromMilliseconds(20)), Is.True);
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, impact, now, order), Is.True);
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, impact, now - TimeSpan.FromTicks(1), order), Is.False);
            Assert.That(blocking.WouldConfirmMeleeBlock(defender, contact, now - TimeSpan.FromMilliseconds(10), now, order), Is.False);
        });
    }

    [Test]
    public async Task PendingHitsResolveInImpactOrderWithoutDelayingUnrelatedHits()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var confirmation = server.System<MeleeHitConfirmationSystem>();
        var parry = server.System<MeleeParrySystem>();
        var callbacks = new List<int>();
        await server.WaitAssertion(() =>
        {
            server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.ParryConfirmationBuffer, 0.1f);
            var grid = CreateGrid(server);
            (var attacker, var weapon) = SpawnFighter(server, grid, 1);
            (var defender, var sword) = SpawnFighter(server, grid, 2);
            (var unrelated, _) = SpawnFighter(server, grid, 3);
            server.EntMan.GetComponent<MeleeWeaponComponent>(weapon).ParryAble = false;
            var profile = server.ResolveDependency<IPrototypeManager>().Index(LightWeaponProfile);
            var possible = new MedievalBlock(profile, true, Weapon: sword);
            Schedule(defender, new MedievalBlockContact(sword, possible, null, null, true), 1);
            Schedule(defender, new MedievalBlockContact(sword, possible, null, null, true), 2);
            Schedule(defender, default, 3);
            Schedule(unrelated, default, 4);
            Assert.That(callbacks, Is.EqualTo(new[] { 4 }));

            void Schedule(EntityUid target, MedievalBlockContact contact, int index)
            {
                var contacts = new MedievalMeleeRaycastContacts();
                contacts.Targets.Add(target);
                contacts.Blocks.Add(target, contact);
                Assert.That(confirmation.TrySchedule(attacker, weapon, [target], contacts,
                    (_, _) => callbacks.Add(index)), Is.True);
            }
        });
        await server.WaitRunTicks((int)Math.Ceiling(parry.ConfirmationBuffer / timing.TickPeriod) + 1);
        await server.WaitAssertion(() => Assert.That(callbacks, Is.EqualTo(new[] { 4, 1, 2, 3 })));
    }

    [Test]
    public async Task GuardSpeedDelaysAndRampsInBothDirections()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid user = default;
        float normal = 0;
        float slowed = 0;

        void CheckRamp(float from, float to)
        {
            var movement = server.EntMan.GetComponent<MovementSpeedModifierComponent>(user);
            var now = timing.CurTime;
            Assert.That(movement.GetMovementSpeeds(now).X, Is.EqualTo(from).Within(0.0001f));
            Assert.That(movement.GetMovementSpeeds(now + TimeSpan.FromMilliseconds(100)).X, Is.EqualTo(from).Within(0.0001f));
            Assert.That(movement.GetMovementSpeeds(now + TimeSpan.FromMilliseconds(200)).X, Is.EqualTo((from + to) / 2).Within(0.0001f));
            Assert.That(movement.GetMovementSpeeds(now + TimeSpan.FromMilliseconds(300)).X, Is.EqualTo(to).Within(0.0001f));
        }

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.GuardPowerEnabled, true);
            (user, var sword) = SpawnFighter(server, CreateGrid(server), 1);
            var movement = server.EntMan.GetComponent<MovementSpeedModifierComponent>(user);
            normal = movement.CurrentWalkSpeed;
            Assert.That(server.System<MedievalBlockingSystem>().TryStartPlayerBlock(user, sword, timing.CurTime, out _), Is.True);
            slowed = movement.CurrentWalkSpeed;
            Assert.That(slowed, Is.LessThan(normal));
            CheckRamp(normal, slowed);
        });

        await server.WaitRunTicks((int)Math.Ceiling(0.35 * timing.TickRate));
        await server.WaitAssertion(() =>
        {
            server.System<SharedCombatModeSystem>().SetInCombatMode(user, false);
            CheckRamp(slowed, normal);
        });
    }

    [Test]
    public async Task HastyBlockRefreshesMovementWhenItsGuardActivates()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var entities = server.EntMan;
        var blocking = server.System<MedievalBlockingSystem>();
        EntityUid user = default;
        float speedBefore = 0;
        TimeSpan activeAt = default;

        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (user, var sword) = SpawnFighter(server, grid, 1);
            var melee = entities.GetComponent<MeleeWeaponComponent>(sword);
            var attack = new LightAttackEvent(null, entities.GetNetEntity(sword),
                entities.GetNetCoordinates(new EntityCoordinates(grid, 2, 1)));
            Assert.That(server.System<AdvancedAttackSystem>().TryBegin(user, sword, melee, attack), Is.True);
            server.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(user);
            var movement = entities.GetComponent<MovementSpeedModifierComponent>(user);
            speedBefore = movement.WalkSpeedModifier;

            Assert.That(blocking.TryStartPlayerBlock(user, sword, timing.CurTime, out var activation), Is.True);
            Assert.That(activation!.Value.Hasty, Is.True);
            Assert.That(movement.WalkSpeedModifier, Is.EqualTo(speedBefore), "The guard is still preparing.");
            activeAt = activation.Value.Start;
        });

        var preparation = AdvancedAttackSystem.TickDuration(AdvancedAttackSystem.InputDelay, timing.TickRate, timing.TickPeriod);
        await server.WaitRunTicks((int)Math.Round(preparation / timing.TickPeriod) + 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(timing.CurTime, Is.GreaterThanOrEqualTo(activeAt));
            var guard = blocking.GetGuard(user, timing.CurTime);
            Assert.That(guard?.Hasty, Is.True);
            Assert.That(entities.GetComponent<MovementSpeedModifierComponent>(user).WalkSpeedModifier,
                Is.EqualTo(speedBefore * guard!.Value.Profile.MovementMultiplier).Within(0.001f));
        });
    }

    [Test]
    public async Task FirstImpactPastFailedBlockGetsOffBalancePoiseMultiplier()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var blocking = server.System<MedievalBlockingSystem>();
        var entities = server.EntMan;
        EntityUid defender = default;
        EntityUid attacker = default;
        EntityUid weapon = default;
        TimeSpan end = default;
        var ticksToExpiry = 0;

        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (defender, var guardWeapon) = SpawnFighter(server, grid, 1);
            (attacker, weapon) = SpawnFighter(server, grid, 2);
            Assert.That(blocking.TryStartPlayerBlock(defender, guardWeapon, timing.CurTime, out var activation), Is.True);
            end = activation!.Value.End;
            ticksToExpiry = (int)Math.Ceiling((end - timing.CurTime) / timing.TickPeriod);

            var melee = entities.GetComponent<MeleeWeaponComponent>(weapon);
            melee.Blockable = false;
            melee.ParryAble = false;
        });

        await server.WaitRunTicks(ticksToExpiry);
        await server.WaitAssertion(() =>
        {
            Assert.That(timing.CurTime, Is.GreaterThanOrEqualTo(end));
            Assert.That(entities.GetComponent<MedievalBlockStateComponent>(defender).ActiveItem, Is.Not.Null,
                "The guard system has yet to process expiry this tick.");
            Assert.That(blocking.IsOffBalanceAt(defender, end - TimeSpan.FromTicks(1)), Is.False);
            Assert.That(blocking.IsOffBalanceAt(defender, timing.CurTime), Is.True);

            var confirmation = server.System<MeleeHitConfirmationSystem>();
            float? multiplier = null;
            Assert.That(confirmation.TrySchedule(attacker, weapon, [defender], null,
                (_, _) => multiplier = blocking.GetOffBalancePoiseMultiplier(defender, attacker)), Is.True);
            var expected = server.ResolveDependency<IConfigurationManager>().GetCVar(CCVars.OffBalancePoiseMultiplier);
            Assert.That(multiplier, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task ConfirmedChargedFeintKeepsTheStaminaBonusAfterTheWeaponResets()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var entities = server.EntMan;
        var attacks = server.System<AdvancedAttackSystem>();
        EntityUid attacker = default;
        EntityUid defender = default;
        EntityUid sword = default;
        var untilMinimum = 0;
        var untilPause = 0;
        var untilStrike = 0;
        const float BaseStaminaDamage = 10f;
        var expectedStaminaDamage = 0f;

        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (attacker, sword) = SpawnFighter(server, grid, 1);
            (defender, _) = SpawnFighter(server, grid, 2);
            entities.RemoveComponent<PoiseComponent>(defender);
            entities.GetComponent<StaminaDamageOnHitComponent>(sword).Damage = BaseStaminaDamage;
            var attack = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            attack.ChargeStaminaCost = 0f;
            var aim = entities.GetNetCoordinates(new EntityCoordinates(grid, 3, 1));
            var melee = entities.GetComponent<MeleeWeaponComponent>(sword);
            Assert.That(attacks.TryBeginCharged(attacker, sword, melee, aim), Is.True);
            untilMinimum = TicksUntil(attack.MinimumChargeEnd);
        });

        await server.WaitRunTicks(untilMinimum + 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(FeintInput(false), Is.True);
            attacks.ReleasePrimary(sword);
            var attack = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            untilPause = TicksUntil(attack.FeintPauseAt!.Value);
        });

        await server.WaitRunTicks(untilPause + 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(FeintInput(true), Is.True);
            var attack = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            var charge = entities.GetComponent<ChargedAttackComponent>(sword);
            var (damageFraction, _) = attacks.GetChargeFractions(attack, attack.ChargeEnds, attack.MinimumChargeEnd,
                attack.MaximumChargeEnd, retainFullDamageBonus: true);
            expectedStaminaDamage = BaseStaminaDamage * attacks.GetChargeDamageMultiplier(attack, charge, damageFraction);
            Assert.That(expectedStaminaDamage, Is.GreaterThan(BaseStaminaDamage));
            untilStrike = TicksUntil(attack.Strikes);
        });

        await server.WaitRunTicks(untilStrike + 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<AdvancedLightAttackComponent>(sword).Phase,
                Is.EqualTo(AdvancedLightAttackPhase.Recovery));
            Assert.That(entities.GetComponent<ChargedAttackComponent>(sword).Modifier, Is.Zero);
            Assert.That(entities.GetComponent<StaminaComponent>(defender).StaminaDamage, Is.Zero,
                "The hit should still be waiting for defender input.");
        });

        await server.WaitRunTicks(5);
        await server.WaitAssertion(() => Assert.That(entities.GetComponent<StaminaComponent>(defender).StaminaDamage,
            Is.EqualTo(expectedStaminaDamage).Within(0.001f)));

        bool FeintInput(bool recommit)
        {
            var attack = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            return attacks.TryFeintInput(attacker, new AdvancedFeintInputEvent(entities.GetNetEntity(sword),
                attack.AttackId, recommit));
        }

        int TicksUntil(TimeSpan deadline) => (int)Math.Round((deadline - timing.CurTime) / timing.TickPeriod);
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public async Task ParryReplacesTheQueuedStrikeWithAnUnparryableCounter(bool enabled, bool heavy)
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var entities = server.EntMan;
        var parry = server.System<MeleeParrySystem>();
        var attacks = server.System<AdvancedAttackSystem>();
        var confirmation = server.System<MeleeHitConfirmationSystem>();
        EntityUid defender = default;
        EntityUid attacker = default;
        EntityUid sword = default;
        EntityUid attackingSword = default;
        EntityUid grid = default;
        TimeSpan originalStrike = default;
        TimeSpan counterStrike = default;
        TimeSpan confirmationAt = default;

        await server.WaitAssertion(() =>
        {
            var config = server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.ParryCounterattacksEnabled, enabled);
            config.SetCVar(CCVars.ParryConfirmationBuffer, 0.1f);
            grid = CreateGrid(server);
            (defender, sword) = SpawnFighter(server, grid, 1);
            (attacker, attackingSword) = SpawnFighter(server, grid, 2);
            foreach (var user in new[] { defender, attacker })
            {
                entities.EnsureComponent<MeleeParryAbleComponent>(user);
                entities.EnsureComponent<MeleeParryStorageComponent>(user);
            }

            entities.EnsureComponent<PoiseComponent>(attacker).UnarmoredHealthDamageReduction = 0f;
            entities.GetComponent<MeleeParryComponent>(sword).ParriedPoiseDamage = 8;
            entities.GetComponent<PoiseDamageComponent>(sword).PoiseDamage = 10;
            entities.GetComponent<PoiseDamageComponent>(sword).HeavyPoiseMultiplier = 4f;
            entities.GetComponent<AdvancedLightAttackComponent>(sword).Windup = enabled ? 0f : 0.4f;
            entities.RemoveComponent<MedievalWeaponSkillCategoryComponent>(sword);
            entities.GetComponent<MeleeWeaponComponent>(sword).Damage = new DamageSpecifier { DamageDict = { ["Slash"] = 20 } };
            entities.EnsureComponent<APDamageOnHitComponent>(sword).Damage = new DamageSpecifier { DamageDict = { ["Piercing"] = 4 } };
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() =>
        {
            var melee = entities.GetComponent<MeleeWeaponComponent>(sword);
            var aim = entities.GetNetCoordinates(new EntityCoordinates(grid, 3, 1));
            var input = new LightAttackEvent(entities.GetNetEntity(attacker), entities.GetNetEntity(sword), aim);
            Assert.That(attacks.TryBegin(defender, sword, melee, input, charged: heavy), Is.True);
            originalStrike = entities.GetComponent<AdvancedLightAttackComponent>(sword).Strikes;
            Assert.That(parry.TryStartParry(defender, sword, 1), Is.True);
            Assert.That(confirmation.TrySchedule(attacker, attackingSword, [defender], null,
                (_, _) => Assert.Fail("The incoming attack should be parried.")), Is.True);
            confirmationAt = timing.CurTime + parry.ConfirmationBuffer;
            if (enabled && !heavy)
                Assert.That(originalStrike, Is.LessThan(confirmationAt));
        });

        await server.WaitRunTicks(TicksUntil(confirmationAt) + 1);
        await server.WaitAssertion(() =>
        {
            var attack = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            Assert.That(AdvancedAttackSystem.IsPending(attack), Is.True);
            Assert.That(attack.ParryCounterattack, Is.EqualTo(enabled));
            Assert.That(entities.GetComponent<MeleeParryStorageComponent>(defender).NextParryTime, Is.GreaterThan(timing.CurTime));
            counterStrike = attack.Strikes;
            if (enabled)
            {
                var duration = AdvancedAttackSystem.TickDuration(heavy ? 0.3f : 0.2f, timing.TickRate, timing.TickPeriod);
                Assert.That(attack.CueStarts, Is.EqualTo(confirmationAt));
                Assert.That(counterStrike, Is.EqualTo(confirmationAt + duration));
                if (heavy)
                {
                    var release = new AdvancedChargedAttackReleaseEvent(entities.GetNetEntity(sword), attack.AttackId,
                        attack.PendingAttack!.Coordinates);
                    Assert.That(attacks.TryReleaseCharge(defender, release), Is.True);
                    Assert.That(attack.Strikes, Is.EqualTo(counterStrike));
                }
            }
            else
                Assert.That(counterStrike, Is.EqualTo(originalStrike));
        });

        await server.WaitRunTicks(TicksUntil(counterStrike) - 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<PoiseComponent>(attacker).PoiseDamage, Is.Zero);
            Assert.That(parry.TryStartParry(attacker, attackingSword, 1), Is.True);
            Assert.That(parry.WouldConfirmMeleeParry(attacker, attackingSword, counterStrike, counterStrike, parry.ParryInputOrder),
                Is.True, "The defender's parry covers the counter's contact time.");
        });

        await server.WaitRunTicks(TicksUntil(counterStrike + parry.ConfirmationBuffer) + 1);
        await server.WaitAssertion(() =>
        {
            var damage = entities.GetComponent<DamageableComponent>(attacker).Damage.DamageDict;
            Assert.That(damage.GetValueOrDefault("Slash").Float(), Is.EqualTo(enabled ? heavy ? 30f : 20f : 0f));
            Assert.That(damage.GetValueOrDefault("Piercing").Float(), Is.EqualTo(enabled ? heavy ? 6f : 4f : 0f));
            Assert.That(entities.GetComponent<PoiseComponent>(attacker).PoiseDamage, Is.EqualTo(enabled ? heavy ? 20 : 10 : 0));
            Assert.That(entities.GetComponent<MeleeParryComponent>(attackingSword).LastParryTime,
                Is.EqualTo(enabled ? TimeSpan.Zero : counterStrike));
        });

        int TicksUntil(TimeSpan deadline) => (int)Math.Round((deadline - timing.CurTime) / timing.TickPeriod);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PlayerParryDuringAnActiveWindupUsesNormalEffects(bool charged)
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var entities = server.EntMan;
        var attacks = server.System<AdvancedAttackSystem>();
        var parry = server.System<MeleeParrySystem>();
        var confirmation = server.System<MeleeHitConfirmationSystem>();
        EntityUid defender = default;
        EntityUid attacker = default;
        EntityUid sword = default;
        EntityUid attackingSword = default;
        TimeSpan cooldown = default;
        TimeSpan impact = default;
        var windupTicks = 0;

        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (defender, sword) = SpawnFighter(server, grid, 1);
            (attacker, attackingSword) = SpawnFighter(server, grid, 2);
            entities.EnsureComponent<MeleeParryAbleComponent>(defender);
            entities.EnsureComponent<MeleeParryStorageComponent>(defender);
            entities.EnsureComponent<PoiseComponent>(attacker);
            entities.GetComponent<MeleeParryComponent>(sword).ParriedPoiseDamage = 8;
            var pending = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            pending.Windup = 0.6f;
            var aim = entities.GetNetCoordinates(new EntityCoordinates(grid, 3, 1));
            var melee = entities.GetComponent<MeleeWeaponComponent>(sword);
            var started = charged
                ? attacks.TryBeginCharged(defender, sword, melee, aim)
                : attacks.TryBegin(defender, sword, melee,
                    new LightAttackEvent(null, entities.GetNetEntity(sword), aim));
            Assert.That(started, Is.True);
            windupTicks = (int)Math.Round((pending.CueStarts - timing.CurTime) / timing.TickPeriod) + 1;
        });

        await server.WaitRunTicks(windupTicks);
        await server.WaitAssertion(() =>
        {
            var pending = entities.GetComponent<AdvancedLightAttackComponent>(sword);
            Assert.That(pending.Phase, Is.EqualTo(AdvancedLightAttackPhase.Windup));
            if (charged)
            {
                Assert.That(pending.SecondaryHeld, Is.True);
                Assert.That(timing.CurTime, Is.LessThan(pending.MinimumChargeEnd));
            }

            Assert.That(parry.TryStartParry(defender, sword, 1), Is.True);
            cooldown = entities.GetComponent<MeleeParryStorageComponent>(defender).NextParryTime;
            impact = timing.CurTime;
            Assert.That(confirmation.TrySchedule(attacker, attackingSword, [defender], null,
                (_, _) => Assert.Fail("A normal parry should still catch the incoming attack.")), Is.True);
        });

        await server.WaitRunTicks((int)Math.Round(parry.ConfirmationBuffer / timing.TickPeriod) + 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<MeleeParryComponent>(sword).LastParryTime, Is.EqualTo(impact));
            Assert.That(entities.GetComponent<MeleeParryStorageComponent>(defender).NextParryTime, Is.EqualTo(cooldown));
            Assert.That(entities.GetComponent<PoiseComponent>(attacker).PoiseDamage, Is.Zero);
            Assert.That(entities.GetComponent<AdvancedLightAttackComponent>(sword).ParryCounterattack, Is.True);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PerfectParryUsesTheDefendersAttackStateAtContact(bool attackingAtImpact)
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var timing = server.ResolveDependency<IGameTiming>();
        var entities = server.EntMan;
        var attacks = server.System<AdvancedAttackSystem>();
        var parry = server.System<MeleeParrySystem>();
        var confirmation = server.System<MeleeHitConfirmationSystem>();
        EntityUid defender = default;
        EntityUid attacker = default;
        EntityUid sword = default;
        EntityUid attackingSword = default;
        EntityUid grid = default;
        TimeSpan cooldown = default;

        await server.WaitAssertion(() =>
        {
            grid = CreateGrid(server);
            (defender, sword) = SpawnFighter(server, grid, 1);
            (attacker, attackingSword) = SpawnFighter(server, grid, 2);
            entities.EnsureComponent<MeleeParryAbleComponent>(defender);
            entities.EnsureComponent<MeleeParryStorageComponent>(defender);
            entities.EnsureComponent<PoiseComponent>(attacker);
            var parryWeapon = entities.GetComponent<MeleeParryComponent>(sword);
            parryWeapon.ParryUseDelay = 0f;
            parryWeapon.ParriedPoiseDamage = 8;
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(parry.TryStartParry(defender, sword, 1), Is.True);
            cooldown = entities.GetComponent<MeleeParryStorageComponent>(defender).NextParryTime;
            if (attackingAtImpact)
                BeginAttack();

            Assert.That(confirmation.TrySchedule(attacker, attackingSword, [defender], null,
                (_, _) => Assert.Fail("Both outcomes should catch the incoming attack.")), Is.True);

            if (attackingAtImpact)
                attacks.Cancel(sword, entities.GetComponent<AdvancedLightAttackComponent>(sword));
            else
                BeginAttack();
        });

        await server.WaitRunTicks((int)Math.Round(parry.ConfirmationBuffer / timing.TickPeriod) + 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<MeleeParryStorageComponent>(defender).NextParryTime,
                Is.EqualTo(attackingAtImpact ? cooldown : TimeSpan.Zero));
            Assert.That(entities.GetComponent<PoiseComponent>(attacker).PoiseDamage, Is.EqualTo(attackingAtImpact ? 0 : 8));
        });

        void BeginAttack()
        {
            var aim = entities.GetNetCoordinates(new EntityCoordinates(grid, 3, 1));
            var melee = entities.GetComponent<MeleeWeaponComponent>(sword);
            Assert.That(attacks.TryBegin(defender, sword, melee,
                new LightAttackEvent(null, entities.GetNetEntity(sword), aim)), Is.True);
        }
    }

    [TestCase("unarmed")]
    [TestCase("self")]
    [TestCase("corpse")]
    [TestCase("advancedCorpse")]
    [TestCase("item")]
    [TestCase("structure")]
    public async Task TargetedModeAttackRouting(string kind)
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var entities = server.EntMan;
        var combat = server.System<SharedCombatModeSystem>();
        var melee = server.System<SharedMeleeWeaponSystem>();
        Action verifyDamage = null!;
        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            var (user, sword) = SpawnFighter(server, grid, 1);
            var weapon = entities.GetComponent<MeleeWeaponComponent>(sword);
            var position = new EntityCoordinates(grid, 2, 1);
            var other = entities.SpawnEntity("MobHuman", position);
            entities.RemoveComponent<ShieldOnStartupComponent>(other);
            combat.SetInCombatMode(user, false);
            void Toggle() => entities.EventBus.RaiseLocalEvent(user, new ToggleTargetedActionEvent { Performer = user });
            Toggle();
            Assert.That(combat.IsTargeted(user), Is.True);
            entities.EventBus.RaiseLocalEvent(user, new ToggleCombatActionEvent { Performer = user });
            Assert.That(combat.IsInCombatMode(user), Is.True);
            Assert.That(combat.IsTargeted(user), Is.False);
            Toggle();
            Assert.That(melee.AttemptLightAttack(user, sword, weapon, other), Is.False);
            Assert.That(melee.AttemptDisarmAttack(user, sword, weapon, other), Is.False);
            Assert.That(melee.AttemptHeavyAttack(user, sword, weapon, position), Is.False);
            if (kind is "corpse" or "advancedCorpse")
                server.System<Content.Shared.Mobs.Systems.MobStateSystem>().ChangeMobState(other, Content.Shared.Mobs.MobState.Dead);
            if (kind == "advancedCorpse")
                entities.EventBus.RaiseLocalEvent(user, new ToggleCombatActionEvent { Performer = user });
            if (kind == "unarmed")
            {
                entities.DeleteEntity(sword);
                Assert.That(melee.TryGetWeapon(user, out sword, out var unarmed), Is.True);
                weapon = unarmed!;
                weapon.NextAttack = server.ResolveDependency<IGameTiming>().CurTime;
            }
            var target = kind switch
            {
                "self" or "unarmed" => user,
                "corpse" or "advancedCorpse" => other,
                "item" => entities.SpawnEntity("MedievalBucklerIron", position),
                _ => entities.SpawnEntity("WallSolid", position),
            };
            var damage = entities.GetComponent<DamageableComponent>(target);
            var before = damage.TotalDamage;
            Assert.That(melee.AttemptLightAttack(user, sword, weapon, target), Is.True);
            if (kind != "advancedCorpse")
                Assert.That(weapon.Attacking, Is.False);
            verifyDamage = () => Assert.That(damage.TotalDamage, Is.GreaterThan(before));
            Assert.That(melee.AttemptLightAttack(user, sword, weapon, target), Is.False);
        });
        await server.WaitRunTicks((int) server.ResolveDependency<IGameTiming>().TickRate);
        await server.WaitAssertion(verifyDamage);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TargetedModeWaitsForStrike(bool charged)
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var entities = server.EntMan;
        var combat = server.System<SharedCombatModeSystem>();
        var attacks = server.System<AdvancedAttackSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid user = default;
        EntityUid sword = default;
        void Toggle() => entities.EventBus.RaiseLocalEvent(user, new ToggleTargetedActionEvent { Performer = user });
        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (user, sword) = SpawnFighter(server, grid, 1);
            var weapon = entities.GetComponent<MeleeWeaponComponent>(sword);
            var aim = entities.GetNetCoordinates(new EntityCoordinates(grid, 3, 1));
            Assert.That(charged
                ? attacks.TryBeginCharged(user, sword, weapon, aim)
                : attacks.TryBegin(user, sword, weapon, new LightAttackEvent(null, entities.GetNetEntity(sword), aim)), Is.True);
            var mode = entities.GetComponent<CombatModeComponent>(user);
            Toggle();
            Assert.That(mode.ModeSwitchPending, Is.True);
            Toggle();
            Assert.That(mode.ModeSwitchPending, Is.False);
            Toggle();
            Assert.That(combat.IsTargeted(user), Is.False);
            Assert.That(attacks.IsPending(sword), Is.True);
            if (charged)
            {
                var attack = entities.GetComponent<AdvancedLightAttackComponent>(sword);
                Assert.That(attacks.TryReleaseCharge(user,
                    new AdvancedChargedAttackReleaseEvent(entities.GetNetEntity(sword), attack.AttackId, aim)), Is.True);
            }
        });
        await server.WaitRunTicks((int) timing.TickRate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(attacks.IsPending(sword), Is.False);
            Assert.That(entities.GetComponent<MeleeWeaponComponent>(sword).RecoverySequence, Is.GreaterThan(0));
            Assert.That(combat.IsTargeted(user), Is.True);
        });
    }

    [Test]
    public async Task TargetedModeWaitsForOwnedSkillOutsideCurrentSlots()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var entities = server.EntMan;
        var combat = server.System<SharedCombatModeSystem>();
        EntityUid user = default;
        await server.WaitAssertion(() =>
        {
            var grid = CreateGrid(server);
            (user, _) = SpawnFighter(server, grid, 1);
            var (other, _) = SpawnFighter(server, grid, 3);
            var action = server.System<SharedActionsSystem>().AddAction(user, "ActionCombatSkillEvasiveStepT1");
            Assert.That(action, Is.Not.Null);
            var skill = entities.EnsureComponent<CombatSkillSequenceStateComponent>(action!.Value);
            skill.User = user;
            skill.Active = true;
            void Toggle(EntityUid fighter) =>
                entities.EventBus.RaiseLocalEvent(fighter, new ToggleTargetedActionEvent { Performer = fighter });

            Toggle(other);
            Assert.That(combat.IsTargeted(other), Is.True);
            Toggle(user);
            var mode = entities.GetComponent<CombatModeComponent>(user);
            Assert.That(mode.ModeSwitchPending, Is.True);
            Toggle(user);
            Assert.That(mode.ModeSwitchPending, Is.False);

            skill.Active = false;
            skill.Options = skill.Options with { UseAttackBoundSequence = true };
            skill.OwnsPendingAttack = true;
            skill.PendingAttackId = 1;
            Toggle(user);
            Assert.That(mode.ModeSwitchPending, Is.True);
            skill.PendingAttackId = 0;
        });
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() => Assert.That(combat.IsTargeted(user), Is.True));
    }

    [Test]
    public async Task TargetedModePreservesGuard()
    {
        using var server = StartCombatServer();
        await server.WaitIdleAsync();
        var entities = server.EntMan;
        var blocking = server.System<MedievalBlockingSystem>();
        var combat = server.System<SharedCombatModeSystem>();
        await server.WaitAssertion(() =>
        {
            var (user, sword) = SpawnFighter(server, CreateGrid(server), 1);
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            entities.EventBus.RaiseLocalEvent(user, new ToggleTargetedActionEvent { Performer = user });
            Assert.That(combat.IsTargeted(user), Is.True);
            Assert.That(blocking.TryStartPlayerBlock(user, sword, now, out _), Is.True);
            Assert.That(blocking.GetGuard(user, now)?.Active, Is.True);
            entities.EventBus.RaiseLocalEvent(user, new ToggleCombatActionEvent { Performer = user });
            Assert.That(combat.IsTargeted(user), Is.False);
            Assert.That(blocking.GetGuard(user, now)?.Active, Is.True);
            entities.EventBus.RaiseLocalEvent(user, new ToggleTargetedActionEvent { Performer = user });
            Assert.That(blocking.GetGuard(user, now)?.Active, Is.True);
        });
    }

    private static EntityUid CreateGrid(ServerIntegrationInstance server)
    {
        server.System<SharedMapSystem>().CreateMap(out var map);
        return server.MapMan.CreateGridEntity(map).Owner;
    }

    private static (EntityUid User, EntityUid Sword) SpawnFighter(ServerIntegrationInstance server, EntityUid grid, int x)
    {
        var entities = server.EntMan;
        var position = new EntityCoordinates(grid, x, 1);
        var user = entities.SpawnEntity("MobHuman", position);
        var sword = entities.SpawnEntity("MedievalShortSwordIron", position);
        entities.RemoveComponent<ShieldOnStartupComponent>(user);
        server.System<SharedCombatModeSystem>().SetInCombatMode(user, true);
        var hands = server.System<SharedHandsSystem>();
        Assert.That(hands.TryPickupAnyHand(user, sword, animate: false), Is.True);
        Assert.That(hands.IsHolding(user, sword, out var hand), Is.True);
        hands.TrySetActiveHand(user, hand);
        entities.GetComponent<MeleeWeaponComponent>(sword).NextAttack = server.ResolveDependency<IGameTiming>().CurTime;
        return (user, sword);
    }

    private ServerIntegrationInstance StartCombatServer(string extraPrototypes = null)
    {
        var options = new ServerIntegrationOptions
        {
            ExtraPrototypes = extraPrototypes,
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
            Options = new() { LoadConfigAndUserData = false },
        };
        foreach (var (cvar, value) in PoolManager.TestCvars)
            options.CVarOverrides[cvar] = value;
        return StartServer(options);
    }
}
