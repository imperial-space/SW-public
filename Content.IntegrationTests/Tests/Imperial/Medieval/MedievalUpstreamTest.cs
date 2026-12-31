using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Imperial.Medieval.ChemistryRandomization;
using Content.Server.MedievalPotionChecker.Components;
using Content.Server.Verbs;
using Content.Shared.Body;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.EntityConditions.Conditions;
using Content.Shared.EntityEffects.Effects.Damage;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Imperial.Medieval.Additions;
using Content.Shared.Imperial.Medieval.Magic;
using Content.Shared.Imperial.Medieval.Magic.Mana;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Shared.Mobs;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalUpstreamTest : GameTest
{
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";
    private static readonly ProtoId<ReagentPrototype> RadiationPotion = "medievaladvancedradiation";
    private static readonly ProtoId<ReagentPrototype> HealingPotion = "medievalhealburn";
    private static readonly ProtoId<ReagentPrototype> ExplosivePotion = "medievalexplosion";

    [Test]
    public async Task CastingWithoutManaAppliesBurnOnce()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var caster = entities.SpawnEntity("MobHuman", map.GridCoords);
            var spell = entities.SpawnEntity("MedievalActionTentaclesBeginner", map.GridCoords);
            entities.GetComponent<ManaDrainSpellComponent>(spell).CanUseWithoutMana = true;
            var mana = entities.GetComponent<ManaComponent>(caster);
            entities.GetComponent<ShieldOnStartupComponent>(caster).Spawned -= TimeSpan.FromSeconds(46);
            var damage = server.System<DamageableSystem>();
            server.System<ManaSystem>().TryChangeMana(caster, 0, mana);
            var initial = damage.GetTotalDamage(caster);

            var before = new MedievalBeforeCastSpellEvent(caster, map.GridCoords);
            entities.EventBus.RaiseLocalEvent(spell, ref before);
            Assert.That(before.Cancelled, Is.False);
            Assert.That(before.HasResourceReservation, Is.True);

            var after = new MedievalAfterCastSpellEvent { Performer = caster, Action = spell, ShowManaPopup = false };
            entities.EventBus.RaiseLocalEvent(spell, after);
            Assert.That(damage.GetTotalDamage(caster) - initial, Is.EqualTo(FixedPoint2.New(18)));
            Assert.That(mana.Mana, Is.Zero);

            entities.EventBus.RaiseLocalEvent(spell, after);
            Assert.That(damage.GetTotalDamage(caster) - initial, Is.EqualTo(FixedPoint2.New(18)));
        });
    }

    [Test]
    public async Task WeaponCombinesExplicitAndGroupedDamage()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var weapon = server.EntMan.SpawnEntity("MedievalFalshionVamp", map.GridCoords);
            var damage = server.EntMan.GetComponent<MeleeWeaponComponent>(weapon).Damage;
            Assert.That(damage.DamageDict["Bloodloss"], Is.EqualTo(FixedPoint2.New(15)));
            Assert.That(damage.DamageDict["Asphyxiation"], Is.EqualTo(FixedPoint2.New(5)));
            Assert.That(damage.DamageDict["ParryAble"], Is.EqualTo(FixedPoint2.New(1)));
        });
    }

    [Test]
    public async Task PassiveHealingStopsAtDamageCap()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            var passive = entities.EnsureComponent<PassiveDamageComponent>(mob);
            var damage = server.System<DamageableSystem>();
            var regeneration = server.System<PassiveDamageSystem>();
            var blunt = server.ResolveDependency<IPrototypeManager>().Index(Blunt);
            var hit = new DamageSpecifier(blunt, FixedPoint2.New(10));

            damage.ChangeDamage(mob, hit, true);
            Assert.That(damage.GetTotalDamage(mob), Is.EqualTo(FixedPoint2.Zero));
            entities.GetComponent<ShieldOnStartupComponent>(mob).Spawned -= TimeSpan.FromSeconds(46);
            damage.ChangeDamage(mob, hit, true);
            Assert.That(damage.GetTotalDamage(mob), Is.EqualTo(FixedPoint2.New(10)));

            passive.DamageCap = damage.GetTotalDamage(mob);
            passive.Damage = new DamageSpecifier(blunt, FixedPoint2.New(-1));
            passive.AllowedStates = [MobState.Alive];
            passive.NextDamage = TimeSpan.Zero;
            regeneration.Update(0f);
            Assert.That(damage.GetTotalDamage(mob), Is.EqualTo(passive.DamageCap));

            damage.ChangeDamage(mob, new DamageSpecifier(blunt, FixedPoint2.New(-1)), true);
            passive.NextDamage = TimeSpan.Zero;
            regeneration.Update(0f);
            Assert.That(damage.GetTotalDamage(mob), Is.EqualTo(passive.DamageCap - FixedPoint2.New(2)));
        });
    }

    [Test]
    public async Task PotionsKeepTheirNamesThresholdsAndDamage()
    {
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var potion = prototypes.Index(RadiationPotion);
            Assert.That(potion.LocalizedName, Is.Not.Empty);
            Assert.That(potion.LocalizedDescription, Is.Empty);

            var healing = prototypes.Index(HealingPotion);
            var healingEffects = healing.Metabolisms!.Metabolisms["Bloodstream"].Effects;
            Assert.That(healingEffects.OfType<HealthChange>().First().Damage.GetTotal(),
                Is.EqualTo(FixedPoint2.New(-72)));

            var explosion = prototypes.Index(ExplosivePotion);
            var effects = explosion.Metabolisms!.Metabolisms["Bloodstream"].Effects;
            var hit = effects.OfType<HealthChange>().Single();
            Assert.That(hit.Damage.GetTotal(), Is.EqualTo(FixedPoint2.New(6)));
            var condition = hit.Conditions!.OfType<ReagentCondition>().Single();
            Assert.That(condition.Reagent.Id, Is.EqualTo(explosion.ID));
            Assert.That(condition.Min, Is.EqualTo(FixedPoint2.New(30)));
        });
    }

    [Test]
    public async Task PotionCheckerSkipsEmptySlots()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var examiner = entities.SpawnEntity("MobHuman", map.GridCoords);
            var vessel = entities.SpawnEntity(null, map.GridCoords);
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.EnsureSolution(vessel, "potion", out _, FixedPoint2.New(10)), Is.True);
            Assert.That(solutions.TryGetSolution(vessel, "potion", out var slot), Is.True);
            var contents = slot!.Value;
            Assert.That(solutions.TryAddReagent(contents, ExplosivePotion.Id, FixedPoint2.New(5), out _), Is.True);
            var manager = entities.GetComponent<SolutionContainerManagerComponent>(vessel);

            string Examine()
            {
                var ev = new ExaminedEvent(new FormattedMessage(), vessel, examiner, true, false);
                server.System<ChemistryRandomizationSystem>().OnExamine(vessel, manager, ev);
                return ev.GetTotalMessage().ToMarkup();
            }

            Assert.That(Examine(), Is.Empty);
            entities.EnsureComponent<MedievalPotionCheckerComponent>(examiner);
            Assert.That(Examine(), Is.Not.Empty);

            var containers = server.System<SharedContainerSystem>();
            var container = containers.GetContainer(vessel, "solution@potion");
            Assert.That(containers.Remove(contents.Owner, container, force: true), Is.True);
            Assert.That(Examine(), Is.Empty);
        });
    }

    [Test]
    public async Task CompareSkillsWithMissingLevelAndLargeDifference()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var examiner = entities.SpawnEntity("MobHuman", map.GridCoords);
            var target = entities.SpawnEntity("MobHuman", map.GridCoords);
            var skill = SharedSkillsSystem.IntelligenceId;
            entities.EnsureComponent<SkillsComponent>(examiner).Levels.Remove(skill);
            entities.EnsureComponent<SkillsComponent>(target).Levels[skill] = 36;

            var verbs = server.System<VerbSystem>().GetLocalVerbs(examiner, target, typeof(ExamineVerb), force: true);
            var text = server.ResolveDependency<ILocalizationManager>().GetString("examine-skills-differance");
            var compare = verbs.Single(verb => verb.Text == text);
            Assert.That(compare.Act, Is.Not.Null);
            compare.Act!();
        });
    }

    [TestCase("Elf")]
    [TestCase("DarkElf")]
    [TestCase("Beastmen")]
    [TestCase("Orc")]
    [TestCase("Lamian")]
    [TestCase("Ratling")]
    [TestCase("Illitid")]
    [TestCase("Zveres")]
    [TestCase("Drou")]
    [TestCase("AncientDrou")]
    [TestCase("Tifling")]
    public async Task RaceAndPreviewSpawnWithTheirOrgans(string species)
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var prototype = server.ResolveDependency<IPrototypeManager>().Index<SpeciesPrototype>(species);
            var mob = entities.SpawnEntity(prototype.Prototype, map.GridCoords);
            var preview = entities.SpawnEntity(prototype.DollPrototype, map.GridCoords);
            var containers = server.System<SharedContainerSystem>();
            var organs = containers.GetContainer(mob, BodyComponent.ContainerID).ContainedEntities;
            var previewOrgans = containers.GetContainer(preview, BodyComponent.ContainerID).ContainedEntities;
            Assert.That(entities.GetComponent<HandsComponent>(mob).Count, Is.EqualTo(2));
            Assert.That(organs, Is.Not.Empty);
            Assert.That(previewOrgans.Select(uid => entities.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID),
                Is.EquivalentTo(organs.Select(uid => entities.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID)));
        });
    }
}
