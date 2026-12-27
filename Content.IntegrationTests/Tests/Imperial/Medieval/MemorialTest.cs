using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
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
public sealed class MemorialTest
{
    private static readonly ProtoId<PersonalStoryPrototype> EvidenceStory = "S49";

    private static void Start(IEntityManager entities, EntityUid user, EntityUid source)
    {
        var verbs = new GetVerbsEvent<AlternativeVerb>(user, source, null, null, true, true, true, []);
        entities.EventBus.RaiseLocalEvent(source, verbs);
        verbs.Verbs.Single(v => v.Text == Loc.GetString("nine-remember")).Act!();
    }

    private static ShrineAction Write(LastBellsSystem.Inquiry m, int person) =>
        (ShrineAction) ((int) ShrineAction.WriteA + Array.IndexOf(m.Order, person));

    [Test]
    public async Task EveryRecordHasExactlyOneSolutionAndBothCluesMatter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var proto = server.ResolveDependency<IPrototypeManager>();
            var loc = server.ResolveDependency<ILocalizationManager>();
            var districts = proto.EnumeratePrototypes<StoryMemoryPrototype>().Where(k => k.MemorialRegister).ToArray();
            Assert.That(districts.Length, Is.GreaterThanOrEqualTo(10));
            var names = new HashSet<string>();
            var epitaphs = new HashSet<string>();
            var rng = new Random(87);
            foreach (var book in districts)
            {
                Assert.That(book.Objects.Count, Is.GreaterThanOrEqualTo(2));
                for (var person = 0; person < 4; person++)
                {
                    var m = new LastBellsSystem.Inquiry(loc, book, default, person, default);
                    rng.Shuffle(m.Order);
                    rng.Shuffle(m.Seals);
                    Assert.That(m.Order.Count(i => i / 2 == person / 2), Is.EqualTo(2));
                    Assert.That(m.Order.Count(i => m.Seal(i) == m.Seal(person)), Is.EqualTo(2));
                    Assert.That(m.Order.Count(i => i / 2 == person / 2 && m.Seal(i) == m.Seal(person)), Is.EqualTo(1));
                    Assert.That(m.Order.Select(m.Description).Distinct().Count(), Is.EqualTo(4));
                    Assert.That(names.Add(m.Name(person)), Is.True);
                    Assert.That(epitaphs.Add(m.Epitaph), Is.True);
                    Assert.That(m.Name(person), Does.Not.Contain("nine-"));
                    Assert.That(m.Epitaph, Does.Not.Contain("nine-"));
                    Assert.That(m.Hint(0), Does.Not.Contain("nine-"));
                    Assert.That(m.Hint(1), Does.Not.Contain("nine-"));
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BothFieldCluesAndAStoneAreRequiredBeforeTheRite(bool warn)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var move = server.System<SharedTransformSystem>();
        var hands = server.System<SharedHandsSystem>();
        var interaction = server.System<SharedInteractionSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        LastBellsSystem.Pilgrim p = null!;
        LastBellsSystem.Inquiry m = null!;
        var stone = EntityUid.Invalid;
        var trophy = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            move.SetCoordinates(actor, at);
            var grave = entities.SpawnEntity("MedievalVotiveStone", at.Offset(Vector2.UnitY));
            p = bells.Swear(actor, Patron.Morbius)!;
            Start(entities, actor, grave);
            m = p.Inquiry!;
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(m.Shrine, Is.EqualTo(project.Shrine));
            Assert.That(m.Found, Is.Zero);
            Assert.That(m.Objects.Distinct().Count(), Is.EqualTo(2));
            foreach (var uid in m.Objects)
                Assert.That(entities.HasComponent<MemorialTraceComponent>(uid), Is.True);
            Assert.That(bells.MemorialAction(p, project.Shrine, ShrineAction.TraceTool), Is.False);
            Assert.That(bells.MemorialAction(p, project.Shrine, Write(m, m.Person)), Is.False);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.False);
            Assert.That(bells.TakeTrace(actor, m.Objects[1]), Is.False);
            var helper = Survivor(pair, entities.GetComponent<TransformComponent>(m.Objects[1]).Coordinates);
            Assert.That(bells.TakeTrace(helper, m.Objects[1]), Is.True);
            Assert.That(bells.TakeTrace(helper, m.Objects[1]), Is.False);
            Assert.That(m.Assisted, Is.True);
            Assert.That(m.Found, Is.EqualTo(2));
            var first = entities.GetComponent<TransformComponent>(m.Objects[0]).Coordinates;
            move.SetCoordinates(actor, first);
            interaction.UserInteraction(actor, first, m.Objects[0]);
            Assert.That(m.Found, Is.EqualTo(3));
            move.SetCoordinates(actor, at);
            Assert.That(bells.MemorialAction(p, project.Shrine, Write(m, m.Person)), Is.False);
            stone = entities.SpawnEntity("MedievalStone", at);
            server.System<SharedStackSystem>().SetCount(stone, 2);
            Assert.That(hands.TryPickup(actor, stone), Is.True);
            Assert.That(bells.MemorialAction(p, project.Shrine, Write(m, m.Person ^ 1)), Is.True);
            Assert.That(m.Found, Is.EqualTo(1));
            Assert.That(entities.GetComponent<StackComponent>(stone).Count, Is.EqualTo(2));
            entities.DeleteEntity(m.Objects[1]);
            Assert.That(bells.MemorialAction(p, project.Shrine, ShrineAction.TraceSeal), Is.True);
        });

        await pair.RunTicksSync(18);
        await server.WaitAssertion(() => interaction.UserInteraction(actor, at, project.Shrine));
        await pair.RunTicksSync(18);
        await Press($"nine-name-{m.District.ID}-{m.Person}");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Stage, Is.EqualTo(2));
            Assert.That(entities.GetComponent<StackComponent>(stone).Count, Is.EqualTo(1));
            Assert.That(entities.EntityQuery<MemorialTraceComponent>().Any(), Is.False);
            Assert.That(bells.MemorialAction(p, project.Shrine, ShrineAction.Warn), Is.False);
            Assert.That(hands.TryDrop(actor, stone), Is.True);
            trophy = entities.SpawnEntity("MedievalLeather10", at);
            server.System<SharedStackSystem>().SetCount(trophy, 3);
            Assert.That(hands.TryPickup(actor, trophy), Is.True);
        });
        if (warn)
        {
            await Press("nine-warn");
            await server.WaitAssertion(() =>
            {
                Assert.That(hands.TryDrop(actor, trophy), Is.True);
                var other = entities.SpawnEntity("MedievalIngotSilver", at);
                Assert.That(hands.TryPickup(actor, other), Is.True);
            });
            await Press("nine-confirm");
            await server.WaitAssertion(() =>
            {
                Assert.That(p.Stage, Is.EqualTo(2));
                Assert.That(bells.WarningReserves, Is.EqualTo((0, 0)));
                Assert.That(hands.TryDrop(actor, hands.GetActiveItem(actor)!.Value), Is.True);
                Assert.That(hands.TryPickup(actor, trophy), Is.True);
            });
            await pair.RunTicksSync(16);
        }
        await Press(warn ? "nine-warn" : "nine-toll");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Vow.Passed, Is.True);
            Assert.That(project.Expansion, Is.EqualTo(1));
            Assert.That(entities.GetComponent<StackComponent>(trophy).Count, Is.EqualTo(2));
            Assert.That(bells.MemorialAction(p, project.Shrine, ShrineAction.Warn), Is.False);
            Assert.That(bells.DoDeed(p, project.Shrine), Is.False);
            Assert.That(Summary(pair), Does.Contain(Loc.GetString("nine-memorial-summary", ("count", 1), ("help", 1))));
            Assert.That(bells.WarningReserves, Is.EqualTo(warn ? (10, 0) : (0, 1)));
        });
        await pair.RunTicksSync(12);
        await pair.CleanReturnAsync();

        Task Press(string label) => DivineElectionTest.PressShrine(pair, label);
    }

    [Test]
    public async Task LostFieldSitesReturnToTheBookWithoutDiscardingTheFirstClue()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var rate = server.ResolveDependency<IGameTiming>().TickRate;
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var at = project.Center.Offset(-Vector2.UnitY * 3);
        LastBellsSystem.Pilgrim p = null!;
        await server.WaitAssertion(() =>
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            var grave = entities.SpawnEntity("MedievalVotiveStone", at.Offset(Vector2.UnitY));
            p = bells.Swear(actor, Patron.Morbius)!;
            Start(entities, actor, grave);
            var trace = p.Inquiry!.Objects[0];
            var helper = Survivor(pair, entities.GetComponent<TransformComponent>(trace).Coordinates);
            Assert.That(bells.TakeTrace(helper, trace), Is.True);
            Assert.That(bells.MemorialAction(p, project.Shrine, ShrineAction.TraceSeal), Is.False);
        });
        await pair.RunTicksSync(rate * 92);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityQuery<MemorialTraceComponent>().Any(), Is.False);
            Assert.That(p.Inquiry!.Found, Is.EqualTo(1));
            server.System<SharedInteractionSystem>().UserInteraction(actor, at, project.Shrine);
        });
        await pair.RunTicksSync(16);
        await DivineElectionTest.PressShrine(pair, "nine-copy-urn");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Inquiry!.Found, Is.EqualTo(3));
            Assert.That(p.Stage, Is.EqualTo(1));
            Assert.That(bells.MemorialAction(p, project.Shrine, ShrineAction.TraceSeal), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AbandoningTheInquiryFreesTheGraveAndLosingTheBookKeepsFindings()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Ark);
        await server.WaitAssertion(() =>
        {
            var at = project.Center.Offset(-Vector2.UnitY * 3);
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            var grave = entities.SpawnEntity("MedievalVotiveStone", at.Offset(Vector2.UnitY));
            var first = bells.Swear(actor, Patron.Morbius)!;
            Start(entities, actor, grave);
            var old = first.Inquiry!.Objects.ToArray();
            Assert.That(bells.Swear(actor, Patron.Magnus), Is.Not.Null);
            foreach (var uid in old)
                Assert.That(entities.IsQueuedForDeletion(uid), Is.True);
            var next = bells.Swear(actor, Patron.Morbius)!;
            Start(entities, actor, grave);
            var m = next.Inquiry!;
            var helper = Survivor(pair, entities.GetComponent<TransformComponent>(m.Objects[0]).Coordinates);
            Assert.That(bells.TakeTrace(helper, m.Objects[0]), Is.True);
            Assert.That(m.Found, Is.EqualTo(1));
            var other = entities.SpawnEntity("MedievalNineShrine", at.Offset(Vector2.UnitX));
            Assert.That(bells.MemorialAction(next, other, ShrineAction.TraceSeal), Is.False);
            entities.DeleteEntity(project.Shrine);
            bells.TickDeeds();
            Assert.That(bells.MemorialAction(next, other, ShrineAction.TraceSeal), Is.True);
            Assert.That(m.Shrine, Is.EqualTo(other));
            Assert.That(m.Found, Is.EqualTo(3));
            Assert.That(entities.EntityExists(grave), Is.True);
        });
        await pair.RunTicksSync(16);
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task APersonalStorySuppliesTheSecondClueWithoutLosingItsEvidence(bool witnessed)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var (actor, project, _) = await StoryTestSettlement.Create(pair, RescueKind.Grove);
        var id = pair.Client.Session!.UserId;
        await server.WaitAssertion(() =>
        {
            var at = project.Center.Offset(-Vector2.UnitY * 3);
            var kind = server.ResolveDependency<IPrototypeManager>().Index(EvidenceStory);
            var lead = new StoryLead(901, kind, project);
            var reader = bells.Reader(id);
            reader.Offers.Add(lead);
            Assert.That(bells.AdoptStory(actor, id, lead), Is.True);
            var story = reader.Active!;
            story.HeardWitness = witnessed;
            story.Recalled = witnessed ? 2 : 0;
            server.System<SharedTransformSystem>().SetCoordinates(actor, at);
            var body = Survivor(pair, at.Offset(Vector2.UnitY));
            server.System<MobStateSystem>().ChangeMobState(body, MobState.Dead);
            var name = entities.GetComponent<MetaDataComponent>(body).EntityName;
            var p = bells.Swear(actor, Patron.Morbius)!;
            Start(entities, actor, body);
            var inquiry = p.Inquiry!;
            Assert.That(inquiry.District.ID, Is.EqualTo(kind.District.Id));
            Assert.That(inquiry.Found, Is.EqualTo(witnessed ? 3 : 1));
            if (!witnessed)
            {
                story.Evidence = entities.SpawnEntity("MedievalStoryEvidence", at);
                var hands = server.System<SharedHandsSystem>();
                Assert.That(hands.TryPickup(actor, story.Evidence), Is.True);
                bells.TickDeeds();
                Assert.That(hands.IsHolding(actor, story.Evidence), Is.True);
                Assert.That(entities.IsQueuedForDeletion(story.Evidence), Is.False);
            }
            Assert.That(inquiry.Found, Is.EqualTo(3));
            Assert.That(reader.Active, Is.SameAs(story));
            Assert.That(story.Promise, Is.Null);
            Assert.That(entities.GetComponent<MetaDataComponent>(body).EntityName, Is.EqualTo(name));
            Assert.That(entities.IsQueuedForDeletion(body), Is.False);
        });
        await pair.RunTicksSync(12);
        await pair.CleanReturnAsync();
    }
}
