#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Server.Administration.Systems;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Imperial.Medieval.SpeakWithDead;
using Content.Server.Mind;
using Content.Server.Speech.Components;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.Illitid;
using Content.Shared.Imperial.Medieval.Language;
using Content.Shared.Imperial.Medieval.SpeakWithDead;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Religion.Components;
using Content.Shared.Roles;
using Content.Shared.Speech.Muting;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
[NonParallelizable]
public sealed class SpeakWithDeadTest
{
    private static readonly EntProtoId AmuletProtoId = "MedievalAmuletSpeakWithDead";
    private static readonly EntProtoId ActionProtoId = "SpeakWithDeadAction";
    private static readonly ProtoId<StartingGearPrototype> LeaderGearProtoId = "MedievalCollegiumLeaderGear";
    private static readonly ProtoId<DamageTypePrototype> BluntDamageType = "Blunt";
    private static readonly ProtoId<DamageTypePrototype> HeatDamageType = "Heat";
    private static readonly ProtoId<SpeakWithDeadAnimalSpeechPrototype> CrabSpeechProto = "MedievalMobCrab";
    private static readonly ProtoId<SpeakWithDeadAnimalSpeechPrototype> DevilCrabSpeechProto = "MedievalMobCrabDevil";
    private static readonly ProtoId<SpeakWithDeadAnimalSpeechPrototype> AnglerSpeechProto = "MedievalMobAngler";

    private sealed class Context
    {
        public TestPair Pair = default!;
        public IServerEntityManager EntMan = default!;
        public IPrototypeManager Proto = default!;
        public MindSystem Mind = default!;
        public ChatSystem Chat = default!;
        public SpeakWithDeadSystem SpeakWithDead = default!;
        public SpeakWithDeadChatCaptureSystem Capture = default!;
        public ICommonSession Session = default!;
        public EntityUid Caster;
        public EntityUid Victim;
        public EntityUid VictimMind;
        public EntityUid Action;
    }

    private static IDictionary DialogMap(SpeakWithDeadSystem sys) =>
        (IDictionary) typeof(SpeakWithDeadSystem)
            .GetField("_dialogs", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(sys)!;

    private static IDictionary GhostMap(SpeakWithDeadSystem sys) =>
        (IDictionary) typeof(SpeakWithDeadSystem)
            .GetField("_ghostDialogs", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(sys)!;

    private static T Field<T>(object target, string name) =>
        (T) target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .GetValue(target)!;

    private static void SetField(object target, string name, object? value) =>
        target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(target, value);

    private static async Task<Context> Setup(
        bool victimIsPlayer = true,
        bool useElfLanguage = true,
        string victimProto = "MobHuman")
    {
        var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IServerEntityManager>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var playerMan = server.ResolveDependency<IPlayerManager>();
        var mindSys = entMan.System<MindSystem>();
        var inventory = entMan.System<InventorySystem>();
        var map = await pair.CreateTestMap();

        var ctx = new Context
        {
            Pair = pair,
            EntMan = entMan,
            Proto = proto,
            Mind = mindSys,
            Chat = entMan.System<ChatSystem>(),
            SpeakWithDead = entMan.System<SpeakWithDeadSystem>(),
            Capture = server.System<SpeakWithDeadChatCaptureSystem>(),
            Session = playerMan.Sessions.Single(),
        };

        await server.WaitAssertion(() =>
        {
            ctx.Caster = entMan.SpawnEntity("MobHuman", map.GridCoords);
            ctx.Victim = entMan.SpawnEntity(victimProto, map.GridCoords);
            var amulet = entMan.SpawnEntity("MedievalAmuletSpeakWithDead", map.GridCoords);
            entMan.System<MetaDataSystem>().SetEntityName(ctx.Caster, "Archmage Test (MK-42)");
            entMan.System<MetaDataSystem>().SetEntityName(ctx.Victim, "Victim Test");

            // Заклинатель — отдельная сущность с ActorComponent, использующая тот же сеанс для логов/подсказок.
            var casterActor = entMan.EnsureComponent<ActorComponent>(ctx.Caster);
            typeof(ActorComponent)
                .GetProperty(nameof(ActorComponent.PlayerSession))!
                .SetValue(casterActor, ctx.Session);

            if (victimIsPlayer)
            {
                ctx.VictimMind = mindSys.CreateMind(ctx.Session.UserId, "Victim Test");
                mindSys.TransferTo(ctx.VictimMind, ctx.Victim);
            }

            if (victimProto == "MobHuman")
                Assert.That(entMan.HasComponent<SpeakWithDeadComponent>(ctx.Victim), Is.True);

            if (useElfLanguage)
            {
                var speaker = entMan.GetComponent<LanguageSpeakerComponent>(ctx.Victim);
                speaker.Languages.Clear();
                speaker.Languages["Elf"] = LanguageKnowledge.Speak;
                speaker.CurrentLanguage = "Elf";
            }

            Assert.That(inventory.TryEquip(ctx.Caster, amulet, "ears", true, true), Is.True);
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var actions = entMan.System<SharedActionsSystem>();
            var found = actions.GetActions(ctx.Caster)
                .Where(a => entMan.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "SpeakWithDeadAction")
                .ToList();
            Assert.That(found, Is.Not.Empty, "Amulet did not grant SpeakWithDeadAction when worn in ears slot.");
            ctx.Action = found[0].Owner;
        });

        return ctx;
    }

    private static async Task KillVictim(Context ctx, bool hostile = true, string damageType = "Blunt")
    {
        var server = ctx.Pair.Server;
        await server.WaitAssertion(() =>
        {
            // У гуманоидов при спавне висит 45-секундная защита от урона — снимаем её для теста.
            if (ctx.EntMan.HasComponent<ShieldOnStartupComponent>(ctx.Victim))
                ctx.EntMan.RemoveComponent<ShieldOnStartupComponent>(ctx.Victim);

            var damage = new DamageSpecifier(ctx.Proto.Index<DamageTypePrototype>(damageType), 300);
            var damageable = ctx.EntMan.GetComponent<DamageableComponent>(ctx.Victim);
            Assert.That(damageable.Damage.DamageDict.ContainsKey(damageType), Is.True,
                $"Victim has no {damageType} damage entry: " + string.Join(", ", damageable.Damage.DamageDict.Keys));
            var delta = ctx.EntMan.System<DamageableSystem>().TryChangeDamage(
                ctx.Victim,
                damage,
                origin: hostile ? ctx.Caster : null);
            Assert.That(delta, Is.Not.Null, "TryChangeDamage returned null");
            Assert.That(delta!.AnyPositive(), Is.True, $"TryChangeDamage delta is empty: {delta}");
        });
        await ctx.Pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(ctx.EntMan.System<MobStateSystem>().IsDead(ctx.Victim), Is.True,
                "Victim is not dead after lethal damage: " +
                $"state={ctx.EntMan.GetComponent<MobStateComponent>(ctx.Victim).CurrentState}, " +
                $"damage={ctx.EntMan.GetComponent<DamageableComponent>(ctx.Victim).TotalDamage}");
        });
    }

    private static async Task MakeVictimGhost(Context ctx)
    {
        var server = ctx.Pair.Server;
        await server.WaitAssertion(() =>
        {
            var ghost = ctx.EntMan.SpawnEntity(GameTicker.ObserverPrototypeName, MapCoordinates.Nullspace);
            ctx.Mind.Visit(ctx.VictimMind, ghost);
        });
        await ctx.Pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(ctx.Session.AttachedEntity, Is.Not.Null);
            Assert.That(ctx.EntMan.HasComponent<GhostComponent>(ctx.Session.AttachedEntity!.Value), Is.True);
        });
    }

    private static async Task Cast(Context ctx)
    {
        var server = ctx.Pair.Server;
        await server.WaitAssertion(() =>
        {
            var actions = ctx.EntMan.System<SharedActionsSystem>();
            var actionComp = ctx.EntMan.GetComponent<ActionComponent>(ctx.Action);
            actions.PerformAction(
                ctx.Caster,
                (ctx.Action, actionComp),
                new SpeakWithDeadActionEvent { Target = ctx.Victim });
        });
        await ctx.Pair.RunTicksSync(2);
    }

    private static async Task Ask(Context ctx, string question)
    {
        var server = ctx.Pair.Server;
        await server.WaitAssertion(() =>
        {
            ctx.Chat.TrySendInGameICMessage(
                ctx.Caster,
                question,
                InGameICChatType.Speak,
                ChatTransmitRange.Normal);
        });
        await ctx.Pair.RunTicksSync(2);
    }

    private static async Task GhostPanelAnswer(Context ctx, string message)
    {
        var server = ctx.Pair.Server;
        await server.WaitAssertion(() =>
        {
            var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
            var eui = Field<SpeakWithDeadGhostEui?>(dialog, "GhostEui");
            Assert.That(eui, Is.Not.Null, "Ghost panel was not opened.");
            eui!.HandleMessage(new SpeakWithDeadAnswerMessage(message));
        });
        await ctx.Pair.RunTicksSync(2);
    }

    [Test]
    public async Task AmuletIsGivenToArchmageAndHasTenMinuteCooldown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            Assert.That(proto.HasIndex(AmuletProtoId), Is.True);
            var gear = proto.Index(LeaderGearProtoId);
            Assert.That(gear.Equipment.TryGetValue("ears", out var ears), Is.True);
            Assert.That(ears.Id, Is.EqualTo("MedievalAmuletSpeakWithDead"));

            var amuletProto = proto.Index(AmuletProtoId);
            Assert.That(amuletProto.TryGetComponent<SpeakWithDeadAmuletComponent>(out _, factory), Is.True);
            Assert.That(amuletProto.TryGetComponent<ActionGrantComponent>(out var grant, factory), Is.True);
            Assert.That(grant!.Actions, Does.Contain("SpeakWithDeadAction"));

            var actionProto = proto.Index(ActionProtoId);
            Assert.That(actionProto.TryGetComponent<ActionComponent>(out var action, factory), Is.True);
            Assert.That(action!.UseDelay, Is.EqualTo(TimeSpan.FromSeconds(600)));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GhostAnswerTimeoutRespawnAndReviveFlow()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup();
            await KillVictim(ctx);

            var server = ctx.Pair.Server;
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.DeadName, Is.EqualTo("Victim Test"));
                Assert.That(memory.KillerUserId, Is.EqualTo(ctx.Session.UserId));
                Assert.That(memory.KillerName, Is.EqualTo("Archmage Test"));
                Assert.That(memory.PlayerUserId, Is.EqualTo(ctx.Session.UserId));
                Assert.That(memory.Language, Is.EqualTo("Elf"));
                Assert.That(memory.MindOriginalEntity, Is.Not.Null);
            });

            await MakeVictimGhost(ctx);
            await Cast(ctx);

            await server.WaitAssertion(() =>
            {
                var dialogs = DialogMap(ctx.SpeakWithDead);
                Assert.That(dialogs.Contains(ctx.Victim), Is.True, "Cast did not start a dialog.");
                var dialog = dialogs[ctx.Victim]!;
                Assert.That(Field<int>(dialog, "QuestionsLeft"), Is.EqualTo(5));

                var actionComp = ctx.EntMan.GetComponent<ActionComponent>(ctx.Action);
                Assert.That(actionComp.Cooldown, Is.Not.Null, "Spell action did not start cooldown.");
                Assert.That(actionComp.Cooldown!.Value.End - actionComp.Cooldown.Value.Start, Is.EqualTo(TimeSpan.FromSeconds(600)));
            });

            // 1) Вопрос уходит призраку.
            await Ask(ctx, "Кто тебя убил?");
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<bool>(dialog, "WaitingForGhost"), Is.True);
                Assert.That(Field<SpeakWithDeadGhostEui?>(dialog, "GhostEui"), Is.Not.Null, "Ghost panel was not opened.");
                Assert.That(GhostMap(ctx.SpeakWithDead).Contains(ctx.Session.UserId), Is.True);
            });

            // 2) Призрак отвечает через панельку — ответ звучит устами трупа.
            ctx.Capture.Spoken.Clear();
            await GhostPanelAnswer(ctx, "Меня убил архимаг!");
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<bool>(dialog, "WaitingForGhost"), Is.False);
                Assert.That(Field<int>(dialog, "QuestionsLeft"), Is.EqualTo(4));
                Assert.That(GhostMap(ctx.SpeakWithDead).Contains(ctx.Session.UserId), Is.False);

                var corpseSpeech = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim);
                Assert.That(corpseSpeech.Message, Does.Contain("Меня убил архимаг!"));
                Assert.That(corpseSpeech.Language, Is.EqualTo("Elf"));

                // Заклинатель не знает эльфийского — значит, в чате он услышит искажённую речь.
                var languages = ctx.EntMan.System<Content.Server.Imperial.Medieval.Language.LanguageSystem>();
                Assert.That(languages.CanUnderstand(ctx.Caster, corpseSpeech.Language), Is.False);
            });

            // 3) Таймаут призрака: за него отвечает оракул, а призрак получает уведомление в dead-chat.
            await Ask(ctx, "Что случилось?");
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<bool>(dialog, "WaitingForGhost"), Is.True);
                SetField(dialog, "GhostDeadline", server.ResolveDependency<IGameTiming>().CurTime - TimeSpan.FromSeconds(1));
            });
            await ctx.Pair.RunTicksSync(2);
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<bool>(dialog, "WaitingForGhost"), Is.False);
                Assert.That(Field<int>(dialog, "QuestionsLeft"), Is.EqualTo(3));
                Assert.That(GhostMap(ctx.SpeakWithDead).Contains(ctx.Session.UserId), Is.False);
                Assert.That(ctx.Capture.Spoken.Any(s => s.Source == ctx.Victim), Is.True, "Oracle did not speak through the corpse.");
            });

            // 4) Игрок возродился в новом теле (как в MedievalReviveSystem) — призрака больше нет, отвечает оракул.
            await server.WaitAssertion(() =>
            {
                if (ctx.Session.AttachedEntity is { } oldGhost)
                    ctx.EntMan.DeleteEntity(oldGhost);

                ctx.Mind.WipeMind(ctx.Session);
                var newMind = ctx.Mind.CreateMind(ctx.Session.UserId, "Reborn");
                var newMob = ctx.EntMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
                ctx.Mind.TransferTo(newMind, newMob);
            });
            await ctx.Pair.RunTicksSync(2);
            await Ask(ctx, "Кто ты?");
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<bool>(dialog, "WaitingForGhost"), Is.False);
                Assert.That(Field<int>(dialog, "QuestionsLeft"), Is.EqualTo(2));
                Assert.That(GhostMap(ctx.SpeakWithDead).Contains(ctx.Session.UserId), Is.False);
            });

            // 5) Труп воскресили — активный диалог закрывается.
            await server.WaitAssertion(() =>
            {
                ctx.EntMan.System<RejuvenateSystem>().PerformRejuvenate(ctx.Victim);
            });
            await ctx.Pair.RunTicksSync(2);
            await server.WaitAssertion(() =>
            {
                Assert.That(ctx.EntMan.System<MobStateSystem>().IsDead(ctx.Victim), Is.False);
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False, "Dialog was not closed after the corpse was revived.");
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task FiveQuestionsEndDialog()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            await KillVictim(ctx);
            await Cast(ctx);

            for (var i = 0; i < 5; i++)
            {
                await Ask(ctx, $"Вопрос номер {i + 1}");
            }

            await ctx.Pair.Server.WaitAssertion(() =>
            {
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False, "Dialog should end after five questions.");
                var corpseSpeech = ctx.Capture.Spoken.Where(s => s.Source == ctx.Victim).ToList();
                Assert.That(corpseSpeech.Count, Is.EqualTo(5), "Oracle should answer every question.");
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task SpeechDefectsCancelCast()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            await KillVictim(ctx);

            await ctx.Pair.Server.WaitAssertion(() =>
            {
                // Немой заклинатель.
                ctx.EntMan.EnsureComponent<MutedComponent>(ctx.Caster);
                PerformCast(ctx);
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False, "Muted caster should not cast.");
                Assert.That(ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown, Is.Null, "Failed cast should not start cooldown.");
                ctx.EntMan.RemoveComponent<MutedComponent>(ctx.Caster);

                // Немой труп.
                ctx.EntMan.EnsureComponent<MutedComponent>(ctx.Victim);
                PerformCast(ctx);
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False, "Muted corpse should not answer.");
                ctx.EntMan.RemoveComponent<MutedComponent>(ctx.Victim);

                // Иллитид в роли трупа.
                ctx.EntMan.EnsureComponent<IllitidComponent>(ctx.Victim);
                PerformCast(ctx);
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False, "Illitid corpse should not answer.");
                ctx.EntMan.RemoveComponent<IllitidComponent>(ctx.Victim);

                // Акценты (шепелявость, заикание) не должны отменять заклинание.
                ctx.EntMan.EnsureComponent<FrontalLispComponent>(ctx.Caster);
                ctx.EntMan.EnsureComponent<StutteringAccentComponent>(ctx.Caster);
                ctx.EntMan.EnsureComponent<FrontalLispComponent>(ctx.Victim);
                ctx.EntMan.EnsureComponent<StutteringAccentComponent>(ctx.Victim);
                PerformCast(ctx);
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.True,
                    "Lisp and stuttering accents should not cancel the spell.");
            });
            await ctx.Pair.RunTicksSync(2);
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task AnimalCorpseAnswersWithSounds()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false, victimProto: "MobCat");
            await KillVictim(ctx);
            await Cast(ctx);

            var server = ctx.Pair.Server;
            await server.WaitAssertion(() =>
            {
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.True, "Animal corpse should accept the spell.");
                Assert.That(ctx.Proto.HasIndex(CrabSpeechProto), Is.True);
                Assert.That(ctx.Proto.HasIndex(DevilCrabSpeechProto), Is.True);
                Assert.That(ctx.Proto.HasIndex(AnglerSpeechProto), Is.True);
            });

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "Кто тебя убил?");

            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<int>(dialog, "QuestionsLeft"), Is.EqualTo(4));
                Assert.That(Field<bool>(dialog, "WaitingForGhost"), Is.False);
                Assert.That(GhostMap(ctx.SpeakWithDead).Count, Is.EqualTo(0));
                Assert.That(ctx.Capture.Spoken.All(s => s.Source != ctx.Victim), Is.True,
                    "Animal corpse should answer with an emote (sound), not human speech.");
            });

            // Дракон должен отвечать как обычный человек, а не как животное.
            await server.WaitAssertion(() =>
            {
                var coords = ctx.EntMan.GetComponent<TransformComponent>(ctx.Victim).Coordinates;
                var dragon = ctx.EntMan.SpawnEntity("MobDragonDungeon", coords);
                ctx.EntMan.System<MetaDataSystem>().SetEntityName(dragon, "Dragon Test");
                ctx.Victim = dragon;
            });
            await ctx.Pair.RunTicksSync(2);

            await server.WaitAssertion(() =>
            {
                Assert.That(ctx.EntMan.HasComponent<SpeakWithDeadComponent>(ctx.Victim), Is.True,
                    "Dragon should get a memory snapshot on spawn.");
            });

            await KillVictim(ctx, hostile: false);
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.LastDamageTypes, Does.Contain("Blunt"));
                ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown = null;
            });
            await Cast(ctx);

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "От какого оружия ты погиб?");
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new[]
                {
                    "speak-with-dead-oracle-blunt-1",
                    "speak-with-dead-oracle-blunt-2",
                }.Select(k => Loc.GetString(k, ("gender", memory.Gender))).ToList();
                Assert.That(expected, Does.Contain(answer), "Dragon oracle answer should use human oracle.");
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task OracleAnswersAgeGodAndDeathCause()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            var server = ctx.Pair.Server;

            await server.WaitAssertion(() =>
            {
                var appearance = ctx.EntMan.GetComponent<HumanoidAppearanceComponent>(ctx.Victim);
                appearance.Age = 42;
                appearance.Sex = Sex.Female;
                ctx.EntMan.EnsureComponent<ReligionMemberComponent>(ctx.Victim).Religion = "Терра";
            });

            // Убиваем стихийным уроном без убийцы, чтобы оракул отвечал правдиво.
            await server.WaitAssertion(() =>
            {
                ctx.EntMan.RemoveComponent<ShieldOnStartupComponent>(ctx.Victim);
                var damage = new DamageSpecifier(ctx.Proto.Index(HeatDamageType), 300);
                ctx.EntMan.System<DamageableSystem>().TryChangeDamage(ctx.Victim, damage);
            });
            await ctx.Pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(ctx.EntMan.System<MobStateSystem>().IsDead(ctx.Victim), Is.True);
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.Age, Is.EqualTo(42));
                Assert.That(memory.Religion, Is.EqualTo("Терра"));
                Assert.That(memory.KillerName, Is.Null);
                Assert.That(memory.LastDamageTypes, Does.Contain("Heat"));
            });

            await Cast(ctx);

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "Сколько тебе лет?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("42"));
            });

            await Ask(ctx, "В какого бога ты веришь?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var femaleGodAnswers = new[]
                {
                    "speak-with-dead-oracle-god-1",
                    "speak-with-dead-oracle-god-2",
                    "speak-with-dead-oracle-god-3",
                }.Select(k => Loc.GetString(k, ("gender", "female"), ("god", "Терра"))).ToList();
                Assert.That(femaleGodAnswers, Does.Contain(answer));
            });

            await Ask(ctx, "От какого оружия ты погиб?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var fireAnswers = new[]
                {
                    "speak-with-dead-oracle-fire-1",
                    "speak-with-dead-oracle-fire-2",
                    "speak-with-dead-oracle-fire-3",
                }.Select(k => Loc.GetString(k, ("gender", "female"))).ToList();
                Assert.That(fireAnswers, Does.Contain(answer));
            });

            // Проверяем русские окончания явно, переключив локаль сервера на ru-RU.
            await server.WaitAssertion(() =>
            {
                var loc = server.ResolveDependency<ILocalizationManager>();
                var previous = loc.DefaultCulture;
                try
                {
                    var ru = new CultureInfo("ru-RU");
                    if (!loc.HasCulture(ru))
                        loc.LoadCulture(ru);
                    loc.DefaultCulture = ru;

                    var female = loc.GetString("speak-with-dead-oracle-god-2", ("gender", "female"), ("god", "Терра"));
                    var male = loc.GetString("speak-with-dead-oracle-god-2", ("gender", "male"), ("god", "Терра"));
                    Assert.That(female, Does.Contain("молилась"));
                    Assert.That(male, Does.Contain("молился"));
                    Assert.That(female, Is.Not.EqualTo(male));

                    var killedFemale = loc.GetString("speak-with-dead-oracle-killer-1", ("gender", "female"), ("killer", "Иван"));
                    var killedMale = loc.GetString("speak-with-dead-oracle-killer-1", ("gender", "male"), ("killer", "Иван"));
                    Assert.That(killedFemale, Is.EqualTo(killedMale), "Killer phrase should not depend on killer gender.");
                }
                finally
                {
                    if (previous != null)
                        loc.DefaultCulture = previous;
                }
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task LifeLogCustomFactAndWhisperWork()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            var server = ctx.Pair.Server;
            var consoleHost = server.ResolveDependency<IConsoleHost>();

            // Реплика при жизни попадает в журнал.
            await server.WaitAssertion(() =>
            {
                ctx.Chat.TrySendInGameICMessage(ctx.Victim, "Я спрятал ключ под старым дубом.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            });
            await ctx.Pair.RunTicksSync(2);

            var victimNet = string.Empty;
            var casterNet = string.Empty;
            await server.WaitAssertion(() =>
            {
                victimNet = ctx.EntMan.GetNetEntity(ctx.Victim).Id.ToString();
                casterNet = ctx.EntMan.GetNetEntity(ctx.Caster).Id.ToString();
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.LifeLog, Does.Contain("Я спрятал ключ под старым дубом."));

                // Задаём факт админ-командой.
                var shell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_facts"].Execute(shell, string.Empty,
                    new[] { victimNet, "add", "пароль", "Пароль", "от", "сундука", "—", "Тёмная", "луна." });
                Assert.That(shell.Errors, Is.Empty, string.Join("\n", shell.Errors));

                var knowledge = ctx.EntMan.GetComponent<SpeakWithDeadKnowledgeComponent>(ctx.Victim);
                Assert.That(knowledge.Facts, Has.Count.EqualTo(1));
                Assert.That(knowledge.Facts[0].Keywords, Does.Contain("пароль"));
                Assert.That(knowledge.Facts[0].RevealToEnemies, Is.False);

                var listShell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_facts"].Execute(listShell, string.Empty, new[] { victimNet, "list" });
                Assert.That(listShell.Errors, Is.Empty);
                Assert.That(string.Join("\n", listShell.Lines), Does.Contain("пароль"));
            });

            await KillVictim(ctx, hostile: false);
            await Cast(ctx);

            await server.WaitAssertion(() =>
            {
                // Снимок памяти и сброс КД доступны через админ-команды.
                var memoryShell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_memory"].Execute(memoryShell, string.Empty, new[] { victimNet });
                Assert.That(memoryShell.Errors, Is.Empty);
                var memoryOutput = string.Join("\n", memoryShell.Lines);
                Assert.That(memoryOutput, Does.Contain("Victim Test"));
                Assert.That(memoryOutput, Does.Contain("LifeLog"));
                Assert.That(memoryOutput, Does.Contain("пароль"));

                Assert.That(ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown, Is.Not.Null);
                var cdShell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_resetcooldown"].Execute(cdShell, string.Empty, new[] { casterNet });
                Assert.That(cdShell.Errors, Is.Empty);
                Assert.That(ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown, Is.Null);

                // Включаем тестовый режим: оракул отвечает сразу и не тратит вопросы.
                var testShell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_testmode"].Execute(testShell, string.Empty, new[] { victimNet, "on" });
                Assert.That(testShell.Errors, Is.Empty);
                Assert.That(ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim).TestAnswerMode, Is.True);
            });

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "Что ты знаешь о ключе?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("дуб"));
            });

            await Ask(ctx, "Какой пароль?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("Тёмная луна"));
            });

            // Чистим факты админ-командой.
            await server.WaitAssertion(() =>
            {
                var shell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_facts"].Execute(shell, string.Empty, new[] { victimNet, "clear" });
                Assert.That(shell.Errors, Is.Empty);
                Assert.That(ctx.EntMan.GetComponent<SpeakWithDeadKnowledgeComponent>(ctx.Victim).Facts, Is.Empty);
            });

            // Вопросы «для любопытства» и случайные да/нет.
            async Task AssertAnswerIn(params string[] keys)
            {
                await server.WaitAssertion(() =>
                {
                    var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                    var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                    var expected = keys.Select(k => Loc.GetString(k, ("gender", memory.Gender))).ToList();
                    Assert.That(expected, Does.Contain(answer));
                });
            }

            await Ask(ctx, "Если бы ты мог предупредить нас об одном, о чём бы ты предупредил?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-warning-1",
                "speak-with-dead-oracle-warning-2",
                "speak-with-dead-oracle-warning-3",
                "speak-with-dead-oracle-warning-4",
                "speak-with-dead-oracle-warning-5",
                "speak-with-dead-oracle-warning-6");

            await Ask(ctx, "Почему ты оказался в этом месте?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-why-here-1",
                "speak-with-dead-oracle-why-here-2",
                "speak-with-dead-oracle-why-here-3",
                "speak-with-dead-oracle-why-here-4",
                "speak-with-dead-oracle-why-here-5");

            await Ask(ctx, "Кто твой главный враг среди живых?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-enemy-1",
                "speak-with-dead-oracle-enemy-2",
                "speak-with-dead-oracle-enemy-3",
                "speak-with-dead-oracle-enemy-4",
                "speak-with-dead-oracle-enemy-5",
                "speak-with-dead-oracle-enemy-6",
                "speak-with-dead-oracle-enemy-7");

            await Ask(ctx, "Какое твоё любимое животное?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-favorite-animal-1",
                "speak-with-dead-oracle-favorite-animal-2",
                "speak-with-dead-oracle-favorite-animal-3",
                "speak-with-dead-oracle-favorite-animal-4",
                "speak-with-dead-oracle-favorite-animal-5",
                "speak-with-dead-oracle-favorite-animal-6");

            await Ask(ctx, "Какой твой любимый цвет?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-favorite-color-1",
                "speak-with-dead-oracle-favorite-color-2",
                "speak-with-dead-oracle-favorite-color-3",
                "speak-with-dead-oracle-favorite-color-4",
                "speak-with-dead-oracle-favorite-color-5",
                "speak-with-dead-oracle-favorite-color-6");

            await Ask(ctx, "Что ты любишь есть?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-favorite-food-1",
                "speak-with-dead-oracle-favorite-food-2",
                "speak-with-dead-oracle-favorite-food-3",
                "speak-with-dead-oracle-favorite-food-4",
                "speak-with-dead-oracle-favorite-food-5");

            await Ask(ctx, "Чем ты любил заниматься?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-hobby-1",
                "speak-with-dead-oracle-hobby-2",
                "speak-with-dead-oracle-hobby-3",
                "speak-with-dead-oracle-hobby-4",
                "speak-with-dead-oracle-hobby-5");

            await Ask(ctx, "Ты любишь котят?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-yes-1",
                "speak-with-dead-oracle-yes-2",
                "speak-with-dead-oracle-no-1",
                "speak-with-dead-oracle-no-2");

            // Арифметика — случайное число.
            await Ask(ctx, "Сколько будет 2+2?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(int.TryParse(answer, out var number), Is.True, $"Math answer should be a number, got: {answer}");
                Assert.That(number, Is.InRange(1, 100));
            });

            // Частые формулировки из чата, которые раньше проваливались в «не знаю».
            await Ask(ctx, "Кому ты служишь?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-faction-unknown-1",
                "speak-with-dead-oracle-faction-unknown-2");

            await Ask(ctx, "Сколько ты уже тут лежишь?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-time-today-1",
                "speak-with-dead-oracle-time-today-2");

            await Ask(ctx, "Что у тебя из вещей?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-items-unknown-1",
                "speak-with-dead-oracle-items-unknown-2");

            await Ask(ctx, "Кто твоя мать?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-family-1",
                "speak-with-dead-oracle-family-2",
                "speak-with-dead-oracle-family-3",
                "speak-with-dead-oracle-family-4",
                "speak-with-dead-oracle-family-5",
                "speak-with-dead-oracle-family-6",
                "speak-with-dead-oracle-family-7");

            await Ask(ctx, "Как выглядит напавший?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-attacker-unknown-1",
                "speak-with-dead-oracle-attacker-unknown-2",
                "speak-with-dead-oracle-attacker-unknown-3");

            await Ask(ctx, "Расскажи про местных монстров");
            await AssertAnswerIn(
                "speak-with-dead-oracle-monsters-1",
                "speak-with-dead-oracle-monsters-2",
                "speak-with-dead-oracle-monsters-3",
                "speak-with-dead-oracle-monsters-4",
                "speak-with-dead-oracle-monsters-5");

            await Ask(ctx, "Когда?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-when-1",
                "speak-with-dead-oracle-when-2",
                "speak-with-dead-oracle-when-3");

            await Ask(ctx, "О чем мечтал?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-regret-generic-1",
                "speak-with-dead-oracle-regret-generic-2",
                "speak-with-dead-oracle-regret-generic-3",
                "speak-with-dead-oracle-regret-generic-4",
                "speak-with-dead-oracle-regret-generic-5");

            await Ask(ctx, "Что ты знаешь обо мне?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-life-1",
                "speak-with-dead-oracle-life-2",
                "speak-with-dead-oracle-life-3",
                "speak-with-dead-oracle-life-4");

            await Ask(ctx, "А что помнишь?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("дуб"));
            });

            // Новые темы для любопытства.
            await Ask(ctx, "Какое твоё любимое оружие?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-favorite-weapon-1",
                "speak-with-dead-oracle-favorite-weapon-2",
                "speak-with-dead-oracle-favorite-weapon-3",
                "speak-with-dead-oracle-favorite-weapon-4",
                "speak-with-dead-oracle-favorite-weapon-5");

            await Ask(ctx, "Расскажи шутку");
            await AssertAnswerIn(
                "speak-with-dead-oracle-joke-1",
                "speak-with-dead-oracle-joke-2",
                "speak-with-dead-oracle-joke-3",
                "speak-with-dead-oracle-joke-4");

            await Ask(ctx, "Спой песню");
            await AssertAnswerIn(
                "speak-with-dead-oracle-song-1",
                "speak-with-dead-oracle-song-2",
                "speak-with-dead-oracle-song-3",
                "speak-with-dead-oracle-song-4");

            await Ask(ctx, "Какой сегодня день?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = Loc.GetString("speak-with-dead-oracle-today-1",
                    ("day", ctx.EntMan.System<CalendarSystem>().CurrentCycle + 1));
                Assert.That(answer, Is.EqualTo(expected));
            });

            await Ask(ctx, "Что ты ел перед смертью?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-last-meal-1",
                "speak-with-dead-oracle-last-meal-2",
                "speak-with-dead-oracle-last-meal-3",
                "speak-with-dead-oracle-last-meal-4");

            await Ask(ctx, "У тебя есть секрет?");
            await AssertAnswerIn(
                "speak-with-dead-oracle-secret-1",
                "speak-with-dead-oracle-secret-2",
                "speak-with-dead-oracle-secret-3",
                "speak-with-dead-oracle-secret-4");

            // Короткие социальные реплики.
            await Ask(ctx, "привет");
            await AssertAnswerIn(
                "speak-with-dead-oracle-greet-1",
                "speak-with-dead-oracle-greet-2",
                "speak-with-dead-oracle-greet-3");

            await Ask(ctx, "пока");
            await AssertAnswerIn(
                "speak-with-dead-oracle-farewell-1",
                "speak-with-dead-oracle-farewell-2",
                "speak-with-dead-oracle-farewell-3",
                "speak-with-dead-oracle-farewell-4");

            await Ask(ctx, "спасибо");
            await AssertAnswerIn(
                "speak-with-dead-oracle-thanks-1",
                "speak-with-dead-oracle-thanks-2",
                "speak-with-dead-oracle-thanks-3");

            await Ask(ctx, "прости");
            await AssertAnswerIn(
                "speak-with-dead-oracle-forgive-1",
                "speak-with-dead-oracle-forgive-2",
                "speak-with-dead-oracle-forgive-3");

            await Ask(ctx, "эй");
            await AssertAnswerIn(
                "speak-with-dead-oracle-attention-1",
                "speak-with-dead-oracle-attention-2",
                "speak-with-dead-oracle-attention-3",
                "speak-with-dead-oracle-attention-4");

            // Вопрос шёпотом — ответ тоже шёпотом.
            ctx.Capture.Spoken.Clear();
            await server.WaitAssertion(() =>
            {
                ctx.Chat.TrySendInGameICMessage(ctx.Caster, "Кто ты?", InGameICChatType.Whisper, ChatTransmitRange.Normal);
            });
            await ctx.Pair.RunTicksSync(2);
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                Assert.That(Field<int>(dialog, "QuestionsLeft"), Is.EqualTo(5), "Test mode should not consume questions.");
                var speech = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim);
                Assert.That(speech.Whisper, Is.True, "Whispered question should get a whispered answer.");
                Assert.That(speech.Message, Is.Not.Empty);
            });

            // Молчание дольше трёх минут: труп засыпает, медальон уходит на КД.
            await server.WaitAssertion(() =>
            {
                var dialog = DialogMap(ctx.SpeakWithDead)[ctx.Victim]!;
                SetField(dialog, "LastActivity",
                    server.ResolveDependency<IGameTiming>().CurTime - TimeSpan.FromMinutes(4));
            });
            await ctx.Pair.RunTicksSync(2);
            await server.WaitAssertion(() =>
            {
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False,
                    "Idle dialog should end after the inactivity timeout.");
                Assert.That(ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown, Is.Not.Null,
                    "Amulet should go on cooldown after an idle timeout.");
            });

            // Сбрасываем КД, заговариваем снова и проверяем снятие медальона.
            await server.WaitAssertion(() =>
            {
                var shell = new TestConsoleShell();
                consoleHost.AvailableCommands["swd_resetcooldown"].Execute(shell, string.Empty, new[] { casterNet });
                Assert.That(shell.Errors, Is.Empty);
            });
            await Cast(ctx);
            await server.WaitAssertion(() =>
            {
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.True);
            });

            // Снятие медальона обрывает разговор и отправляет медальон на КД.
            await server.WaitAssertion(() =>
            {
                var inventory = ctx.EntMan.System<InventorySystem>();
                Assert.That(inventory.TryGetSlotEntity(ctx.Caster, "ears", out var equipped), Is.True);
                var amulet = equipped!.Value;
                Assert.That(inventory.TryUnequip(ctx.Caster, "ears", out var removed), Is.True);
                Assert.That(removed, Is.EqualTo(amulet));
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False,
                    "Removing the amulet should end the dialog.");

                var grant = ctx.EntMan.GetComponent<ActionGrantComponent>(amulet);
                Assert.That(grant.ActionEntities, Is.Not.Empty);
                var actionComp = ctx.EntMan.GetComponent<ActionComponent>(grant.ActionEntities[0]);
                Assert.That(actionComp.Cooldown, Is.Not.Null, "Amulet should go on cooldown when removed during a dialog.");
                Assert.That(actionComp.Cooldown!.Value.End - actionComp.Cooldown.Value.Start,
                    Is.EqualTo(TimeSpan.FromSeconds(600)));
            });

            await server.WaitAssertion(() =>
            {
                Assert.That(Loc.GetString("ent-MedievalAmuletSpeakWithDead"),
                    Is.Not.EqualTo("ent-MedievalAmuletSpeakWithDead"));
                Assert.That(Loc.GetString("ent-SpeakWithDeadAction"),
                    Is.Not.EqualTo("ent-SpeakWithDeadAction"));
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task HostileOracleNamesFalseKiller()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            var server = ctx.Pair.Server;

            await server.WaitAssertion(() =>
            {
                var coords = ctx.EntMan.GetComponent<TransformComponent>(ctx.Victim).Coordinates;
                var witness = ctx.EntMan.SpawnEntity("MobHuman", coords);
                ctx.EntMan.System<MetaDataSystem>().SetEntityName(witness, "Witness Test (MK-7)");
            });

            await KillVictim(ctx);
            await Cast(ctx);

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "Кто тебя убил?");

            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new[]
                {
                    "speak-with-dead-oracle-killer-refuse-1",
                    "speak-with-dead-oracle-killer-refuse-2",
                    "speak-with-dead-oracle-killer-refuse-3",
                }.Select(k => Loc.GetString(k, ("gender", memory.Gender))).ToList();
                Assert.That(expected, Does.Contain(answer), "The killer should get a refusal, not a false name.");
                Assert.That(answer, Does.Not.Contain("Witness Test"));
                Assert.That(answer, Does.Not.Contain("Archmage Test"));
                Assert.That(answer, Does.Not.Contain("MK-7"));
            });

            // Игрок вселился в другое тело с тем же сеансом — это тело не убийца, оракул отвечает правду.
            for (var i = 0; i < 4; i++)
                await Ask(ctx, "Что случилось?");
            await server.WaitAssertion(() =>
            {
                Assert.That(DialogMap(ctx.SpeakWithDead).Contains(ctx.Victim), Is.False);
            });

            var newBody = default(EntityUid);
            var newAction = default(EntityUid);
            await server.WaitAssertion(() =>
            {
                var coords = ctx.EntMan.GetComponent<TransformComponent>(ctx.Victim).Coordinates;
                newBody = ctx.EntMan.SpawnEntity("MobHuman", coords);
                ctx.EntMan.System<MetaDataSystem>().SetEntityName(newBody, "New Body (MK-77)");
                var actor = ctx.EntMan.EnsureComponent<ActorComponent>(newBody);
                typeof(ActorComponent)
                    .GetProperty(nameof(ActorComponent.PlayerSession))!
                    .SetValue(actor, ctx.Session);
                var amulet = ctx.EntMan.SpawnEntity("MedievalAmuletSpeakWithDead", coords);
                Assert.That(ctx.EntMan.System<InventorySystem>().TryEquip(newBody, amulet, "ears", true, true), Is.True);
            });
            await ctx.Pair.RunTicksSync(5);
            await server.WaitAssertion(() =>
            {
                var actions = ctx.EntMan.System<SharedActionsSystem>();
                var found = actions.GetActions(newBody)
                    .Where(a => ctx.EntMan.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "SpeakWithDeadAction")
                    .ToList();
                Assert.That(found, Is.Not.Empty);
                newAction = found[0].Owner;
            });
            await server.WaitAssertion(() =>
            {
                var actionComp = ctx.EntMan.GetComponent<ActionComponent>(newAction);
                ctx.EntMan.System<SharedActionsSystem>().PerformAction(
                    newBody,
                    (newAction, actionComp),
                    new SpeakWithDeadActionEvent { Target = ctx.Victim });
            });
            await ctx.Pair.RunTicksSync(2);

            ctx.Capture.Spoken.Clear();
            await server.WaitAssertion(() =>
            {
                ctx.Chat.TrySendInGameICMessage(newBody, "Кто тебя убил?", InGameICChatType.Speak, ChatTransmitRange.Normal);
            });
            await ctx.Pair.RunTicksSync(2);
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("Archmage Test"),
                    "A different body controlled by the killer's player must not be treated as the killer.");
                Assert.That(answer, Does.Not.Contain("Witness Test"));
                Assert.That(answer, Does.Not.Contain("MK-42"));
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task OracleAnswersDeathDayBelongingsPartnerNearbyAndRegret()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            var server = ctx.Pair.Server;
            string knifeName = string.Empty;
            string crowbarName = string.Empty;

            await server.WaitAssertion(() =>
            {
                var appearance = ctx.EntMan.GetComponent<HumanoidAppearanceComponent>(ctx.Victim);
                appearance.Sex = Sex.Female;
                ctx.EntMan.EnsureComponent<ReligionMemberComponent>(ctx.Victim).Religion = "Терра";

                // Предмет в руке и предмет в кармане должны попасть в снимок «что было при тебе».
                var knife = ctx.EntMan.SpawnEntity("CombatKnife", MapCoordinates.Nullspace);
                var crowbar = ctx.EntMan.SpawnEntity("Crowbar", MapCoordinates.Nullspace);
                knifeName = ctx.EntMan.GetComponent<MetaDataComponent>(knife).EntityName;
                crowbarName = ctx.EntMan.GetComponent<MetaDataComponent>(crowbar).EntityName;
                Assert.That(ctx.EntMan.System<SharedHandsSystem>().TryForcePickupAnyHand(
                    ctx.Victim, knife, checkActionBlocker: false), Is.True);
                Assert.That(ctx.EntMan.System<InventorySystem>().TryEquip(
                    ctx.Victim, crowbar, "pocket1", true, true), Is.True);

                // Для проверки «последнего желания» задаём ремесло и фракцию в память до смерти.
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                memory.JobName = "Архимаг";
                memory.FactionName = "Коллегия";
            });

            // Живой персонаж говорит рядом с заклинателем — он запоминается как последний собеседник.
            await server.WaitAssertion(() =>
            {
                ctx.Chat.TrySendInGameICMessage(ctx.Victim, "Добрый вечер, архимаг.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            });
            await ctx.Pair.RunTicksSync(2);

            // Свидетель смерти рядом с трупом (появляется уже после разговора).
            await server.WaitAssertion(() =>
            {
                var coords = ctx.EntMan.GetComponent<TransformComponent>(ctx.Victim).Coordinates;
                var witness = ctx.EntMan.SpawnEntity("MobHuman", coords);
                ctx.EntMan.System<MetaDataSystem>().SetEntityName(witness, "Witness Test (MK-7)");
            });

            await KillVictim(ctx, hostile: false);

            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.DeathDay, Is.EqualTo(ctx.EntMan.System<CalendarSystem>().CurrentCycle + 1));
                Assert.That(memory.CarriedItems, Does.Contain(knifeName));
                Assert.That(memory.CarriedItems, Does.Contain(crowbarName));
                Assert.That(memory.CarriedItems.Count, Is.LessThanOrEqualTo(4));
                Assert.That(memory.LastSpokenPartnerName, Is.EqualTo("Archmage Test"));
                Assert.That(memory.NearbyPeople, Does.Contain("Witness Test"));
                Assert.That(memory.NearbyPeople, Does.Contain("Archmage Test"));
            });

            await Cast(ctx);

            // Дата смерти: «Я умерла на первый день месяца».
            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "В какой день ты умер?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new[]
                {
                    Loc.GetString("speak-with-dead-oracle-deathday-1", ("gender", "female"), ("day", 1), ("ordinal", "первый")),
                    Loc.GetString("speak-with-dead-oracle-deathday-2", ("gender", "female"), ("day", 1), ("ordinal", "первый")),
                    Loc.GetString("speak-with-dead-oracle-deathday-3", ("gender", "female"), ("day", 1), ("ordinal", "первый")),
                };
                Assert.That(expected, Does.Contain(answer));
            });

            // Время: если смерть была раньше, оракул считает дни.
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                memory.DeathDay = ctx.EntMan.System<CalendarSystem>().CurrentCycle;
            });
            await Ask(ctx, "Сколько времени я здесь лежу?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new[]
                {
                    Loc.GetString("speak-with-dead-oracle-time-lying-1", ("gender", "female"), ("days", 1), ("time", "1 день")),
                    Loc.GetString("speak-with-dead-oracle-time-lying-2", ("gender", "female"), ("days", 1), ("time", "1 день")),
                    Loc.GetString("speak-with-dead-oracle-time-lying-3", ("gender", "female"), ("days", 1), ("time", "1 день")),
                };
                Assert.That(expected, Does.Contain(answer));
            });

            // Последний собеседник и имя без ID-суффикса.
            await Ask(ctx, "С кем ты последним говорил?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("Archmage Test"));
                Assert.That(answer, Does.Not.Contain("MK-42"));
            });

            // Кто был рядом в момент смерти.
            await Ask(ctx, "Кто был рядом?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain("Witness Test"));
                Assert.That(answer, Does.Not.Contain("MK-7"));
            });

            // Вещи при себе.
            await Ask(ctx, "Что у тебя было с собой?");
            await server.WaitAssertion(() =>
            {
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                Assert.That(answer, Does.Contain(knifeName));
                Assert.That(answer, Does.Contain(crowbarName));
            });

            // Пятый вопрос закрывает диалог — сбрасываем КД и заговариваем труп заново.
            await server.WaitAssertion(() =>
            {
                ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown = null;
            });
            await Cast(ctx);

            // Последнее желание с привязкой к ремеслу/фракции/вере.
            await Ask(ctx, "О чём ты жалеешь?");
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new List<string>();
                for (var i = 1; i <= 5; i++)
                    expected.Add(Loc.GetString($"speak-with-dead-oracle-regret-generic-{i}", ("gender", memory.Gender)));
                foreach (var key in new[] { "speak-with-dead-oracle-regret-job-1", "speak-with-dead-oracle-regret-job-2" })
                    expected.Add(Loc.GetString(key, ("gender", memory.Gender), ("job", "Архимаг")));
                foreach (var key in new[] { "speak-with-dead-oracle-regret-faction-1", "speak-with-dead-oracle-regret-faction-2" })
                    expected.Add(Loc.GetString(key, ("gender", memory.Gender), ("faction", "Коллегия")));
                foreach (var key in new[] { "speak-with-dead-oracle-regret-god-1", "speak-with-dead-oracle-regret-god-2" })
                    expected.Add(Loc.GetString(key, ("gender", memory.Gender), ("god", "Терра")));
                Assert.That(expected, Does.Contain(answer));
            });

            // Новые русские строки парсятся и имеют женские окончания.
            await server.WaitAssertion(() =>
            {
                var loc = server.ResolveDependency<ILocalizationManager>();
                var previous = loc.DefaultCulture;
                try
                {
                    var ru = new CultureInfo("ru-RU");
                    if (!loc.HasCulture(ru))
                        loc.LoadCulture(ru);
                    loc.DefaultCulture = ru;

                    var deathDay = loc.GetString("speak-with-dead-oracle-deathday-1",
                        ("gender", "female"), ("day", 3), ("ordinal", "третий"));
                    Assert.That(deathDay, Does.Contain("умерла"));
                    Assert.That(deathDay, Does.Contain("третий"));

                    var regret = loc.GetString("speak-with-dead-oracle-regret-job-1",
                        ("gender", "female"), ("job", "Архимаг"));
                    Assert.That(regret, Does.Contain("Не успела"));
                    Assert.That(regret, Does.Contain("Архимаг"));
                }
                finally
                {
                    if (previous != null)
                        loc.DefaultCulture = previous;
                }
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    [Test]
    public async Task OracleAnswersWhomTheDeadKilled()
    {
        Context? ctx = null;
        try
        {
            ctx = await Setup(victimIsPlayer: false, useElfLanguage: false);
            var server = ctx.Pair.Server;

            // Жертва-заклинатель (ctx.Victim) сначала убивает другого гуманоида.
            await server.WaitAssertion(() =>
            {
                var coords = ctx.EntMan.GetComponent<TransformComponent>(ctx.Victim).Coordinates;
                var slain = ctx.EntMan.SpawnEntity("MobHuman", coords);
                ctx.EntMan.System<MetaDataSystem>().SetEntityName(slain, "Fallen Foe (MK-99)");
                ctx.EntMan.RemoveComponent<ShieldOnStartupComponent>(slain);
                var damage = new DamageSpecifier(ctx.Proto.Index(BluntDamageType), 300);
                var delta = ctx.EntMan.System<DamageableSystem>().TryChangeDamage(slain, damage, origin: ctx.Victim);
                Assert.That(delta, Is.Not.Null);
            });
            await ctx.Pair.RunTicksSync(5);

            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.KilledNames, Does.Contain("Fallen Foe"));
            });

            await KillVictim(ctx, hostile: false);
            await Cast(ctx);

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "Кого ты убил?");
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new[]
                {
                    "speak-with-dead-oracle-killed-1",
                    "speak-with-dead-oracle-killed-2",
                    "speak-with-dead-oracle-killed-3",
                    "speak-with-dead-oracle-killed-4",
                }.Select(k => Loc.GetString(k, ("gender", memory.Gender), ("names", "Fallen Foe"))).ToList();
                Assert.That(expected, Does.Contain(answer));
                Assert.That(answer, Does.Contain("Fallen Foe"));
                Assert.That(answer, Does.Not.Contain("MK-99"));
            });

            // Невиновный труп отвечает, что никого не убивал.
            var innocent = default(EntityUid);
            await server.WaitAssertion(() =>
            {
                var coords = ctx.EntMan.GetComponent<TransformComponent>(ctx.Victim).Coordinates;
                innocent = ctx.EntMan.SpawnEntity("MobHuman", coords);
                ctx.EntMan.System<MetaDataSystem>().SetEntityName(innocent, "Innocent Soul");
                ctx.EntMan.RemoveComponent<ShieldOnStartupComponent>(innocent);
                var damage = new DamageSpecifier(ctx.Proto.Index(BluntDamageType), 300);
                ctx.EntMan.System<DamageableSystem>().TryChangeDamage(innocent, damage);
            });
            await ctx.Pair.RunTicksSync(5);

            await server.WaitAssertion(() =>
            {
                Assert.That(ctx.EntMan.System<MobStateSystem>().IsDead(innocent), Is.True);
                ctx.EntMan.GetComponent<ActionComponent>(ctx.Action).Cooldown = null;
                ctx.Victim = innocent;
                PerformCast(ctx);
            });
            await ctx.Pair.RunTicksSync(2);

            ctx.Capture.Spoken.Clear();
            await Ask(ctx, "Кого ты убил?");
            await server.WaitAssertion(() =>
            {
                var memory = ctx.EntMan.GetComponent<SpeakWithDeadComponent>(ctx.Victim);
                Assert.That(memory.KilledNames, Is.Empty);
                var answer = ctx.Capture.Spoken.LastOrDefault(s => s.Source == ctx.Victim).Message;
                var expected = new[]
                {
                    "speak-with-dead-oracle-killed-none-1",
                    "speak-with-dead-oracle-killed-none-2",
                    "speak-with-dead-oracle-killed-none-3",
                }.Select(k => Loc.GetString(k, ("gender", memory.Gender))).ToList();
                Assert.That(expected, Does.Contain(answer));
                Assert.That(answer, Does.Not.Contain("Fallen Foe"));
            });
        }
        finally
        {
            if (ctx != null)
                await ctx.Pair.CleanReturnAsync();
        }
    }

    private static void PerformCast(Context ctx)
    {
        var actions = ctx.EntMan.System<SharedActionsSystem>();
        var actionComp = ctx.EntMan.GetComponent<ActionComponent>(ctx.Action);
        actions.PerformAction(
            ctx.Caster,
            (ctx.Action, actionComp),
            new SpeakWithDeadActionEvent { Target = ctx.Victim });
    }
}

public sealed class SpeakWithDeadChatCaptureSystem : EntitySystem
{
    public readonly List<(EntityUid Source, string Message, string Language, bool Whisper)> Spoken = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpoke);
    }

    private void OnSpoke(EntitySpokeEvent args)
    {
        Spoken.Add((args.Source, args.Message, args.Language.ID, args.Whisper));
    }
}

public sealed class TestConsoleShell : IConsoleShell
{
    public IConsoleHost ConsoleHost => default!;
    public bool IsLocal => true;
    public bool IsServer => true;
    public ICommonSession? Player => null;
    public readonly List<string> Lines = new();
    public readonly List<string> Errors = new();

    public void ExecuteCommand(string command)
    {
    }

    public void RemoteExecuteCommand(string command)
    {
    }

    public void WriteLine(string text)
    {
        Lines.Add(text);
    }

    public void WriteLine(FormattedMessage message)
    {
        Lines.Add(message.ToString());
    }

    public void WriteError(string text)
    {
        Errors.Add(text);
    }

    public void Clear()
    {
    }
}
