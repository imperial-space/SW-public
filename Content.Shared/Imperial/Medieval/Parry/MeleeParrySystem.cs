using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Content.Shared.Imperial.Medieval.Blocking;
using Content.Shared.Imperial.Medieval.ChargedAttack;
using Content.Shared.Imperial.Medieval.NPCCombat;
using Content.Shared.Imperial.Medieval.Parry;
using Content.Shared.Imperial.Medieval.Poise;
using Content.Shared.Imperial.Medieval.Poise.CombatStamina;
using Content.Shared.MeleeParry.Components;
using Robust.Shared.Map;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Content.Shared.Damage;
using Content.Shared.Timing;
using Content.Shared.Popups;
using Content.Shared.Damage.Events;
using Content.Shared.Effects;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Input.Binding;
using Content.Shared.Input;
using Robust.Shared.Player;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Content.Shared.Imperial.Medieval.Skills;
using Robust.Shared.Configuration;
using Content.Shared.CCVar;
using Content.Shared.Weapons.Melee;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs;
using Robust.Shared.Audio;
using System;
using System.Collections.Generic;

namespace Content.Shared.MeleeParry
{
    [Serializable, NetSerializable]
    public sealed class ParryPressedEvent : EntityEventArgs
    {
        public NetEntity Weapon;
        public uint InputId;
        public GameTick InputTick;
    }

    public readonly struct ParryParameters
    {
        public readonly float Able;
        public readonly float Window;

        public ParryParameters(float able, float window)
        {
            Able = able;
            Window = window;
        }
    }

    public sealed partial class MeleeParrySystem : EntitySystem
    {
        [Dependency] private readonly MedievalBlockingSystem _blocking = default!;
        [Dependency] private readonly MeleeDefenseInputSystem _defenseInput = default!;
        [Dependency] private readonly AdvancedAttackSystem _advanced = default!;
        [Dependency] private readonly IConfigurationManager _cfg = default!;
        [Dependency] internal readonly IEntityManager _entityManager = default!;
        [Dependency] internal readonly ISharedPlayerManager _playerManager = default!;
        [Dependency] internal readonly IMapManager _mapManager = default!;
        [Dependency] protected readonly SharedAudioSystem _audio = default!;
        [Dependency] private readonly UseDelaySystem _useDelay = default!;
        [Dependency] private readonly SharedPopupSystem _popup = default!;
        [Dependency] private readonly INetManager _netMan = default!;
        [Dependency] private readonly SharedHandsSystem _hands = default!;
        [Dependency] private readonly IGameTiming _timing = default!;
        [Dependency] private readonly SharedColorFlashEffectSystem _colorFlash = default!;
        [Dependency] private readonly CombatStaminaSystem _combatStamina = default!;
        [Dependency] private readonly PoiseSystem _poise = default!;

        private TimeSpan _desyncTolerance;
        private float _parryReadySound;
        private readonly HashSet<EntityUid> _playedReadySounds = new();


        public override void Initialize()
        {
            base.Initialize();
            InitializeConfirmation();

            SubscribeAllEvent<ParryPressedEvent>(ExecuteParry);

            CommandBinds.Builder
                .Bind(ContentKeyFunctions.MedievalMeleeParry, InputCmdHandler.FromDelegate(OnParryPressedLocal))
                .Register<MeleeParrySystem>();

            _cfg.OnValueChanged(CCVars.ParryDesyncTolerance, value =>
                _desyncTolerance = MeleeDefenseInputSystem.ClampTolerance(value), true);
            _cfg.OnValueChanged(CCVars.ParryReadySoundType, (value) => _parryReadySound = value, true);
        }

        private void OnParryPressedLocal(ICommonSession? session)
        {
            if (!_netMan.IsClient) return;
            if (session?.AttachedEntity is not { } uid) return;

            var result = CheckParryRequirements(uid, out var parryStorage, out _, out var item);
            if (result == ParryInputResult.Accepted)
                result = CheckParryCooldown(uid, parryStorage, _timing.CurTime);

            if (result == ParryInputResult.Accepted)
                RaiseParryInput(uid, item, parryStorage);
        }

        private void RaiseParryInput(EntityUid user, EntityUid weapon, MeleeParryStorageComponent storage)
        {
            var inputId = MeleeDefenseInputSystem.NextInputId(storage.LastParryInputId);
            var netWeapon = GetNetEntity(weapon);

            _entityManager.RaisePredictiveEvent(new ParryPressedEvent
            {
                Weapon = netWeapon,
                InputId = inputId,
                InputTick = _timing.CurTick,
            });
        }

        public override void Update(float frameTime)
        {
            base.Update(frameTime);
            PruneConfirmationHistory();

            if (!_netMan.IsClient || _playerManager.LocalEntity is not { } localUid)
                return;

            if (TryComp<MeleeParryStorageComponent>(localUid, out var storage))
            {
                if (_timing.CurTime >= storage.NextParryTime)
                {
                    if (storage.NextParryTime == TimeSpan.Zero)
                    {
                        _playedReadySounds.Add(localUid);
                        return;
                    }

                    if (!_playedReadySounds.Contains(localUid) && _timing.IsFirstTimePredicted)
                    {
                        if (_parryReadySound != 0)
                        {
                            var soundPath = _parryReadySound switch
                            {
                                1 => "/Audio/Imperial/Medieval/soft_bell_ding.ogg",
                                2 => "/Audio/Imperial/Medieval/pop.ogg",
                                3 => "/Audio/Imperial/Medieval/single_tick1.ogg",
                                4 => "/Audio/Imperial/Medieval/single_tick2.ogg",
                                _ => "/Audio/Imperial/Medieval/soft_bell_ding.ogg",
                            };

                            _audio.PlayGlobal(new SoundPathSpecifier(soundPath), Filter.Local(), false);
                        }
                        _playedReadySounds.Add(localUid);
                    }
                }
                else
                {
                    if ((storage.NextParryTime - _timing.CurTime).TotalSeconds > 0.5)
                    {
                        _playedReadySounds.Remove(localUid);
                    }
                }
            }
        }

        private ParryInputResult CheckParryRequirements(EntityUid uid, out MeleeParryStorageComponent parryStorage, out MeleeParryComponent parry, out EntityUid itemUid)
        {
            parryStorage = null!;
            parry = null!;
            itemUid = EntityUid.Invalid;

            if (_blocking.PreventsParry(uid))
                return ParryInputResult.BlockingStance;

            if (TryComp<StaminaComponent>(uid, out var stam) && stam.Critical)
                return ParryInputResult.StaminaCritical;

            if (TryComp<MobStateComponent>(uid, out var mobState))
            {
                if (mobState.CurrentState is MobState.Critical or MobState.Dead)
                    return ParryInputResult.Incapacitated;
            }

            if (!TryComp<MeleeParryStorageComponent>(uid, out var storageComp))
                return ParryInputResult.MissingParryStorage;

            if (HasComp<NpcPlayerCombatComponent>(uid) &&
                (!_npcActionBlocker.CanInteract(uid, null) || CompOrNull<PoiseComponent>(uid)?.HasPoiseBreakPenalties == true))
                return ParryInputResult.Incapacitated;

            if (!TryFindParryItem(uid, out var item, out var parryComp))
                return ParryInputResult.NoParryWeapon;

            if (_advanced.HasCommittedSkillAttack(uid))
                return ParryInputResult.WeaponUseDelay;

            // An attack already in progress can coexist with a parry on the same item.
            var pendingOwnAttack = TryComp<AdvancedLightAttackComponent>(item, out var pending) &&
                                   pending.Attacker == uid && _advanced.IsPending(item);
            if (_useDelay.IsDelayed(item) && !pendingOwnAttack)
                return ParryInputResult.WeaponUseDelay;

            parryStorage = storageComp;
            parry = parryComp;
            itemUid = item;

            return ParryInputResult.Accepted;
        }

        /// <summary>Combined perfect and normal parry duration for the default weapon settings.</summary>
        public TimeSpan DefaultParryDuration => RoundParryDuration(MeleeParryComponent.DefaultParryWindow) +
            RoundParryDuration(MeleeParryComponent.DefaultNormalParryAfterWindow);

        /// <summary>How long a parry started on the current input tick would remain active.</summary>
        public TimeSpan GetReadyParryDuration(EntityUid user)
        {
            if (!HasComp<MeleeParryAbleComponent>(user))
                return TimeSpan.Zero;

            if (CheckParryRequirements(user, out var storage, out var parry, out var item) != ParryInputResult.Accepted)
                return TimeSpan.Zero;

            if (CheckParryCooldown(user, storage, _timing.CurTime) != ParryInputResult.Accepted)
                return TimeSpan.Zero;

            if (!HasComp<MeleeWeaponComponent>(item))
                return TimeSpan.Zero;

            return GetPlayerNpcParry(user, item) is { } npc
                ? GetNpcParryDuration(npc)
                : GetParryWindows(item, parry).Total;
        }

        private NpcDefenseComponent? GetPlayerNpcParry(EntityUid user, EntityUid item)
        {
            if (item == user && HasComp<NpcPlayerCombatComponent>(user) &&
                TryComp<NpcDefenseComponent>(user, out var npc) && npc.ParryChance != null)
                return npc;

            return null;
        }

        // Shared prediction and authoritative execution use the engine's event timeline.
        private void ExecuteParry(ParryPressedEvent args, EntitySessionEventArgs sessionArgs)
        {
            if (sessionArgs.SenderSession.AttachedEntity is not { } uid) return;
            if (TryGetEntity(args.Weapon, out var weapon))
                StartParry(uid, weapon.Value, args.InputId, sessionArgs.SenderSession, args.InputTick);
        }

        /// <summary>Numbered predictive input, validated and timed like an advanced melee start.</summary>
        public bool TryStartParry(EntityUid uid, EntityUid expectedItem, uint inputId)
        {
            return StartParry(uid, expectedItem, inputId) == ParryInputResult.Accepted;
        }


        private ParryInputResult StartParry(EntityUid uid, EntityUid expectedItem, uint inputId,
            ICommonSession? session = null, GameTick inputTick = default)
        {
            var result = CheckParryRequirements(uid, out var parryStorage, out var parry, out var activeItem);
            if (result != ParryInputResult.Accepted)
                return result;

            if (expectedItem != activeItem)
                return ParryInputResult.ActiveWeaponChanged;
            if (inputId == 0)
                return ParryInputResult.InvalidInputId;
            if (!MeleeDefenseInputSystem.IsNewInput(inputId, parryStorage.LastParryInputId))
                return ParryInputResult.AlreadyProcessed;

            if (!TryComp<MeleeWeaponComponent>(activeItem, out var weapon))
                return ParryInputResult.NoMeleeWeapon;

            var inputTime = _timing.CurTime;
            if (session != null && !_defenseInput.TryGetInputTime(uid, session, inputTick, out inputTime))
                return ParryInputResult.InvalidInputTick;

            result = CheckParryCooldown(uid, parryStorage, inputTime);
            if (result != ParryInputResult.Accepted)
                return result;

            parryStorage.LastParryInputId = inputId;

            if (GetPlayerNpcParry(uid, activeItem) is { } npc)
            {
                var window = GetNpcParryDuration(npc);
                var npcCooldown = TimeSpan.FromSeconds(Math.Max(0f, npc.ParryCooldown));
                BeginParry(uid, activeItem, parryStorage, parry, weapon, inputTime, npcCooldown,
                    npc.AllowPerfectParry ? window : TimeSpan.Zero, window, playerInput: true);
                return ParryInputResult.Accepted;
            }

            var cooldown = TimeSpan.FromSeconds(Math.Clamp(parry.ParryCooldown / (GetAgilityMod(uid) / 10f), 2.5f, 7f));
            var (perfect, total) = GetParryWindows(activeItem, parry);
            BeginParry(uid, activeItem, parryStorage, parry, weapon, inputTime, cooldown, perfect, total, playerInput: true);
            return ParryInputResult.Accepted;
        }

        private ParryInputResult CheckParryCooldown(EntityUid uid, MeleeParryStorageComponent storage, TimeSpan inputTime)
        {
            var nextParryTime = storage.NextParryTime;
            if (_netMan.IsServer && _confirmationAttempts.TryGetValue(uid, out var attempts))
            {
                var latest = attempts[^1];
                if (inputTime < latest.Starts)
                    return ParryInputResult.InvalidInputTick;

                // A late input stamped on the reset tick cannot establish ordering within that tick.
                if (latest.CooldownClearedAt is { } clearedAt &&
                    inputTime <= clearedAt && inputTime < _timing.CurTime)
                {
                    nextParryTime = latest.CooldownEnds;
                }
            }

            var cooldown = _defenseInput.CheckCooldown(inputTime, nextParryTime, _desyncTolerance);
            return cooldown.IsOnCooldown
                ? ParryInputResult.Cooldown
                : ParryInputResult.Accepted;
        }

        private void BeginParry(EntityUid uid, EntityUid activeItem, MeleeParryStorageComponent parryStorage,
            MeleeParryComponent parry, MeleeWeaponComponent weapon, TimeSpan inputTime,
            TimeSpan cooldown, TimeSpan perfect, TimeSpan total, bool playerInput = false)
        {
            if (playerInput && perfect > TimeSpan.Zero && _advanced.HasPendingMeleeAttack(uid))
                perfect = TimeSpan.Zero;

            var useDelay = EnsureComp<UseDelayComponent>(activeItem);
            parryStorage.NextParryTime = inputTime + cooldown;

            parry.ParriedTime = inputTime;
            var ends = inputTime + total;
            RecordConfirmationAttempt(uid, activeItem, parry, inputTime, inputTime + perfect, ends,
                _timing.CurTime, parryStorage.NextParryTime, playerInput);
            parryStorage.VisualWeapon = activeItem;
            parryStorage.VisualStarts = inputTime;
            parryStorage.VisualEnds = ends;
            parryStorage.CooldownParry = (float)cooldown.TotalSeconds;

            _useDelay.SetLength(activeItem, TimeSpan.FromSeconds(parry.ParryUseDelay));
            _useDelay.TryResetDelay((activeItem, useDelay));
            _advanced.StartParryAttackStartDelay(uid, _timing.CurTime + TimeSpan.FromSeconds(parry.ParryUseDelay));

            var effectCoordinates = Transform(uid).Coordinates;
            _audio.PlayPredicted(parry.ParryWindowSound, effectCoordinates, uid);

            Dirty(activeItem, weapon);
            Dirty(activeItem, parry);
            Dirty(uid, parryStorage);
        }

        private void ApplySuccessfulParry(EntityUid uid, EntityUid attacker, EntityUid weaponEntity,
            MeleeWeaponComponent meleeWeapon, EntityUid item, MeleeParryComponent parry,
            MeleeParryStorageComponent parryStorage, MeleeWeaponComponent weapon, TimeSpan impactTime,
            MeleeParryResult result, bool latestAttempt, bool applyParryLockout)
        {
            // catching a hit no longer consumes or clears the active window.
            parry.LastParryTime = impactTime;

            if (applyParryLockout)
            {
                var penaltyTime = _timing.CurTime + TimeSpan.FromSeconds(parry.ParriedAttackLockout);
                _advanced.ApplyParriedAttackDelay(attacker, penaltyTime);

                // Deferred confirmation can arrive after this weapon has already committed to another swing.
                var weaponHasCommitment = _advanced.IsPending(weaponEntity) ||
                    CompOrNull<ChargedAttackComponent>(weaponEntity)?.CurrentAttacking == true;
                if (!weaponHasCommitment && meleeWeapon.NextAttack < penaltyTime)
                {
                    meleeWeapon.NextAttack = penaltyTime;
                    Dirty(weaponEntity, meleeWeapon);
                }
            }

            if (result == MeleeParryResult.Perfect)
            {
                // A late confirmation can penalize the attacker after a newer parry has begun.
                if (latestAttempt)
                {
                    parryStorage.NextParryTime = TimeSpan.Zero;
                    parryStorage.CooldownParry = Math.Clamp(parry.ParryCooldown / (GetAgilityMod(uid) / 10f), 2.5f, 7f);

                    var useDelay = EnsureComp<UseDelayComponent>(item);
                    _useDelay.SetLength(item, TimeSpan.Zero);
                    _useDelay.TryResetDelay((item, useDelay));
                    // Restore readiness while keeping recovery from any strike already executed.
                    _advanced.EndParryAttackStartDelay(uid);

                    Dirty(item, weapon);
                    Dirty(uid, parryStorage);
                }

                var staminaDamage = parry.ParryStaminaDamage;
                if (TryComp<StaminaParryBoosterComponent>(uid, out var booster))
                    staminaDamage *= booster.StaminaDamageMultiplier;

                // The stamina penalty consumes the pending refund first. Poise damage
                // happens afterward, so a break refunds half of the surviving pool only.
                _combatStamina.ApplyParryStaminaDamage(attacker, staminaDamage);
                if (HasComp<PoiseComponent>(attacker))
                    _poise.TakePoiseDamage(attacker, parry.ParriedPoiseDamage, source: uid, with: item);

                // Report the confirmed parry even when combat stamina absorbs the entire penalty.
                _colorFlash.RaiseEffect(Color.Aqua, new List<EntityUid> { attacker },
                    Filter.Pvs(attacker, entityManager: EntityManager));
            }

            Dirty(item, parry);
            Spawn(parry.ParryEffectSuccess, Transform(uid).Coordinates);
        }

        public bool CheckParryable(EntityUid uid, out EntityUid weaponUid, out MeleeParryComponent parry, out MeleeParryStorageComponent parryStorage, out MeleeWeaponComponent weapon)
        {
            weaponUid = EntityUid.Invalid;
            parry = null!;
            parryStorage = null!;
            weapon = null!;

            if (!HasComp<MeleeParryAbleComponent>(uid) || _blocking.PreventsParry(uid))
                return false;

            if (!TryFindParryItem(uid, out var item, out var parryComp))
                return false;

            if (!TryComp<MeleeParryStorageComponent>(uid, out var parryStorageComp) ||
                !TryComp<MeleeWeaponComponent>(item, out var weaponComp))
                return false;

            var now = _timing.CurTime;
            if (parryStorageComp.VisualWeapon != item || now < parryStorageComp.VisualStarts || now >= parryStorageComp.VisualEnds)
                return false;

            // Every eligible impact in the window is caught.
            weaponUid = item;
            parry = parryComp;
            parryStorage = parryStorageComp;
            weapon = weaponComp;
            return true;
        }

        private (TimeSpan Perfect, TimeSpan Total) GetParryWindows(EntityUid weapon, MeleeParryComponent parry)
        {
            var window = parry.ParryWindow;
            if (TryComp<MedievalWeaponSkillCategoryComponent>(weapon, out var category))
                window *= category.Skill.GetParryData().Window;

            if (!float.IsFinite(window) || window <= 0f)
                return (TimeSpan.Zero, TimeSpan.Zero);

            var perfect = RoundParryDuration(window);
            return (perfect, perfect + RoundParryDuration(parry.NormalParryAfterWindow));
        }

        private TimeSpan RoundParryDuration(float seconds) =>
            AdvancedAttackSystem.TickDuration(seconds, _timing.TickRate, _timing.TickPeriod);

        private float GetAgilityMod(EntityUid uid)
        {
            if (TryComp<SkillsComponent>(uid, out var skills) && skills.Levels.TryGetValue("Agility", out var level))
                return MathF.Max(level, 1f);
            return 1f;
        }

        private enum ParryInputResult : byte
        {
            Accepted,
            BlockingStance,
            StaminaCritical,
            Incapacitated,
            MissingParryStorage,
            Cooldown,
            NoParryWeapon,
            WeaponUseDelay,
            ActiveWeaponChanged,
            InvalidInputId,
            AlreadyProcessed,
            NoMeleeWeapon,
            InvalidInputTick,
        }
    }
}
