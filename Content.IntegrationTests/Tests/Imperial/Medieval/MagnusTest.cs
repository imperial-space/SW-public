using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier;
using Content.Server.MagicBarrier.Components;
using Content.Server.RoundEnd;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests.Imperial.Medieval.RescueTestTools;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MagnusTest
{
    private static readonly ProtoId<ArtifactLegendPrototype> Lens = "A06";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    private static ShrineAction Choice(LastBellsSystem.Pilgrim p, bool correct = true)
    {
        var c = p.Chart!;
        Assert.That(c.Choices.Distinct().Count(), Is.EqualTo(3));
        var index = Array.IndexOf(c.Choices, c.Answer);
        Assert.That(index, Is.Not.Negative);
        return (ShrineAction) ((int) ShrineAction.SignA + (correct ? index : (index + 1) % 3));
    }

    [Test]
    public async Task SingleBookAcceptsTwoDifferentReadingsAndRechecksTheGemOnConfirmation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var hands = server.System<SharedHandsSystem>();
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var site = project.Shrine;
        LastBellsSystem.Pilgrim p = null!;
        var gem = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            p = bells.Swear(actor, Patron.Magnus)!;
            var c = p.Chart!;
            Assert.That(c.First, Is.Not.EqualTo(c.Second));
            var forecast = bells.ForecastText();
            foreach (var kind in new[] { c.First, c.Second })
                Assert.That(forecast, Does.Contain(Loc.GetString("last-bells-" + kind.ToString().ToLowerInvariant())));
            Assert.That(bells.ResolveSeal(p, site, Choice(p, false)), Is.True);
            Assert.That(c.Identified, Is.False);
            Assert.That(bells.PublishChart(p, site), Is.False);
            server.System<SharedInteractionSystem>().UserInteraction(actor, at, site);
        });

        await pair.RunTicksSync(16);
        await Press("last-bells-" + p.Chart!.First.ToString().ToLowerInvariant());
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Chart.Identified, Is.True);
            Assert.That(bells.ResolveSeal(p, site, Choice(p)), Is.False);
            p.Chart.LocalAt = TimeSpan.Zero;
            Assert.That(bells.ResolveSeal(p, site, Choice(p, false)), Is.True);
            Assert.That(p.Chart.Identified, Is.True);
            Assert.That(p.Stage, Is.Zero);
        });
        await pair.RunTicksSync(rate + 5);
        await Press("nine-method-" + p.Chart.Second);
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(bells.PublishChart(p, site), Is.False);
            p.Chart.LocalAt = TimeSpan.Zero;
        });
        await pair.RunTicksSync(rate + 5);
        await Press("nine-report");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(bells.PublishChart(p, site), Is.False);
            Assert.That(bells.DedicateLens(p, site, ShrineAction.DelayLens), Is.False);
            gem = entities.SpawnEntity("MedievalTopaz", at);
            server.System<SharedStackSystem>().SetCount(gem, 2);
            Assert.That(hands.TryPickup(actor, gem), Is.True);
            var neighbour = Survivor(pair, at);
            Assert.That(bells.ObservatoryReport(neighbour), Does.Contain(bells.ForecastText()));
        });
        await Press("nine-lens-delay");
        await server.WaitAssertion(() =>
        {
            Assert.That(hands.TryDrop(actor, gem), Is.True);
            Assert.That(hands.TryPickup(actor, entities.SpawnEntity("MedievalFireSerdolick", at)), Is.True);
        });
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Vow.Passed, Is.False);
            Assert.That(bells.LensStock, Is.EqualTo((0, 0, 0, 0)));
            entities.DeleteEntity(hands.GetActiveItem(actor)!.Value);
            Assert.That(hands.TryPickup(actor, gem), Is.True);
        });
        await Press("nine-lens-ward");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(bells.LensStock, Is.EqualTo((0, 1, 0, 0)));
            Assert.That(project.Expansion, Is.EqualTo(1));
            Assert.That(entities.GetComponent<StackComponent>(gem).Count, Is.EqualTo(1));
            Assert.That(bells.DedicateLens(p, site, ShrineAction.DelayLens), Is.False);
        });
        await pair.CleanReturnAsync();

        Task Press(string label) => DivineElectionTest.PressShrine(pair, label);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LensPowerSpentOnceDelaysTheFirstWaveAndProtectsOnlyTheOuterSeals(bool hunt)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var (actor, project, barrier) = await StoryTestSettlement.Create(pair, RescueKind.Ark);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var impact = at.Offset(Vector2.UnitX * 28);
        var move = server.System<SharedTransformSystem>();
        var artifact = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            var a = project.Shrine;
            var b = entities.SpawnEntity("MedievalNineShrine", at.Offset(Vector2.UnitX * 13));
            var near = entities.SpawnEntity("MedievalNineShrine", at.Offset(Vector2.UnitX * 12));
            move.SetCoordinates(actor, at);
            var p = bells.Swear(actor, Patron.Magnus)!;
            Assert.That(bells.ResolveSeal(p, a, Choice(p)), Is.True);
            move.SetCoordinates(actor, at.Offset(Vector2.UnitX * 12));
            Assert.That(bells.ResolveSeal(p, near, Choice(p)), Is.False);
            move.SetCoordinates(actor, at.Offset(Vector2.UnitX * 13));
            Assert.That(bells.ResolveSeal(p, b, Choice(p)), Is.True);
            move.SetCoordinates(actor, at);
            Assert.That(bells.DoDeed(p, a), Is.True);

            artifact = entities.SpawnEntity("TestSwordArtifact", at);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, artifact), Is.True);
            var legend = bells.BindLegend(artifact,
                server.ResolveDependency<IPrototypeManager>().Index(Lens), project)!;
            Assert.That(bells.DedicateLens(p, a, ShrineAction.ShareLens), Is.False);
            legend.Stage = LastBellsSystem.LegendStage.Ready;
            Assert.That(bells.DedicateLens(p, a, ShrineAction.ShareLens), Is.False);
            move.SetCoordinates(actor, project.At(1));
            Assert.That(bells.ActOnLegend(legend, actor, session, StoryAction.Awaken), Is.True);
            move.SetCoordinates(actor, at);
            Assert.That(bells.DedicateLens(p, a, ShrineAction.ShareLens), Is.True);
            Assert.That(legend.Stage, Is.EqualTo(LastBellsSystem.LegendStage.Spent));
            Assert.That(bells.ActOnLegend(legend, actor, session, StoryAction.Invoke), Is.False);
            Assert.That(entities.IsQueuedForDeletion(artifact), Is.False);
            Assert.That(bells.LensStock, Is.EqualTo((1, 1, 0, 0)));

            // Place a known first impact ahead of the random sites chosen on collapse.
            bells.Start(hunt ? Disaster.Hunt : Disaster.Storm, new LastBellsSystem.Site(impact, false, null), new Random(7));
            entities.GetComponent<MagicBarrierComponent>(barrier).Stability = 0;
            move.SetCoordinates(actor, impact.Offset(Vector2.UnitX * 4));
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.LensStock, Is.EqualTo((0, 1, 1, 0)));
            var forecast = bells.ForecastText().Split('\n');
            Assert.That(forecast.Length, Is.EqualTo(2));
            Assert.That(forecast[0], Does.Contain(Loc.GetString(hunt ? "last-bells-hunt" : "last-bells-storm")));
        });
        await pair.RunTicksSync(rate * 62);
        await server.WaitAssertion(() => Assert.That(bells.WaveCount, Is.Zero));
        await pair.RunTicksSync(rate * 13);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.WaveCount, Is.EqualTo(1));
            Assert.That(bells.LensStock, Is.EqualTo((0, 0, 1, 1)));
            Assert.That(entities.HasComponent<LastBellExposureComponent>(actor), Is.False);
            Assert.That(entities.EntityExists(artifact), Is.True);
            if (hunt)
            {
                var wolf = entities.AllEntities<LastBellThreatComponent>().Single().Owner;
                var outsider = entities.SpawnEntity("MobHuman", at);
                entities.EnsureComponent<LastBellThreatComponent>(outsider);
                entities.RemoveComponent<ShieldOnStartupComponent>(actor);
                var damage = new DamageSpecifier(server.ResolveDependency<IPrototypeManager>()
                    .Index(Blunt), 10);
                bool Blocked(EntityUid attacker)
                {
                    var hit = new BeforeDamageChangedEvent(damage, attacker);
                    entities.EventBus.RaiseLocalEvent(actor, ref hit);
                    return hit.Cancelled;
                }

                Assert.That(Blocked(wolf), Is.True);
                Assert.That(Blocked(outsider), Is.False);
                move.SetCoordinates(actor, impact);
                Assert.That(Blocked(wolf), Is.False);
                move.SetCoordinates(actor, impact.Offset(-Vector2.UnitX * 4));
                Assert.That(Blocked(wolf), Is.True);
            }
            else
                move.SetCoordinates(actor, impact);
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            if (!hunt)
                Assert.That(entities.GetComponent<LastBellExposureComponent>(actor).Kind, Is.EqualTo(Disaster.Storm));
            move.SetCoordinates(actor, impact.Offset(-Vector2.UnitX * 4));
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<LastBellExposureComponent>(actor), Is.False);
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-observation-results",
                ("reports", 1), ("field", 0), ("delays", 1), ("wards", 1), ("lenses", 1))));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task FieldReportSurvivesCollapseAndUnusedLensesHelpAfterTheAllClear(bool beforeRepairs, bool ward)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var move = server.System<SharedTransformSystem>();
        var (actor, project, barrier) = await StoryTestSettlement.Create(pair, RescueKind.City);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        var site = project.Shrine;
        LastBellsSystem.Pilgrim p = null!;

        var gem = EntityUid.Invalid;
        var hands = server.System<SharedHandsSystem>();
        var label = ward ? "nine-lens-ward" : "nine-lens-delay";
        EntityUid[] stations = [];

        await server.WaitAssertion(() =>
        {
            move.SetCoordinates(actor, at);
            p = bells.Swear(actor, Patron.Magnus)!;
            var chart = p.Chart!;
            Assert.That(bells.ResolveSeal(p, site, Choice(p)), Is.True);
            var choices = chart.Choices.ToArray();
            entities.EventBus.RaiseEvent(EventSource.Local, new MagicBarrierFallenEvent(barrier));
            Assert.That(bells.ActiveCount, Is.EqualTo(2));
            Assert.That(chart.Choices, Is.EqualTo(choices));
            chart.LocalAt = TimeSpan.Zero;
            Assert.That(bells.ResolveSeal(p, site, Choice(p)), Is.True);
            Assert.That(bells.PublishChart(p, site), Is.False);
            stations = entities.AllEntities<LastBellStationComponent>().Select(x => x.Owner)
                .OrderBy(x => entities.GetComponent<TransformComponent>(x).Coordinates.X).ToArray();
            var field = stations.First();
            Assert.That(bells.PublishChart(p, field), Is.False);
            move.SetCoordinates(actor, entities.GetComponent<TransformComponent>(field).Coordinates);
            var verbs = new GetVerbsEvent<AlternativeVerb>(actor, field, null, null, true, true, true, []);
            entities.EventBus.RaiseLocalEvent(field, verbs);
            verbs.Verbs.Single(v => v.Text == Loc.GetString("nine-report-field")).Act!();
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(bells.PublishChart(p, field), Is.False);
            Assert.That(bells.ObservatoryReport(actor), Does.Contain(bells.ForecastText()));
            move.SetCoordinates(actor, at);
            if (!beforeRepairs)
                server.System<SharedInteractionSystem>().UserInteraction(actor, at, site);
            gem = entities.SpawnEntity("MedievalFireSerdolick", at);
            Assert.That(hands.TryPickup(actor, gem), Is.True);
            if (beforeRepairs)
            {
                Assert.That(bells.DedicateLens(p, site, ShrineAction.WardLens), Is.True);
                Assert.That(bells.LensStock, Is.EqualTo((0, 1, 0, 0)));
            }
        });
        if (!beforeRepairs)
        {
            await pair.RunTicksSync(16);
            await DivineElectionTest.PressShrine(pair, label);
        }
        await server.WaitAssertion(() =>
        {
            foreach (var group in stations.Chunk(3))
            {
                foreach (var index in bells.WorkOrder(group[1]))
                {
                    var station = group[index];
                    var who = entities.SpawnEntity("MobHuman", entities.GetComponent<TransformComponent>(station).Coordinates);
                    var use = new ActivateInWorldEvent(who, station, true);
                    entities.EventBus.RaiseLocalEvent(station, use);
                    Assert.That(use.Handled, Is.True);
                }
            }
        });
        await pair.RunTicksSync(rate * 15);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.ActiveCount, Is.Zero);
            Assert.That(bells.ForecastText(), Is.EqualTo(Loc.GetString("nine-report-calm")));
            var verbs = new GetVerbsEvent<AlternativeVerb>(actor, actor, null, null, true, true, true, []);
            entities.EventBus.RaiseLocalEvent(actor, verbs);
            verbs.Verbs.Single(v => v.Text == Loc.GetString("nine-report-open")).Act!();
            if (!beforeRepairs)
            {
                Assert.That(p.Vow.Passed, Is.False);
                Assert.That(hands.GetActiveItem(actor), Is.EqualTo(gem));
            }
        });
        if (!beforeRepairs)
        {
            // The old confirmation was withdrawn when the last eligible strike disappeared.
            await DivineElectionTest.PressShrine(pair, label);
            await DivineElectionTest.PressShrine(pair, "nine-confirm");
        }
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(project.Expansion, Is.EqualTo(1));
            Assert.That(bells.LensStock, Is.EqualTo((0, 0, 0, 0)));
            var prize = entities.AllEntities<MetaDataComponent>().Single(m =>
                m.Comp.EntityPrototype?.ID is "MedievalBeeHoneyBandage" or "MedievalFoodBreadRye" &&
                entities.GetComponent<TransformComponent>(m.Owner).Coordinates == at);
            Assert.That(prize.Comp.EntityPrototype!.ID, Is.EqualTo(ward ? "MedievalBeeHoneyBandage" : "MedievalFoodBreadRye"));
            if (ward)
                Assert.That(entities.GetComponent<StackComponent>(prize.Owner).Count, Is.EqualTo(1));
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-observation-results",
                ("reports", 1), ("field", 1), ("delays", 0), ("wards", 0), ("lenses", 0))));
        });
        await pair.CleanReturnAsync();
    }
}
