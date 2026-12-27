using System.Collections.Generic;
using System.Linq;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Religion.Components;
using Content.Shared.Traits;
using Content.Shared.Verbs;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Stacks;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Botany.Components;
using Content.Server.Botany.Systems;
using Content.Server.GameTicking;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.MagicBarrier;
using Content.Server.MagicBarrier.Components;
using Content.Server.RoundEnd;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class DivineElectionTest
{
    private static TimeSpan S(int seconds) => TimeSpan.FromSeconds(seconds);

    private static Devotion Volunteer(int id, int merits, bool agrees = true)
    {
        var c = new Devotion(new NetUserId(Guid.NewGuid()), new EntityUid(id), (Patron) (id % 9)) { Consents = agrees };
        for (var i = 0; i < merits; i++)
            c.Merits.Add((Merit) i);
        return c;
    }

    [Test]
    public void OneSeatAcrossAllFaithsEvenAfterDeathAndRespawn()
    {
        var candidates = Enumerable.Range(1, 9).Select(i => Volunteer(i, 2)).ToList();
        candidates[0].Merits.Add(Merit.Test);
        candidates[1].Merits.Add(Merit.Test);
        candidates[2].Merits.UnionWith(Enum.GetValues<Merit>());
        candidates[2].Ended = true;
        candidates[3].Merits.UnionWith(Enum.GetValues<Merit>());
        candidates[3].Consents = false;
        candidates[4].Merits.UnionWith(Enum.GetValues<Merit>());
        candidates.Add(candidates[1]);
        var election = new DivineElection();
        var draws = 0;
        void Tick(int seconds, bool fallen = false) => election.Advance(S(seconds), S(seconds), false, fallen,
            candidates, c => c != candidates[4], count =>
            {
                draws++;
                Assert.That(count, Is.EqualTo(2));
                return 1;
            });

        Tick(5399);
        Assert.That(election.Phase, Is.EqualTo(ElectionPhase.Waiting));
        Tick(5400);
        Assert.That(election.Deadline, Is.EqualTo(S(5700)));
        Tick(5699);
        Assert.That(election.Chosen, Is.Null);
        Tick(5700);
        var chosen = candidates[1];
        Assert.That(election.Chosen, Is.SameAs(chosen));
        Assert.That(election.Charged(chosen), Is.False);
        Tick(6200, true);
        Assert.That(election.Charged(chosen), Is.True);
        Assert.That(election.TryInvoke(candidates[0], () => true), Is.False);
        Assert.That(election.TryInvoke(chosen, () => false), Is.False);
        Assert.That(election.Charged(chosen), Is.True);
        var newBody = new Devotion(chosen.Account, new EntityUid(30), chosen.Patron);
        Assert.That(election.Charged(newBody), Is.False);
        Assert.That(election.TryInvoke(chosen, () => !election.TryInvoke(chosen, () => true)), Is.True);
        Assert.That(election.TryInvoke(chosen, () => true), Is.False);
        chosen.Ended = true;
        candidates.Add(newBody);
        Tick(9999, true);
        Assert.That(election.Chosen, Is.SameAs(chosen));
        Assert.That(draws, Is.EqualTo(1));
    }

    [Test]
    public void EarlyWarningCollapseAndLateWindowRespectDeadlines()
    {
        var e = new DivineElection();
        var c = Volunteer(1, 1, false);
        void At(int time, bool low, bool fall, params Devotion[] people) =>
            e.Advance(S(time), S(time), low, fall, people, _ => true, _ => 0);
        At(20, true, false, c);
        Assert.That(e.Deadline, Is.EqualTo(S(320)));
        At(30, true, true, c);
        Assert.That(e.Deadline, Is.EqualTo(S(120)));
        At(120, true, true, c);
        Assert.That(e.Phase, Is.EqualTo(ElectionPhase.Closed));
        c.Consents = true;
        At(130, true, true, c);
        Assert.That(e.Chosen, Is.Null);

        e = new DivineElection();
        At(60, false, true);
        At(260, false, true, c);
        Assert.That(e.Deadline, Is.EqualTo(S(300)));
        At(300, false, true, c);
        Assert.That(e.Chosen, Is.SameAs(c));

        e = new DivineElection();
        At(60, false, true);
        At(300, false, true, c);
        Assert.That(e.Chosen, Is.Null);
        Assert.That(e.CanConsent(S(300)), Is.False);
        Assert.That(e.Phase, Is.EqualTo(ElectionPhase.Closed));
    }

    [Test]
    public async Task RootBridgeRequiresBothBanksAndDoesNotCreateTiles()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = -4; x <= 2; x++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);
            EntityCoordinates At(int x) => new(map.Grid.Owner, x + 0.5f, 0.5f);
            var west = entities.SpawnEntity("FloorWaterEntityNoSound", At(-2));
            var east = entities.SpawnEntity("FloorWaterEntityNoSound", At(2));
            var outer = new Vector2i(3, 0);
            maps.SetTile(map.Grid.Owner, map.Grid.Comp, outer, Tile.Empty);
            Assert.That(entities.HasComponent<SpeedModifierContactsComponent>(east), Is.True);
            server.System<LastBellsSystem>().GrowBridge(At(0));
            Assert.That(entities.HasComponent<SpeedModifierContactsComponent>(west), Is.False);
            Assert.That(entities.HasComponent<SpeedModifierContactsComponent>(east), Is.True);
            Assert.That(maps.GetTileRef(map.Grid.Owner, map.Grid.Comp, outer).Tile.IsEmpty, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NineVowsHaveSoloRoutesAndCannotRepeatTheirTrial()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var map = await pair.CreateTestMap();
        var bells = server.System<LastBellsSystem>();
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            var transform = server.System<SharedTransformSystem>();
            for (var x = -2; x <= 18; x++)
            for (var y = -2; y <= 2; y++)
                maps.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            var west = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            var east = new EntityCoordinates(map.Grid.Owner, 16.5f, 0.5f);
            var a = entities.SpawnEntity("MedievalNineShrine", west);
            var b = entities.SpawnEntity("MedievalNineShrine", east);
            var grave = entities.SpawnEntity("MedievalVotiveStone", west);
            foreach (var god in Enum.GetValues<Patron>())
            {
                var actor = entities.SpawnEntity("MobHuman", west);
                server.PlayerMan.SetAttachedEntity(session, actor);
                var p = bells.Swear(actor, god)!;
                Assert.That(p, Is.Not.Null, god.ToString());

                void Act(EntityUid site, string id = null, int amount = 1, ShrineAction? rite = null)
                {
                    transform.SetCoordinates(actor, site == a ? west : east);
                    if (p.Load is { } cargo && !server.System<SharedHandsSystem>().IsHolding(actor, cargo.Item))
                        transform.SetCoordinates(cargo.Item, site == a ? west : east);
                    var item = EntityUid.Invalid;
                    if (id != null)
                    {
                        item = entities.SpawnEntity(id, site == a ? west : east);
                        if (entities.HasComponent<StackComponent>(item))
                            server.System<SharedStackSystem>().SetCount(item, amount);
                        Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, item), Is.True, id);
                    }
                    Assert.That(rite is { } action ? bells.MemorialAction(p, site, action) : bells.DoDeed(p, site),
                        Is.True, $"{god} stage {p.Stage} {id}");
                    if (entities.EntityExists(item))
                        entities.DeleteEntity(item);
                }

                void Solve(EntityUid site)
                {
                    transform.SetCoordinates(actor, site == a ? west : east);
                    var before = p.Stage;
                    Assert.That(bells.ResolveSeal(p, site, (ShrineAction) ((int) ShrineAction.SignA + (p.Seal + 1) % 3)), Is.True);
                    Assert.That(p.Stage, Is.EqualTo(before));
                    Assert.That(bells.ResolveSeal(p, site, (ShrineAction) ((int) ShrineAction.SignA + p.Seal)), Is.True);
                }

                switch (god)
                {
                    case Patron.Kreza:
                        Act(a, "MedievalRevent", 2);
                        Assert.That(bells.DoDeed(p, a), Is.False);
                        Act(b);
                        Act(a, "MedievalRope");
                        Act(a, "MedievalRevent", 10);
                        break;
                    case Patron.Terra:
                        Act(a, "MedievalRyeSeeds");
                        Act(b, "MaterialWoodPlank", 2);
                        var bed = p.Crop!.Plot;
                        transform.SetCoordinates(actor, entities.GetComponent<TransformComponent>(bed).Coordinates);
                        entities.GetComponent<PlantHolderComponent>(bed).Harvest = true;
                        Assert.That(server.System<PlantHolderSystem>().DoHarvest(bed, actor), Is.True);
                        Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, p.Crop.Harvest.Keys.First()), Is.True);
                        transform.SetCoordinates(actor, east);
                        Assert.That(bells.HarvestAction(p, b, ShrineAction.SeedFund), Is.True);
                        break;
                    case Patron.Pirks:
                        Act(a, "MedievalIronIngot");
                        Act(b, "MaterialWoodPlank", 2);
                        Act(a, "MedievalCoal");
                        foreach (var hit in PirksTest.Solution(p.Bracket!))
                            Assert.That(bells.StrikeBracket(p, a, hit), Is.True);
                        var metal = entities.SpawnEntity("MedievalIronIngot", west);
                        server.System<SharedStackSystem>().SetCount(metal, 2);
                        Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, metal), Is.True);
                        Assert.That(bells.SmithTrial(p, a, ShrineAction.RepairKits), Is.True);
                        break;
                    case Patron.Soma:
                        Act(a, "MedievalBeeHoneyBandage");
                        Act(b, "MaterialWoodPlank", 2);
                        Act(a);
                        var stretcher = p.Load!.Item;
                        Assert.That(entities.GetComponent<Content.Shared.Item.HeldSpeedModifierComponent>(stretcher).WalkModifier,
                            Is.EqualTo(0.65f));
                        Act(b);
                        Assert.That(p.Load, Is.Null);
                        Assert.That(entities.IsQueuedForDeletion(stretcher), Is.True);
                        break;
                    case Patron.Magnus:
                        foreach (var book in new[] { a, b })
                        {
                            transform.SetCoordinates(actor, book == a ? west : east);
                            var chart = p.Chart!;
                            var index = Array.IndexOf(chart.Choices, chart.Answer);
                            Assert.That(bells.ResolveSeal(p, book,
                                (ShrineAction) ((int) ShrineAction.SignA + index)), Is.True);
                        }
                        Act(a);
                        var topaz = entities.SpawnEntity("MedievalTopaz", west);
                        Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, topaz), Is.True);
                        Assert.That(bells.DedicateLens(p, a, ShrineAction.DelayLens), Is.True);
                        break;
                    case Patron.Morbius:
                        var verbs = new GetVerbsEvent<AlternativeVerb>(actor, grave, null, null, true, true, true, []);
                        entities.EventBus.RaiseLocalEvent(grave, verbs);
                        verbs.Verbs.Single(v => v.Text == Loc.GetString("nine-remember")).Act!();
                        var register = p.Inquiry!;
                        Assert.That(bells.MemorialAction(p, a, ShrineAction.TraceTool), Is.True);
                        Assert.That(bells.MemorialAction(p, a, ShrineAction.TraceSeal), Is.True);
                        Act(a, "MedievalStone", rite: (ShrineAction) ((int) ShrineAction.WriteA +
                            Array.IndexOf(register.Order, register.Person)));
                        Act(a, "MedievalLeather10", rite: ShrineAction.Toll);
                        break;
                    case Patron.Zaigo:
                        Solve(a);
                        Act(b, "MedievalRope");
                        Act(b, "MedievalFoodBreadRye");
                        transform.SetCoordinates(actor, west);
                        transform.SetCoordinates(p.Load!.Item, west);
                        Assert.That(bells.DoDeed(p, a), Is.False);
                        // The live decoy verb and delay are covered in VotiveCargoTest.
                        p.Load.Lured = true;
                        Act(a);
                        break;
                    case Patron.Valtor:
                        Act(a);
                        p.Started -= S(21);
                        bells.TickDeeds();
                        Assert.That(p.Stage, Is.EqualTo(1));
                        Act(b, "MaterialWoodPlank", 2);
                        Act(b);
                        p.Started -= S(13);
                        bells.TickDeeds();
                        Act(a);
                        break;
                    case Patron.Nexar:
                        Act(a, "MedievalFoodBreadRye");
                        Act(b, "MedievalFoodSausageCooked");
                        Solve(b);
                        Act(a, "MedievalFoodBreadRye");
                        break;
                }
                Assert.That(p.Stage, Is.EqualTo(3), god.ToString());
                Assert.That(p.Vow.Passed, Is.True);
                Assert.That(p.Vow.Consents, Is.False);
                Assert.That(bells.DoDeed(p, a), Is.False);
                entities.DeleteEntity(actor);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShrineUsesProfileAndRequiresConfirmationForTrialAndMiracle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var ticker = server.System<GameTicker>();
        var bells = server.System<LastBellsSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var rate = timing.TickRate;
        var session = server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var actor = EntityUid.Invalid;
        LastBellsSystem.Project p = null!;
        var ward = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            ticker.SetGamePreset("MedievalDevelop");
            ticker.StartRound();
            var maps = server.System<SharedMapSystem>();
            var map = maps.CreateMap(out var surface);
            var gravity = entities.EnsureComponent<GravityComponent>(map);
            gravity.Enabled = gravity.Inherent = true;
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.82f;
            moles[(int) Gas.Nitrogen] = 82.1f;
            server.System<AtmosphereSystem>().SetMapAtmosphere(map, false, new GasMixture(moles, Atmospherics.T20C));
            var grid = server.MapMan.CreateGridEntity(surface);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -52; x <= 52; x++)
            for (var y = -26; y <= 26; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            entities.SpawnEntity("MedievalLastBellSite", new EntityCoordinates(grid.Owner, -17.5f, 0.5f));
            entities.SpawnEntity("MedievalLastBellLowland", new EntityCoordinates(grid.Owner, 18.5f, 0.5f));
            ward = entities.SpawnEntity("MedievalBarrierMagic", new EntityCoordinates(grid.Owner, 0.5f, 0.5f));

            entities.SpawnEntity("MedievalRescueSite", new EntityCoordinates(grid.Owner, 0.5f, 18.5f));
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.Projects.Select(x => x.Kind).Distinct().Count(), Is.EqualTo(3));
            p = bells.Projects.Single(x => x.Center.X == 0.5f && x.Center.Y == 18.5f);
            Assert.That(entities.EntityQuery<RescueBoardComponent>().Count(), Is.EqualTo(9));
            actor = entities.SpawnEntity("MobHuman", entities.GetComponent<TransformComponent>(p.Shrine).Coordinates);
            var member = entities.EnsureComponent<ReligionMemberComponent>(actor);
            var manager = server.ResolveDependency<IPrototypeManager>();
            foreach (var god in Enum.GetValues<Patron>())
            {
                var trait = manager.Index<TraitPrototype>($"MedievalReligion{(int) god + 1}");
                member.Religion = ((ReligionMemberComponent) trait.Components["ReligionMember"].Component).Religion;
                Assert.That(bells.FirstPage(actor), Is.EqualTo(god));
            }
            server.PlayerMan.SetAttachedEntity(session, actor);
        });

        await pair.RunTicksSync(12);
        await server.WaitAssertion(() =>
        {
            server.System<SharedInteractionSystem>().UserInteraction(actor, entities.GetComponent<TransformComponent>(p.Shrine).Coordinates, p.Shrine);
        });
        await pair.RunTicksSync(12);
        await Press("nine-bind");
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<VowBearerComponent>(actor), Is.True);
            Assert.That(bells.FirstPage(actor), Is.EqualTo(Patron.Nexar));
        });
        await Press("nine-name-2");
        await Press("nine-change");
        await Press("nine-confirm");
        LastBellsSystem.Pilgrim devotee = null!;
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.FirstPage(actor), Is.EqualTo(Patron.Pirks));
            devotee = bells.CurrentVow(actor)!;
            Assert.That(devotee, Is.Not.Null);
            var neighbour = bells.Projects.First(x => x != p);
            Assert.That(bells.DoDeed(devotee, p.Shrine), Is.False);
            Donate(p, "MedievalIronIngot");
            Assert.That(devotee.Carrying, Is.True);
            Donate(neighbour, "MaterialWoodPlank", 2);
            Donate(p, "MedievalCoal");
            Assert.That(devotee.Stage, Is.EqualTo(1));
            Assert.That(devotee.Bracket, Is.Not.Null);
        });
        await pair.RunTicksSync(rate * 2);
        var strikes = PirksTest.Solution(devotee.Bracket!);
        Assert.That(strikes.Length, Is.InRange(3, 5));
        foreach (var hit in strikes)
        {
            await Press(hit switch
            {
                ShrineAction.StrikeLeft => "nine-strike-left",
                ShrineAction.StrikeCenter => "nine-strike-middle",
                _ => "nine-strike-right",
            });
        }
        await server.WaitAssertion(() =>
        {
            Assert.That(devotee.Stage, Is.EqualTo(2));
            Assert.That(devotee.Blessing, Is.True);
            Assert.That(devotee.Vow.Passed, Is.False);
            Hold("MedievalIronIngot", 2);
        });
        await pair.RunTicksSync(rate * 2);
        await Press("nine-smith-kits");
        await Press("nine-cancel");
        await server.WaitAssertion(() => Assert.That(devotee.Vow.Passed, Is.False));
        await Press("nine-smith-kits");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(devotee.Vow.Passed, Is.True);
            Assert.That(devotee.Vow.Consents, Is.False);
            Assert.That(bells.Swear(actor, Patron.Terra), Is.Null);
            Assert.That(p.Expansion, Is.EqualTo(1));
        });
        await Press("nine-consent");
        await server.WaitAssertion(() =>
        {
            Assert.That(devotee.Vow.Consents, Is.True);
            entities.GetComponent<MagicBarrierComponent>(ward).Stability = 0;
        });
        await pair.RunTicksSync(rate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.Election.Phase, Is.EqualTo(ElectionPhase.Open));
            Assert.That(bells.Election.Chosen, Is.Null);
        });
        await pair.RunTicksSync(rate * 90);
        await server.WaitAssertion(() =>
        {
            Assert.That(bells.Election.Chosen, Is.SameAs(devotee.Vow));
            Assert.That(bells.Election.Charged(devotee.Vow), Is.True);
            Assert.That(server.System<RoundEndSystem>().IsRoundEndRequested(), Is.False);
        });
        await Press("nine-preview");
        await Press("nine-cancel");
        await server.WaitAssertion(() => Assert.That(bells.Election.Charged(devotee.Vow), Is.True));
        await Press("nine-preview");
        await Press("nine-confirm");
        await server.WaitAssertion(() =>
        {
            Assert.That(p.Reinforced, Is.EqualTo(p.Kind != RescueKind.Grove));
            Assert.That(p.Expansion, Is.EqualTo(2));
            Assert.That(bells.Election.Spent, Is.True);
            server.System<MobStateSystem>().ChangeMobState(actor, MobState.Dead);
            Assert.That(devotee.Vow.Ended, Is.True);
            Assert.That(bells.Election.Chosen, Is.SameAs(devotee.Vow));
            Assert.That(p.Reinforced, Is.EqualTo(p.Kind != RescueKind.Grove));
            Assert.That(p.Expansion, Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();

        EntityUid Hold(string id, int count)
        {
            var item = entities.SpawnEntity(id, entities.GetComponent<TransformComponent>(actor).Coordinates);
            if (entities.HasComponent<StackComponent>(item))
                server.System<SharedStackSystem>().SetCount(item, count);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, item), Is.True);
            return item;
        }

        void Donate(LastBellsSystem.Project project, string id, int count = 1)
        {
            server.System<SharedTransformSystem>().SetCoordinates(actor,
                entities.GetComponent<TransformComponent>(project.Shrine).Coordinates);
            var item = Hold(id, count);
            Assert.That(bells.DoDeed(devotee, project.Shrine), Is.True, id);
            entities.DeleteEntity(item);
        }

        Task Press(string label) => PressShrine(pair, label);
    }

    internal static async Task PressShrine(Content.IntegrationTests.Pair.TestPair pair, string label)
    {
        var client = pair.Client;
        var rate = pair.Server.ResolveDependency<IGameTiming>().TickRate;
        Button button = null!;
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<ShrineWindow>().Single();
            var buttons = RescueProjectTest.Buttons(window.Contents).Where(b => !b.Disabled).ToArray();
            var expected = Loc.GetString(label);
            Assert.That(buttons.Select(b => b.Text), Does.Contain(expected), label);
            button = buttons.Single(b => b.Text == expected);
            Assert.That(button.Width, Is.Positive);
        });
        await Click(button);
        await pair.RunTicksSync(rate / 4);

        async Task Click(Button button)
        {
            var point = button.PixelSize / 2;
            var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
            await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down,
                screen, default, point / button.UIScale, point));
            await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Up,
                screen, default, point / button.UIScale, point));
            await pair.RunTicksSync(8);
        }
    }
}
