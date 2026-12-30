using Content.Shared.Body;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Nocturn.Components;
using Robust.Shared.Timing;
using Robust.Shared.Map;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Random;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Damage;
using Content.Shared.Popups;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Examine;
using Content.Shared.NocturnBitten;
using Robust.Shared.Audio.Systems;
using Content.Shared.Alert;
using Content.Shared.SSDIndicator;
using Content.Shared.Nutrition.Components;
using Robust.Shared.Audio;
using Content.Server.Stunnable;
using Content.Shared.Movement.Systems;
using Content.Server.Chat.Systems;
using Content.Shared.Imperial.Medieval.NeedSleep;
using Content.Server.Nutrition.Components;
using Content.Shared.Inventory;
using Content.Shared.Chat;
using Content.Shared.Chat.TypingIndicator;
using Content.Shared.Body.Components;
using Content.Shared.Imperial.Medieval.Skills;
using Content.Server.Imperial.Medieval.Skills;
using Content.Shared.Random.Helpers;
using Content.Server.Imperial.Medieval.Diet;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.Server.Nocturn
{
    public sealed partial class RaceSystem : EntitySystem
    {
        private static readonly EntProtoId NocturnDrinkActionId = "NocturnDrinkAction";
        private static readonly EntProtoId ZveresScreamActionId = "ZveresScreamAction";

        [Dependency] private readonly MedievalDietSystem _diet = default!;
        [Dependency] private readonly IngestionSystem _ingestion = default!;
        [Dependency] private readonly EntityLookupSystem _lookup = default!;
        [Dependency] internal readonly IEntityManager _entityManager = default!;
        [Dependency] internal readonly IMapManager _mapManager = default!;
        [Dependency] private readonly SharedAudioSystem _audio = default!;
        [Dependency] private readonly IGameTiming _timing = default!;
        [Dependency] private readonly MobStateSystem _mobStateSystem = default!;
        [Dependency] private readonly SharedPopupSystem _popupSystem = default!;
        [Dependency] private readonly IRobustRandom _random = default!;
        [Dependency] private readonly SharedActionsSystem _action = default!;
        [Dependency] private readonly SharedDoAfterSystem _doAfterSystem = default!;
        [Dependency] private readonly DamageableSystem _damageableSystem = default!;
        [Dependency] private readonly BloodstreamSystem _blood = default!;
        [Dependency] private readonly AlertsSystem _alerts = default!;
        [Dependency] private readonly StunSystem _stun = default!;
        [Dependency] private readonly ChatSystem _chatSystem = default!;
        [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
        [Dependency] private readonly InventorySystem _inventory = default!;
        [Dependency] private readonly SharedTypingIndicatorSystem _typing = default!;
        [Dependency] private readonly SkillsSystem _skills = default!;


        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<NocturnComponent, MapInitEvent>(OnComponentInit);
            SubscribeLocalEvent<NocturnComponent, ComponentStartup>(OnStart);
            SubscribeLocalEvent<ZveresScreamComponent, ComponentStartup>(OnZveresStart);
            SubscribeLocalEvent<NocturnBadFoodComponent, ComponentStartup>(OnFoodStart);
            SubscribeLocalEvent<NocturnComponent, NocturnDrinkActionEvent>(OnNocturnDrinkAction);
            SubscribeLocalEvent<ZveresScreamComponent, ZveresScreamActionEvent>(OnZveresScreamAction);
            SubscribeLocalEvent<NocturnComponent, NocturnDrinkDoAfterEvent>(OnNocturnDrinkDoAfter);
            SubscribeLocalEvent<NocturnComponent, NocturnDisguiseActionEvent>(OnNocturnDisguiseAction);
            SubscribeLocalEvent<NocturnComponent, NocturnDisguiseDoAfterEvent>(OnNocturnDisguiseDoAfter);
            SubscribeLocalEvent<NocturnComponent, ExaminedEvent>(OnExamine);
            SubscribeLocalEvent<ZveresScreamComponent, RefreshMovementSpeedModifiersEvent>(OnZveresMove);
            SubscribeLocalEvent<FightForLifeActionComponent, CanselDeathEvent>(OnFightForLifeCanselAction);
        }

        public void OnFightForLifeCanselAction(EntityUid uid, FightForLifeActionComponent comp, CanselDeathEvent args)
        {
            args.Handled = true;

            var heal = 2f;
            if (_skills.TryGetSkill(uid, "Vitality", out var vitalityLevel))
                if (vitalityLevel < 10)
                    heal += 0.15f * (vitalityLevel - 9);
                else
                    heal += 0.3f * (vitalityLevel - 9);
            _damageableSystem.TryChangeDamage(uid, -comp.Damage * heal, true, false);
        }

        public void OnFoodStart(EntityUid uid, NocturnBadFoodComponent component, ComponentStartup args)
        {
            component.MaxTimesCanBeBiten = component.TimesCanBeBiten;
            component.Taste = _random.Pick(component.Tastes);
        }
        public override void Update(float frameTime)
        {
            base.Update(frameTime);
            var zveresquery = EntityQueryEnumerator<ZveresScreamComponent>();
            while (zveresquery.MoveNext(out var uid, out var comp))
            {
                comp.TimeBeforeRemove -= frameTime;
                if (comp.TimeBeforeRemove <= 0)
                    comp.TimeBeforeRemove = 0f;
                _movement.RefreshMovementSpeedModifiers(uid);
            }

            var foodquery = EntityQueryEnumerator<NocturnBadFoodComponent>();
            while (foodquery.MoveNext(out var uid, out var comp))
            {
                if (_timing.CurTime > comp.EndTime)
                {
                    if (TryComp<MobStateComponent>(uid, out var entityMobState) && _mobStateSystem.IsDead(uid, entityMobState))
                    {
                        continue;
                    }
                    comp.StartTime = _timing.CurTime;
                    comp.EndTime = comp.StartTime + TimeSpan.FromSeconds(120f);
                    comp.TimesCanBeBiten++;
                    if (comp.TimesCanBeBiten > comp.MaxTimesCanBeBiten)
                        comp.TimesCanBeBiten = comp.MaxTimesCanBeBiten;

                }
            }
            var activequery = EntityQueryEnumerator<NocturnComponent>();
            while (activequery.MoveNext(out var uid, out var comp))
            {
                comp.FreshDrinkTimer -= frameTime;
                if (_timing.CurTime > comp.EndTime)
                {
                    if (TryComp<MobStateComponent>(uid, out var entityMobState) && _mobStateSystem.IsDead(uid, entityMobState))
                    {
                        continue;
                    }

                    _alerts.ShowAlert(comp.Owner, comp.BloodAlert, (short)Math.Clamp(Math.Round(comp.BloodLevel / 22f), 0, 18));
                    comp.StartTime = _timing.CurTime;

                    comp.EndTime = comp.StartTime + TimeSpan.FromSeconds(1f);

                    if (comp.BloodLevel > comp.MaximumBloodLevel)
                    {
                        comp.BloodLevel = comp.MaximumBloodLevel;
                    }

                    if (comp.BloodLevel >= 200f && TryComp<DamageableComponent>(uid, out var damageable))
                    {
                        var injury = _damageableSystem.GetTotalDamage((uid, damageable));
                        if (injury < 61f && injury > 5f)
                            _damageableSystem.TryChangeDamage(uid, -comp.BloodLostDamage, true, false);

                        injury = _damageableSystem.GetTotalDamage((uid, damageable));
                        if (injury < 105f && injury > 60f)
                            _damageableSystem.TryChangeDamage(uid, -comp.BloodLostDamage, true, false);
                    }

                    _diet.SpendBlood(uid, comp, comp.BloodDrainPerSecond);


                    if (comp.BloodLevel < 50f && comp.BloodLevel != 0f)
                    {
                        if (_random.Prob(0.1f))
                        {
                            _popupSystem.PopupEntity("Низкий уровень крови", uid, uid, PopupType.MediumCaution);
                        }
                        _damageableSystem.TryChangeDamage(uid, comp.BloodLostDamage, true, false);
                    }

                    else if (comp.BloodLevel == 0f)
                    {
                        if (_random.Prob(0.25f))
                        {
                            _popupSystem.PopupEntity("КРОВЬ!!", uid, uid, PopupType.LargeCaution);
                        }

                        _damageableSystem.TryChangeDamage(uid, comp.BloodLostDamage * 3f, true, false);
                    }

                    if (comp.BloodLevel < 50f && comp.IsDisguised)
                    {
                        if (TryComp<HumanoidProfileComponent>(uid, out var appearance))
                        {
                            _popupSystem.PopupEntity(Loc.GetString("nocturn-disguise-low-blood"), uid, uid, PopupType.LargeCaution);

                            _audio.PlayPvs(new SoundPathSpecifier(comp.EffectSoundOnDisguise), uid);
                            RevertToOriginalForm(uid, comp, appearance);
                        }
                    }
                }
            }
        }

        private void OnComponentInit(Entity<NocturnComponent> ent, ref MapInitEvent args)
        {
            _action.AddAction(ent.Owner, ref ent.Comp.DisguiseActionEntity, ent.Comp.DisguiseAction, ent.Owner);
        }

        public void OnZveresStart(EntityUid uid, ZveresScreamComponent component, ComponentStartup args)
        {
            _action.AddAction(uid, ZveresScreamActionId, uid);
        }
        public void OnStart(EntityUid uid, NocturnComponent component, ComponentStartup args)
        {
            if (TryComp<HungerComponent>(uid, out var hunger))
            {
                RemComp<HungerComponent>(hunger.Owner);
            }
            if (TryComp<ThirstComponent>(uid, out var thirst))
            {
                RemComp<ThirstComponent>(thirst.Owner);
            }

            _diet.EnableBloodDiet(uid);
            _action.AddAction(uid, NocturnDrinkActionId, uid);
        }

        public void OnZveresScreamAction(EntityUid uid, ZveresScreamComponent comp, ZveresScreamActionEvent args)
        {
            args.Handled = true;
            comp.TimeBeforeRemove += 4f;
            _chatSystem.TryEmoteWithChat(uid, "Scream", ChatTransmitRange.Normal);
            if (TryComp<NeedSleepComponent>(uid, out var needSleep))
                needSleep.SleepLevel += 18f;
        }

        private void OnZveresMove(EntityUid uid, ZveresScreamComponent component, RefreshMovementSpeedModifiersEvent args)
        {
            if (component.TimeBeforeRemove > 0)
            {
                args.ModifySpeed(1.26f, 1.26f);
            }
            else
            {
                args.ModifySpeed(1f, 1f);
            }
        }
        public void OnNocturnDrinkAction(EntityUid uid, NocturnComponent component, NocturnDrinkActionEvent args)
        {
            if (args.Handled)
                return;

            IngestionBlockerComponent? blocker;

            if (_inventory.TryGetSlotEntity(uid, "mask", out var maskUid) &&
                TryComp(maskUid, out blocker) &&
                blocker.Enabled)
            {
                _popupSystem.PopupEntity("Ваш рот чем-то закрыт", uid, uid, PopupType.Large);
                return;
            }

            if (_inventory.TryGetSlotEntity(uid, "head", out var headUid) &&
                TryComp(headUid, out blocker) &&
                blocker.Enabled)
            {
                _popupSystem.PopupEntity("Ваш рот чем-то закрыт", uid, uid, PopupType.Large);
                return;
            }



            var target = args.Target;
            if (!CanBite(uid))
            {
                _popupSystem.PopupEntity(Loc.GetString("medieval-ancient-nocturne-action-blocked"), uid, uid, PopupType.Large);
                return;
            }

            var doAfterEventArgs = new DoAfterArgs(EntityManager, uid, 5f, new NocturnDrinkDoAfterEvent(), uid, target: target, used: uid)
            {
                BreakOnMove = true,
                BreakOnDamage = false,
                NeedHand = false,
                DuplicateCondition = DuplicateConditions.SameEvent,
                BlockDuplicate = true,
            };
            if (!_doAfterSystem.TryStartDoAfter(doAfterEventArgs))
                return;

            args.Handled = true;
            var xform = Transform(component.Owner);
            var coords = xform.Coordinates;
            _popupSystem.PopupCoordinates(Loc.GetString("Пьет кровь"), coords, PopupType.MediumCaution);
        }

        private void OnNocturnDrinkDoAfter(EntityUid uid, NocturnComponent component, NocturnDrinkDoAfterEvent args)
        {
            if (args.Handled || args.Cancelled || !CanBite(uid) ||
                !_ingestion.HasMouthAvailable(uid, uid) || args.Args.Target == uid)
                return;

            args.Handled = true;
            if (args.Args.Target is not null)
            {
                if (HasComp<BloodstreamComponent>(args.Args.Target))
                {
                    if (TryComp<SSDIndicatorComponent>(args.Args.Target, out var ssd) && ssd.IsSSD)
                    {
                        {
                            _popupSystem.PopupEntity("Его кровь безжизненная", uid, uid, PopupType.Large);
                            return;
                        }
                    }
                    if (TryComp<NocturnBadFoodComponent>(args.Args.Target, out var food) && !food.Fresh)
                    {
                        if (food.TimesCanBeBiten > 0)
                        {
                            if (!TryTakeBiteBlood(uid, args.Args.Target.Value, food.MaxTimesCanBeBiten))
                                return;

                            food.TimesCanBeBiten -= 1;
                            component.DrinkAnimals++;
                            _popupSystem.PopupEntity("Какая грязная кровь... мерзко.", uid, uid, PopupType.Large);
                            component.BloodLevel += 30f * food.BloodMultiplier;

                            var txform = Transform(args.Args.Target.Value);
                            var tcoords = txform.Coordinates;
                            Spawn("BloodParticles", tcoords);
                            _damageableSystem.TryChangeDamage(component.Owner, -component.RegenDamage * 8 * food.BloodMultiplier, true, false);
                            component.FreshDrinkTimer = 300f;
                            if (!HasComp<NocturnBittenComponent>(args.Args.Target))
                            {
                                AddComp<NocturnBittenComponent>(args.Args.Target.Value);
                            }
                            _audio.PlayPvs(new SoundPathSpecifier(component.EffectSoundOnDrink), component.Owner);
                            return;
                        }
                        else
                        {
                            _popupSystem.PopupEntity("Цель иссушена", uid, uid, PopupType.Large);
                            return;
                        }
                    }
                    if (HasComp<HumanoidProfileComponent>(args.Args.Target.Value))
                    {
                        if (!HasComp<NocturnComponent>(args.Args.Target))
                        {
                            if (TryComp<NocturnBadFoodComponent>(args.Args.Target, out var badfood))
                            {
                                if (badfood.TimesCanBeBiten > 0)
                                {
                                    if (!TryTakeBiteBlood(uid, args.Args.Target.Value))
                                        return;

                                    badfood.TimesCanBeBiten -= 1;
                                    component.DrinkHumans++;
                                    _popupSystem.PopupEntity("Вкус: " + badfood.Taste, uid, uid, PopupType.Large);
                                }
                                else
                                {
                                    _popupSystem.PopupEntity("Цель иссушена", uid, uid, PopupType.Large);
                                    return;
                                }
                            }
                            else if (!TryTakeBiteBlood(uid, args.Args.Target.Value))
                                return;

                            ShowEyes(uid);
                            component.BloodLevel += 30f;
                            _diet.CaptureBloodDiet(uid, args.Args.Target.Value, component);
                            var xform = Transform(component.Owner);
                            var coords = xform.Coordinates;

                            var txform = Transform(args.Args.Target.Value);
                            var tcoords = txform.Coordinates;
                            Spawn("BloodParticles", tcoords);
                            _damageableSystem.TryChangeDamage(component.Owner, -component.RegenDamage * 16, true, false);
                            component.FreshDrinkTimer = 300f;
                            if (!HasComp<NocturnBittenComponent>(args.Args.Target))
                            {
                                AddComp<NocturnBittenComponent>(args.Args.Target.Value);
                            }
                            _audio.PlayPvs(new SoundPathSpecifier(component.EffectSoundOnDrink), component.Owner);
                        }
                        else
                        {
                            _popupSystem.PopupEntity("Нельзя пить кровь ноктюрна", uid, uid, PopupType.Large);
                        }
                    }
                    else
                    {
                        _popupSystem.PopupEntity("У него нельзя сейчас выпить кровь", uid, uid, PopupType.Large);
                    }
                }
            }
        }

        private bool TryTakeBiteBlood(EntityUid uid, EntityUid target, int? portions = null)
        {
            if (_blood.TryTakeBlood(target, 25, portions))
                return true;

            _popupSystem.PopupEntity(Loc.GetString("medieval-diet-blood-empty"), uid, uid, PopupType.Large);
            return false;
        }

        public void OnNocturnDisguiseAction(EntityUid uid, NocturnComponent component, NocturnDisguiseActionEvent args)
        {
            if (!CanBite(uid))
            {
                _popupSystem.PopupEntity(Loc.GetString("nocturn-disguise-obstacle"), uid, uid, PopupType.Large);
                return;
            }

            var doAfterArgs = new DoAfterArgs(EntityManager, uid, 2.25f, new NocturnDisguiseDoAfterEvent(), uid)
            {
                BreakOnMove = false,
                BreakOnDamage = false,
                NeedHand = false
            };

            _audio.PlayPvs(new SoundPathSpecifier(component.EffectSoundOnDisguise), uid);
            _doAfterSystem.TryStartDoAfter(doAfterArgs);
            args.Handled = true;
        }

        private void OnNocturnDisguiseDoAfter(EntityUid uid, NocturnComponent component, NocturnDisguiseDoAfterEvent args)
        {
            if (args.Handled || args.Cancelled)
                return;

            if (!TryComp<HumanoidProfileComponent>(uid, out var appearance))
                return;

            if (!component.IsDisguised)
            {
                if (component.BloodLevel < 50)
                {
                    _popupSystem.PopupEntity(Loc.GetString("nocturn-disguise-low-blood"), uid, uid, PopupType.Large);
                    return;
                }

                _popupSystem.PopupEntity(Loc.GetString("nocturn-disguise-apply"), uid, uid);
                ApplyDisguise(uid, component, appearance);
            }
            else
            {
                _popupSystem.PopupEntity(Loc.GetString("nocturn-disguise-revert"), uid, uid);
                RevertToOriginalForm(uid, component, appearance);
            }
        }

        private void ApplyDisguise(EntityUid uid, NocturnComponent component, HumanoidProfileComponent appearance)
        {
            if (component.IsDisguised)
                return;

            EntityManager.System<HumanoidProfileSystem>().SetSpecies((uid, appearance), "Human");
            component.BloodDrainPerSecond *= 1.3f;
            _diet.SpendBlood(uid, component, 10f);

            component.IsDisguised = true;
            _action.SetToggled(component.DisguiseActionEntity, component.IsDisguised);
            if (TryComp<TypingIndicatorComponent>(uid, out var typing))
            {
                typing.TypingIndicatorPrototype = component.TypingIndicatorPrototypeBase;
                Dirty(uid, typing);
            }
        }

        public void RevertToOriginalForm(EntityUid uid, NocturnComponent component, HumanoidProfileComponent appearance)
        {
            if (!component.IsDisguised)
                return;

            EntityManager.System<HumanoidProfileSystem>().SetSpecies((uid, appearance), component.UnmaskedSpecies);
            component.BloodDrainPerSecond /= 1.3f;

            component.IsDisguised = false;
            _action.SetToggled(component.DisguiseActionEntity, component.IsDisguised);
            if (TryComp<TypingIndicatorComponent>(uid, out var typing))
            {
                typing.TypingIndicatorPrototype = component.TypingIndicatorPrototypeMod;
                Dirty(uid, typing);
            }
        }

        public void ShowEyes(EntityUid uid)
        {
            var visuals = EntityManager.System<SharedVisualBodySystem>();
            if (visuals.TryGatherMarkingsData(uid, null, out var organs, out _, out _))
            {
                foreach (var (category, data) in organs)
                    organs[category] = data with { EyeColor = Color.Red };

                visuals.ApplyProfiles(uid, organs);
            }

        }

        public bool HasFreshBlood(EntityUid uid, NocturnComponent? component = null)
        {
            return Resolve(uid, ref component, false) && component.FreshDrinkTimer > 0f;
        }

        public void ClearFreshBlood(EntityUid uid, NocturnComponent? component = null)
        {
            if (Resolve(uid, ref component, false))
                component.FreshDrinkTimer = 0f;
        }

        private void OnExamine(EntityUid uid, NocturnComponent component, ExaminedEvent args)
        {
            if (component.BloodLevel < 50)
            {
                args.PushMarkup("[color=red]Во рту видны клыки[/color]");
            }
            if (component.BloodLevel < 5)
            {
                args.PushMarkup("[color=red]Тяжело дышит[/color]");
            }
            if (component.FreshDrinkTimer > 0)
            {
                args.PushMarkup("[color=red]На губах видна свежая кровь[/color]");
            }

        }

        public bool CanBite(EntityUid vampire)
        {
            foreach (var target in _lookup.GetEntitiesInRange(vampire, 6.5f))
            {
                if (HasComp<NocturnBlockBiteComponent>(target))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
