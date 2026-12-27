using System.Linq;
using System.Numerics;
using Content.Shared.Interaction;
using Content.Server.Imperial.Medieval.Factions;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.CCVar;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Interaction.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class CollegiumCampaignTest : RobustIntegrationTest
{
    [Test]
    public async Task CollegiumCanChooseFiveCompleteCampaigns()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var rule = prototypes.Index<EntityPrototype>("MedievalFactionGoalsRule");
            Assert.That(rule.TryGetComponent<FactionGoalsRuleComponent>(out var goals, server.ResolveDependency<IComponentFactory>()), Is.True);
            Assert.That(goals!.LeaderChoiceFactions.Contains("Collegium"), Is.True);
            Assert.That(goals.Goals["Collegium"], Has.Count.EqualTo(5));

            foreach (var id in goals.Goals["Collegium"])
            {
                var pack = prototypes.Index(id);
                Assert.That(pack.Icon, Is.Not.Null);
                Assert.That(pack.Goals, Has.Count.EqualTo(10));
                Assert.That(pack.Goals.Distinct().Count(), Is.EqualTo(pack.Goals.Count));
                Assert.That(pack.Bonuses, Has.Count.EqualTo(3));
                Assert.That(pack.Rewards.Count, Is.GreaterThanOrEqualTo(4));
                Assert.That(pack.Bonuses.Keys.Concat(pack.Rewards.Keys).All(pack.Goals.Contains), Is.True);
                foreach (var item in pack.Rewards.Values.SelectMany(items => items))
                    Assert.That(prototypes.TryIndex(item, out _), Is.True, item.Id);
                foreach (var goal in pack.Goals)
                {
                    var stage = new FactionGoalData(prototypes.Index(goal), server.EntMan);
                    Assert.That(stage.Desctiption, Is.Not.Empty);
                }

                var fieldGoals = pack.Goals.Select(goal => prototypes.Index(goal).Completer).OfType<FactionFieldGoal>().ToArray();
                var encounters = fieldGoals.Where(field => field.Task is FactionFieldTask.Hunt or FactionFieldTask.Defense).ToArray();
                Assert.That(encounters.Select(field => field.Task), Is.EqualTo(new[] { FactionFieldTask.Hunt, FactionFieldTask.Hunt, FactionFieldTask.Defense }));
                Assert.That(encounters.All(field => field.Faction == "Collegium" && field.Enemies.Count >= 2), Is.True);
                foreach (var mob in encounters.SelectMany(field => field.Enemies))
                {
                    Assert.That(mob.Id, Does.StartWith("MedievalMob"));
                    Assert.That(prototypes.TryIndex(mob, out _), Is.True, mob.Id);
                }
                Assert.That(fieldGoals.Any(field => field.Task == FactionFieldTask.Channel), Is.True);
            }
        });
    }

    [Test]
    public async Task ChannelingUsesAvailableManaOnlyAfterTheRitualCompletes()
    {
        var server = StartCampaignServer();
        var caster = EntityUid.Invalid;
        var focus = EntityUid.Invalid;
        FactionGoalData stage = default!;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var map = server.System<SharedMapSystem>().CreateMap(out _);
            var position = new EntityCoordinates(map, 0, 0);
            caster = entities.SpawnEntity("MobHuman", position);
            entities.EnsureComponent<MedievalFactionMemberComponent>(caster).Faction = "Collegium";

            var mana = entities.EnsureComponent<ManaComponent>(caster);
            mana.Mana = 25f;
            mana.Regen = 0f;
            var container = entities.EnsureComponent<FactionDataContainerComponent>(map);
            var prototype = server.ResolveDependency<IPrototypeManager>().Index<FactionGoalPrototype>("CollegiumCampaignSealsChannel");
            stage = new FactionGoalData(prototype, entities) { Active = true };
            container.Goals["Collegium"] = new() { stage };

            var goal = (FactionFieldGoal) stage.Completer;
            focus = entities.SpawnEntity("MedievalFactionChannelFocus", position);
            entities.GetComponent<FactionFieldKitComponent>(focus).Goal = goal;
            goal.Kit = focus;
            Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(caster, focus), Is.True);

            mana.CastedSpells.Add(focus, 10f);
            entities.EventBus.RaiseLocalEvent(focus, new UseInHandEvent(caster));
            Assert.That(mana.Mana, Is.EqualTo(25f));
            Assert.That(goal.Channeling, Is.False);

            mana.CastedSpells.Clear();
            entities.EventBus.RaiseLocalEvent(focus, new UseInHandEvent(caster));
            entities.EventBus.RaiseLocalEvent(focus, new UseInHandEvent(caster));
            Assert.That(goal.Channeling, Is.True);
            Assert.That(stage.Completed, Is.False);
            Assert.That(mana.Mana, Is.EqualTo(25f));
        });

        await server.WaitRunTicks(550);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            Assert.That(stage.Completed, Is.True);
            Assert.That(entities.GetComponent<ManaComponent>(caster).Mana, Is.EqualTo(5f));
            Assert.That(entities.EntityExists(focus), Is.False);
        });
    }

    private static (EntityUid User, EntityUid Kit, FactionFieldGoal Goal) PrepareFieldTask(
        ServerIntegrationInstance server, string id, string kitId)
    {
        var entities = server.EntMan;
        var map = server.System<SharedMapSystem>().CreateMap(out _);
        var position = new EntityCoordinates(map, 0, 0);
        var user = entities.SpawnEntity("MobHuman", position);
        entities.EnsureComponent<MedievalFactionMemberComponent>(user).Faction = "Collegium";
        var container = entities.EnsureComponent<FactionDataContainerComponent>(map);
        var prototype = server.ResolveDependency<IPrototypeManager>().Index<FactionGoalPrototype>(id);
        var stage = new FactionGoalData(prototype, entities) { Active = true };
        container.Goals["Collegium"] = new() { stage };
        var goal = (FactionFieldGoal) stage.Completer;
        goal.Activate(entities);
        var kit = entities.SpawnEntity(kitId, position);
        entities.GetComponent<FactionFieldKitComponent>(kit).Goal = goal;
        goal.Kit = kit;
        goal.Origin = entities.System<SharedTransformSystem>().GetMapCoordinates(user);
        Assert.That(entities.System<SharedHandsSystem>().TryPickupAnyHand(user, kit), Is.True);
        return (user, kit, goal);
    }

    [Test]
    public async Task ArchiveRequiresTheRevealedStoneAndPreservesWrongStones()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var (user, kit, goal) = PrepareFieldTask(server, "CollegiumCampaignArchiveDecode", "MedievalFactionResearchKit");
            var position = entities.GetComponent<TransformComponent>(user).Coordinates;
            var stones = goal.AcceptedSamples.Select(stone => entities.SpawnEntity(stone, position)).ToArray();
            Assert.That(stones, Has.Length.EqualTo(3));
            void Submit(EntityUid stone) =>
                entities.EventBus.RaiseLocalEvent(kit, new InteractUsingEvent(user, stone, kit, position));

            entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            Submit(stones[1]);
            Assert.That(entities.IsQueuedForDeletion(stones[1]), Is.False);
            Assert.That(goal.SamplesSubmitted, Is.Zero);
            foreach (var stone in stones)
            {
                Assert.That(goal.Done, Is.False);
                Submit(stone);
                Assert.That(entities.IsQueuedForDeletion(stone), Is.True);
            }
            Assert.That(goal.Done, Is.True);
        });
    }

    [Test]
    public async Task RemedyConsumesThreeIngredientsAndRejectsTrophies()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var (user, kit, goal) = PrepareFieldTask(server, "CollegiumCampaignMercyRemedy", "MedievalFactionResearchKit");
            var position = entities.GetComponent<TransformComponent>(user).Coordinates;
            void Submit(EntityUid item) =>
                entities.EventBus.RaiseLocalEvent(kit, new InteractUsingEvent(user, item, kit, position));

            var trophy = entities.SpawnEntity("MedievalLootWeak", position);
            Submit(trophy);
            Assert.That(entities.IsQueuedForDeletion(trophy), Is.False);
            for (var index = 0; index < 3; index++)
            {
                var herb = entities.SpawnEntity("MedievalFlowerVetr", position);
                Assert.That(goal.SamplesSubmitted, Is.EqualTo(index));
                Submit(herb);
                Submit(herb);
                Assert.That(entities.IsQueuedForDeletion(herb), Is.True);
            }
            Assert.That(goal.Done, Is.True);
        });
    }

    [Test]
    public async Task StormChargeCanBeRetriedAfterExpiry()
    {
        var server = StartCampaignServer();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var (user, kit, goal) = PrepareFieldTask(server, "CollegiumCampaignStormRun", "MedievalFactionReconKit");
            var transform = entities.System<SharedTransformSystem>();
            void UseAt(float x)
            {
                transform.SetLocalPosition(user, new Vector2(x, 0));
                entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            }

            UseAt(34);
            Assert.That(goal.ReturnDeadline, Is.Null);
            UseAt(35);
            Assert.That(goal.GetCompletion(entities), Is.EqualTo(0.5f));
            goal.ReturnDeadline = System.TimeSpan.Zero;
            UseAt(0);
            Assert.That(goal.GetCompletion(entities), Is.Zero);
            UseAt(35);
            UseAt(4);
            Assert.That(goal.Done, Is.False);
            UseAt(3);
            Assert.That(goal.Done, Is.True);
        });
    }

    [Test]
    public async Task SignalPostsMustBeSeparatedAndCannotChargeTwiceInPlace()
    {
        var server = StartCampaignServer();
        EntityUid user = default;
        EntityUid kit = default;
        FactionFieldGoal goal = default!;
        await server.WaitAssertion(() =>
        {
            (user, kit, goal) = PrepareFieldTask(server, "CollegiumCampaignConcordRelay", "MedievalFactionChannelFocus");
            var mana = server.EntMan.EnsureComponent<ManaComponent>(user);
            mana.Mana = 30f;
            mana.Regen = 0f;
            server.EntMan.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
        });
        await server.WaitRunTicks(550);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            Assert.That(goal.GetCompletion(entities), Is.EqualTo(0.5f));
            entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            Assert.That(goal.Channeling, Is.False);
            Assert.That(entities.GetComponent<ManaComponent>(user).Mana, Is.EqualTo(18f));
            entities.System<SharedTransformSystem>().SetLocalPosition(user, new Vector2(40, 0));
            entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            Assert.That(goal.Channeling, Is.True);
        });
        await server.WaitRunTicks(550);
        await server.WaitAssertion(() =>
        {
            Assert.That(goal.Done, Is.True);
            Assert.That(server.EntMan.GetComponent<ManaComponent>(user).Mana, Is.EqualTo(6f));
        });
    }

    [Test]
    public async Task FourthSealChecksAllEarlierSites()
    {
        var server = StartCampaignServer();
        EntityUid user = default;
        FactionFieldGoal goal = default!;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var (caster, kit, circuit) = PrepareFieldTask(server, "CollegiumCampaignSealsCircuit", "MedievalFactionChannelFocus");
            user = caster;
            goal = circuit;
            var mana = entities.EnsureComponent<ManaComponent>(user);
            mana.Mana = 25f;
            mana.Regen = 0f;
            var origin = goal.Origin!.Value;
            goal.ChargedSites.Add(origin);
            goal.ChargedSites.Add(new MapCoordinates(new Vector2(12, 0), origin.MapId));
            goal.ChargedSites.Add(new MapCoordinates(new Vector2(12, 12), origin.MapId));
            Assert.That(goal.GetCompletion(entities), Is.EqualTo(0.75f));
            entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            Assert.That(goal.Channeling, Is.False);
            entities.System<SharedTransformSystem>().SetLocalPosition(user, new Vector2(0, 12));
            entities.EventBus.RaiseLocalEvent(kit, new UseInHandEvent(user));
            Assert.That(goal.Channeling, Is.True);
        });

        await server.WaitRunTicks(550);
        await server.WaitAssertion(() =>
        {
            Assert.That(goal.Done, Is.True);
            Assert.That(goal.ChargedSites, Has.Count.EqualTo(4));
            Assert.That(server.EntMan.GetComponent<ManaComponent>(user).Mana, Is.EqualTo(15f));
        });
    }

    private ServerIntegrationInstance StartCampaignServer()
    {
        var options = new ServerIntegrationOptions
        {
            Pool = false,
            ContentStart = true,
            LoadTestAssembly = false,
            Options = new() { LoadConfigAndUserData = false },
            ContentAssemblies = [typeof(Content.Server.Entry.EntryPoint).Assembly, typeof(Content.Shared.Entry.EntryPoint).Assembly],
        };

        foreach (var (key, value) in PoolManager.TestCvars)
            options.CVarOverrides[key] = value;
        options.CVarOverrides[CCVars.GameDummyTicker.Name] = "true";
        return StartServer(options);
    }
}
