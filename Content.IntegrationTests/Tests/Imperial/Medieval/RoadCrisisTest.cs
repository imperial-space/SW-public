using System.Collections.Generic;
using System.Linq;
using Content.Client.Imperial.Medieval.LastBells;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.LastBells;
using Content.Server.Imperial.Medieval.Trading;
using Content.Server.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.Atmos;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Imperial.Medieval.LastBells;
using Content.Shared.Imperial.Medieval.Trading;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Stacks;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class RoadCrisisTest
{
    [Test]
    public void OnlyGuildSalesAreMarkedUpAndLimitOrdersKeepTheirCeiling()
    {
        var ask = new TradingMarketOffer { Side = TradingOfferSide.Sell,
            ParticipantKind = TradingParticipantKind.Guild, Price = 40, RoadPercent = 25 };
        var bid = new TradingMarketOffer { Side = TradingOfferSide.Buy,
            ParticipantKind = TradingParticipantKind.Trader, Price = 49, RoadPercent = 25 };
        Assert.That(ask.Quote, Is.EqualTo(50));
        Assert.That(bid.Quote, Is.EqualTo(49));
        Assert.That(TradingSystem.CanMatchOffers(ask, bid), Is.False);
        bid.Price = 50;
        Assert.That(TradingSystem.CanMatchOffers(ask, bid), Is.True);
        ask.Price = 42;
        Assert.That(ask.Quote, Is.EqualTo(53));
        ask.RoadPercent = 0;
        Assert.That(ask.Quote, Is.EqualTo(42));
        ask.RoadPercent = 30;
        ask.ParticipantKind = TradingParticipantKind.Trader;
        Assert.That(ask.Quote, Is.EqualTo(42));
        ask.ParticipantKind = TradingParticipantKind.Guild;
        ask.Price = int.MaxValue;
        Assert.That(ask.Quote, Is.EqualTo(int.MaxValue));
    }

    [Test]
    public void ReserveCanOnlyBeSpentOnceAndUnfilledSharesGoToEachPayer()
    {
        var contract = new RoadContract();
        var merchant = new NetUserId(Guid.NewGuid());
        var treasurer = new NetUserId(Guid.NewGuid());
        var traveller = new NetUserId(Guid.NewGuid());
        var replacement = new NetUserId(Guid.NewGuid());
        var now = TimeSpan.FromSeconds(1);
        var wallet = 90;
        bool Spend(int n)
        {
            if (n > wallet)
                return false;
            wallet -= n;
            return true;
        }

        Assert.That(LastBellsSystem.MaySponsor("MedievalTraderN"), Is.True);
        Assert.That(LastBellsSystem.MaySponsor("MedievalLegionTreasurer"), Is.True);
        Assert.That(LastBellsSystem.MaySponsor("MedievalTraveller"), Is.False);
        Assert.That(contract.Fund(traveller, "A", 2, false, now, true, Spend), Is.False);
        Assert.That(contract.Fund(merchant, "B", 2, true, now, true, Spend), Is.True);
        Assert.That(contract.Fund(treasurer, "C", 0, true, now, true, Spend), Is.True);
        Assert.That(wallet, Is.Zero);
        Assert.That(contract.Fund(treasurer, "C", 0, true, now, true, Spend), Is.False);
        Assert.That(contract.Join(merchant, "B", true, now), Is.False);
        Assert.That(contract.Join(replacement, "D", false, now), Is.False);
        Assert.That(contract.Join(traveller, "A", true, now), Is.True);
        Assert.That(contract.Fund(treasurer, "C", 0, true, now, true, _ => true), Is.False);
        Assert.That(contract.Join(traveller, "A", true, now), Is.False);
        Assert.That(contract.Join(replacement, "D", false, now + TimeSpan.FromSeconds(90)), Is.True);
        Assert.That(contract.ReleaseMissing(now, _ => false), Is.False);
        Assert.That(contract.ReleaseMissing(now + TimeSpan.FromSeconds(89), _ => false), Is.False);
        Assert.That(contract.ReleaseMissing(now + TimeSpan.FromSeconds(90), id => id == traveller), Is.True);
        contract.Crew[traveller].Helped = true;
        var paid = contract.Settle(true);
        Assert.That(paid[traveller], Is.EqualTo(45));
        Assert.That(paid[merchant], Is.EqualTo(30));
        Assert.That(paid[treasurer], Is.EqualTo(15));
        Assert.That(paid.Values.Sum(), Is.EqualTo(90));
        Assert.That(contract.Settle(true), Is.Empty);
        Assert.That(contract.Settle(false), Is.Empty);
        Assert.That(contract.Join(replacement, "D", true, now), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RealDemandStartsTwoCampsAndLossOfSiteOrMarketRefundsContracts(bool replaceMarket)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out var id);
            var grid = server.MapMan.CreateGridEntity(id);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -44; x <= 44; x++)
            for (var y = -44; y <= 44; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var center = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            var ward = entities.SpawnEntity("MedievalBarrierMagic", center);
            var trade = server.System<TradingSystem>();
            Assert.That(trade.CreateMarket(), Is.True);
            var market = trade.RoadMarket!;
            var bells = server.System<LastBellsSystem>();
            bells.ScheduleRoads(ward, 20, new Random(9));
            Assert.That(market.RoadRates, Is.Empty);
            market.GuildPurchases.Add("WheatSeeds");
            bells.ScheduleRoads(ward, 6, new Random(9));
            Assert.That(market.RoadRates.ContainsKey("WheatSeeds"), Is.True);
            Assert.That(entities.AllEntities<RoadSignalComponent>(), Has.Length.EqualTo(2));
            bells.ScheduleRoads(ward, 20, new Random(9));
            Assert.That(entities.AllEntities<RoadSignalComponent>(), Has.Length.EqualTo(4));
            var roads = bells.OpenRoads.ToArray();
            Assert.That(roads, Has.Length.EqualTo(2));
            Assert.That(roads[0].Kind.ID, Is.Not.EqualTo(roads[1].Kind.ID));
            Assert.That(roads[0].Cargo.Count, Is.EqualTo(2));
            var user = new NetUserId(Guid.NewGuid());
            Assert.That(roads[0].Contract.Fund(user, "A", 2, true, TimeSpan.Zero, false, _ => true), Is.True);
            var other = roads[1].Kind.Products.First();
            bells.EndRoad(roads[0], false);
            Assert.That(market.RoadRates.ContainsKey(other), Is.True);
            Assert.That(bells.ReventsDue(user), Is.EqualTo(60));
            Assert.That(roads[1].Contract.Fund(user, "A", 1, true, TimeSpan.Zero, false, _ => true), Is.True);
            if (replaceMarket)
            {
                Assert.That(trade.CreateMarket(), Is.True);
                trade.SetRoadRate([other], 10);
            }
            else
            {
                entities.DeleteEntity(grid.Owner);
                Assert.That(trade.RoadMarket, Is.SameAs(market));
            }
            bells.TickRoad(roads[1]);
            Assert.That(bells.ReventsDue(user), Is.EqualTo(90));
            if (replaceMarket)
                Assert.That(trade.RoadMarket!.RoadRates[other], Is.EqualTo(10));
            else
                Assert.That(market.RoadRates, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CashAndMarkedKillSurviveMenuRefreshAndSettleOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.EntMan;
        var bells = server.System<LastBellsSystem>();
        var market = server.System<TradingSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var session = server.PlayerMan.GetSessionById(client.Session!.UserId);
        EntityUid actor = default, coin = default;
        LastBellsSystem.Blockade b = null!;
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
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
            for (var x = -12; x <= 12; x++)
            for (var y = -8; y <= 8; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var pos = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            actor = entities.SpawnEntity("MobHuman", new EntityCoordinates(grid.Owner, 7.5f, 0.5f));
            var minds = server.System<MindSystem>();
            var mind = minds.CreateMind(null).Owner;
            minds.TransferTo(mind, actor);
            server.System<JobSystem>().MindAddJob(mind, "MedievalTrader");
            server.PlayerMan.SetAttachedEntity(session, actor);
            coin = entities.SpawnEntity("MedievalRevent50", pos);
            Assert.That(server.System<SharedHandsSystem>().TryPickup(actor, coin), Is.True);
            Assert.That(market.RoadMarket, Is.Not.Null);
            b = bells.StartRoad(proto.Index<RoadCrisisPrototype>("K01"), pos, 1)!;
            Assert.That(b, Is.Not.Null);

            var pit = entities.SpawnEntity("MedievalShopHole", pos);
            var account = entities.GetComponent<TradingComponent>(pit);
            account.AccountOwner = mind;
            account.Balance = 10000;
            var marketData = market.RoadMarket!;
            var offer = marketData.Offers.Values.First(o => o.Side == TradingOfferSide.Sell && o.RoadPercent > 0);
            entities.EventBus.RaiseLocalEvent(pit, new TradingBuyOfferMessage(offer.Id, offer.Price) { Actor = actor });
            Assert.That(account.Balance, Is.EqualTo(10000));
            Assert.That(marketData.Offers.ContainsKey(offer.Id), Is.True);
            entities.EventBus.RaiseLocalEvent(pit, new TradingBuyOfferMessage(offer.Id, offer.Quote) { Actor = actor });
            Assert.That(account.Balance, Is.EqualTo(10000 - offer.Quote));
            Assert.That(marketData.Offers.ContainsKey(offer.Id), Is.False);
        });
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => bells.ReadContracts(actor));
        await pair.RunTicksSync(14);

        async Task Press(string text, int times = 1)
        {
            Button button = null!;
            await client.WaitAssertion(() =>
            {
                var root = client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
                var window = root.Children.OfType<RoadWindow>().Single();
                button = RescueProjectTest.Buttons(window.Contents).Single(x => x.Text == text);
                Assert.That(button.PixelSize.X, Is.Positive);
            });
            for (var i = 0; i < times; i++)
            {
                var point = button.PixelSize / 2;
                var screen = new ScreenCoordinates(button.GlobalPixelPosition + point, button.Window!.Id);
                foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                    await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state,
                        screen, default, point / button.UIScale, point));
            }
            await pair.RunTicksSync(timing.TickRate / 2 + 6);
        }

        string pay = "", cancel = "", claim = "", sign = "";
        await client.WaitAssertion(() =>
        {
            pay = Loc.GetString("road-pay", ("n", 1), ("cost", 30));
            cancel = Loc.GetString("road-cancel");
            claim = Loc.GetString("road-claim", ("amount", 30));
            sign = Loc.GetString("road-join", ("amount", 30));
        });
        await Press(pay, 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(b.Contract.Total, Is.EqualTo(30));
            Assert.That(entities.GetComponent<StackComponent>(coin).Count, Is.EqualTo(20));
        });
        await Press(cancel, 2);
        await Press(claim);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<StackComponent>(coin).Count, Is.EqualTo(50));
            Assert.That(b.Contract.Fund(new NetUserId(Guid.NewGuid()), "A", 1, true,
                timing.CurTime, false, _ => true), Is.True);
            b.Revision++;
            bells.ReadContracts(actor);
        });
        await pair.RunTicksSync(14);
        await Press(sign);
        await server.WaitAssertion(() =>
        {
            Assert.That(b.Contract.Crew.ContainsKey(session.UserId), Is.True);
            b.Wake = timing.CurTime - TimeSpan.FromSeconds(1);
            bells.TickRoad(b);
            var first = b.Enemies.Single();
            server.System<MobStateSystem>().ChangeMobState(first, MobState.Dead);
            Assert.That(b.Contract.Crew[session.UserId].Helped, Is.False);
            Assert.That(market.RoadMarket!.RoadRates, Is.Not.Empty);
            b.NextWave = default;
            bells.TickRoad(b);
            server.System<DamageableSystem>().TryChangeDamage(b.Enemies.Single(),
                new DamageSpecifier(proto.Index<DamageTypePrototype>("Blunt"), 1000), true, origin: actor);
            Assert.That(b.Contract.Crew[session.UserId].Helped, Is.True);
            Assert.That(b.Kills, Is.EqualTo(2));
            Assert.That(market.RoadMarket.RoadRates, Is.Empty);
            bells.EndRoad(b, true);
            bells.ReadContracts(actor);
        });
        await pair.RunTicksSync(14);
        await Press(claim);
        await client.WaitAssertion(() => client.EntMan.RaisePredictiveEvent(new RoadCommand(0, 0, RoadAction.Claim)));
        await pair.RunTicksSync(16);
        await server.WaitAssertion(() => Assert.That(entities.GetComponent<StackComponent>(coin).Count, Is.EqualTo(80)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AllTenCampsRequireTheirOwnTargetsAndRestoreLiveGuildPrices()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            maps.CreateMap(out var id);
            var grid = server.MapMan.CreateGridEntity(id);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -8; x <= 8; x++)
            for (var y = -8; y <= 8; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
            maps.SetTiles(grid.Owner, grid.Comp, tiles);
            var pos = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            var trade = server.System<TradingSystem>();
            Assert.That(trade.CreateMarket(), Is.True);
            var market = trade.RoadMarket!;
            var bells = server.System<LastBellsSystem>();
            var proto = server.ResolveDependency<IPrototypeManager>();
            var kinds = proto.EnumeratePrototypes<RoadCrisisPrototype>().ToArray();
            Assert.That(kinds.Length, Is.EqualTo(10));
            var mobs = server.System<MobStateSystem>();
            var products = new HashSet<EntProtoId>();
            foreach (var kind in kinds)
            {
                foreach (var product in kind.Products)
                {
                    Assert.That(products.Add(product), Is.True, product.Id);
                    Assert.That(market.CommonCommodities.ContainsKey(product), Is.True, product.Id);
                }
                var offer = market.Offers.Values.First(o => kind.Products.Contains(o.Product) && o.Side == TradingOfferSide.Sell);
                var price = offer.Price;
                var road = bells.StartRoad(kind, pos, 20)!;
                Assert.That(road, Is.Not.Null, kind.ID);
                Assert.That(bells.StartRoad(kind, pos, 20), Is.Null);
                Assert.That(offer.Quote, Is.GreaterThan(price));
                trade.SetRoadRate(kind.Products, kind.Percent);
                Assert.That(offer.Quote, Is.EqualTo((price * (100 + kind.Percent) + 99) / 100));
                road.Prepared = true;
                road.Wake = TimeSpan.FromTicks(-1);
                bells.TickRoad(road);
                Assert.That(road.Enemies, Is.Not.Empty);
                var unrelated = entities.SpawnEntity(kind.Enemy, pos);
                mobs.ChangeMobState(unrelated, MobState.Dead);
                Assert.That(road.Kills, Is.Zero);
                entities.DeleteEntity(unrelated);
                var lost = road.Enemies.First();
                entities.DeleteEntity(lost);
                road.NextWave = default;
                bells.TickRoad(road);
                Assert.That(road.Kills, Is.Zero);
                for (var wave = 0; wave < 6 && road.Kills < road.Count; wave++)
                {
                    foreach (var enemy in road.Enemies.ToArray())
                    {
                        mobs.ChangeMobState(enemy, MobState.Dead);
                        entities.DeleteEntity(enemy);
                    }
                    if (road.Kills == road.Count)
                        break;
                    road.NextWave = default;
                    bells.TickRoad(road);
                }
                Assert.That(road.Kills, Is.EqualTo(road.Count), kind.ID);
                Assert.That(offer.Quote, Is.EqualTo(price));
                Assert.That(market.RoadRates, Is.Empty);
                Assert.That(bells.StartRoad(kind, pos, 1), Is.Null);
            }
        });
        await pair.CleanReturnAsync();
    }
}
