using System.Linq;
using System.Text.RegularExpressions;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.Dragon;
using Content.Server.EUI;
using Content.Server.Hands.Systems;
using Content.Server.Imperial.Medieval.Language;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Server.Roles.Jobs;
using Content.Server.Speech.Components;
using Content.Shared.Abilities.Mime;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.CCVar;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Content.Shared.Imperial.Medieval.Illitid;
using Content.Shared.Imperial.Medieval.LastWords;
using Content.Shared.Imperial.Medieval.Language;
using Content.Shared.Imperial.Medieval.SpeakWithDead;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Religion.Components;
using Content.Shared.Speech;
using Content.Shared.Speech.Components;
using Content.Shared.Speech.Muting;
using Content.Shared.Standing;
using Content.Shared.Verbs;
using Content.Shared.Zombies;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.SpeakWithDead;

/// <summary>
/// Заклинание «Разговор с мёртвыми», привязанное к амулету архимага.
/// Гибридная схема: если душа умершего ещё на связи (призрак игрока) — отвечает она,
/// иначе сервер отвечает сам по сохранённому прижизненному снимку памяти.
/// Всё общение происходит в чате: заклинатель просто говорит, труп отвечает вслух.
/// </summary>
public sealed partial class SpeakWithDeadSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly JobSystem _job = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly EuiManager _eui = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly CalendarSystem _calendar = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly LanguageSystem _language = default!;
    [Dependency] private readonly SharedMedievalFactionsSystem _factions = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    private NetUserId? _forcedGhostTarget;

    private const int MaxQuestions = 5;
    private const float CastRange = 4f;
    private const float DialogRange = 5f;
    private const int MaxQuestionLength = 200;
    private const int MaxAnswerLength = 240;
    private const int MaxLifeLogEntries = 25;
    private const int MaxKilledNames = 10;

    private static readonly Color CorpseSpeechColor = Color.FromHex("#b39ddb");
    private static readonly Color GhostChatColor = Color.FromHex("#b39ddb");
    private static readonly SoundPathSpecifier AwakenSound = new("/Audio/Imperial/Medieval/ghost_wind.ogg");
    private static readonly SoundPathSpecifier SleepSound = new("/Audio/Imperial/Medieval/ghost_wind3.ogg");

    private static readonly Regex TrailingIdRegex = new(
        @"\s*(?:\(\s*[A-Za-z0-9#_ -]*\d[A-Za-z0-9#_ -]*\s*\)|\[\s*[A-Za-z0-9#_ -]*\d[A-Za-z0-9#_ -]*\s*\])\s*$",
        RegexOptions.Compiled);

    private static readonly Regex MathExpressionRegex = new(
        @"\d+\s*[+\-*/×÷^]\s*\d+",
        RegexOptions.Compiled);

    private static readonly Regex TrailingDamageRegex = new(
        @"\s+\d+\s*dmg\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public override void Initialize()
    {
        base.Initialize();

        // Снимок прижизненной памяти и определение убийцы.
        SubscribeLocalEvent<HumanoidAppearanceComponent, MapInitEvent>(OnHumanoidMapInit);
        SubscribeLocalEvent<SpeechComponent, MapInitEvent>(OnSpeechMapInit);
        SubscribeLocalEvent<SpeakWithDeadComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<SpeakWithDeadComponent, DamageChangedEvent>(OnDamageChanged, before: [typeof(MobThresholdSystem)]);
        // Запоминаем предметы в руках до того, как они выпадут при падении/смерти.
        SubscribeLocalEvent<SpeakWithDeadComponent, DropHandItemsEvent>(OnDropHandItems, before: [typeof(HandsSystem)]);

        // Заклинание с амулета.
        SubscribeLocalEvent<SpeakWithDeadAmuletComponent, SpeakWithDeadActionEvent>(OnAmuletAction);
        SubscribeLocalEvent<SpeakWithDeadAmuletComponent, ExaminedEvent>(OnAmuletExamined);
        SubscribeLocalEvent<SpeakWithDeadAmuletComponent, GotUnequippedEvent>(OnAmuletUnequipped);
        SubscribeLocalEvent<SpeakWithDeadAmuletComponent, GotEquippedEvent>(OnAmuletEquipped);
        SubscribeLocalEvent<SpeakWithDeadComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);

        // Общение в чате: вопрос задаёт заклинатель, призрак отвечает через панельку.
        SubscribeLocalEvent<EntitySpokeEvent>(OnEntitySpoke);

        InitializeDialog();
    }

    #region Snapshot

    private void OnHumanoidMapInit(Entity<HumanoidAppearanceComponent> ent, ref MapInitEvent args)
    {
        // Компонент нужен заранее, чтобы слушать урон и запоминать обидчика.
        EnsureComp<SpeakWithDeadComponent>(ent);
    }

    private void OnSpeechMapInit(Entity<SpeechComponent> ent, ref MapInitEvent args)
    {
        // Драконы говорят как обычные разумные существа — им тоже нужен снимок памяти заранее.
        if (IsDragon(ent.Owner))
            EnsureComp<SpeakWithDeadComponent>(ent);
    }

    private bool IsDragon(EntityUid uid)
    {
        if (HasComp<DragonComponent>(uid))
            return true;

        if (!TryComp(uid, out MetaDataComponent? meta) || meta.EntityPrototype is not { } proto)
            return false;

        return PrototypeHasDragon(proto, 0);
    }

    private bool PrototypeHasDragon(EntityPrototype proto, int depth)
    {
        if (depth > 8)
            return false;

        if (proto.ID.Contains("dragon", StringComparison.OrdinalIgnoreCase))
            return true;

        if (proto.Parents == null)
            return false;

        foreach (var parentId in proto.Parents)
        {
            if (_proto.TryIndex<EntityPrototype>(parentId, out var parent) && PrototypeHasDragon(parent, depth + 1))
                return true;
        }

        return false;
    }

    private bool HasMemoryEligible(EntityUid uid)
    {
        return HasComp<HumanoidAppearanceComponent>(uid) || IsDragon(uid);
    }

    private void OnDamageChanged(Entity<SpeakWithDeadComponent> ent, ref DamageChangedEvent args)
    {
        if (!HasMemoryEligible(ent.Owner))
            return;

        if (!args.DamageIncreased || args.DamageDelta == null)
            return;

        // Уже мёртвое тело больше не «запоминает» обидчиков.
        if (_mobState.IsDead(ent))
            return;

        var comp = ent.Comp;

        comp.LastDamageTypes.Clear();
        foreach (var (type, value) in args.DamageDelta.DamageDict)
        {
            if (value > 0)
                comp.LastDamageTypes.Add(type);
        }

        if (args.Origin is not { } origin)
        {
            comp.LastWeaponName = null;
            return;
        }

        comp.LastDamager = origin;

        if (origin == ent.Owner)
        {
            comp.LastDamagerUserId = null;
            comp.LastDamagerName = StripIdSuffix(Name(origin));
            comp.LastWeaponName = null;
            return;
        }

        if (TryComp<ActorComponent>(origin, out var actor))
        {
            comp.LastDamagerUserId = actor.PlayerSession.UserId;
            comp.LastDamagerName = StripIdSuffix(Name(origin));
        }
        else
        {
            comp.LastDamagerUserId = null;
            comp.LastDamagerName = StripIdSuffix(Name(origin));
        }

        // Запоминаем, что было в руках у нападавшего (если это оружие/предмет).
        comp.LastWeaponName = null;
        if (_hands.TryGetActiveItem(new Entity<HandsComponent?>(origin, CompOrNull<HandsComponent>(origin)), out var held) &&
            held != origin &&
            Exists(held.Value))
        {
            comp.LastWeaponName = CleanWeaponName(Name(held.Value));
        }
    }

    private void OnMobStateChanged(Entity<SpeakWithDeadComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Alive)
            ent.Comp.PendingHandItems.Clear();

        if (args.NewMobState == MobState.Alive && args.OldMobState == MobState.Dead)
        {
            // Персонажа воскресили — старые данные о смерти больше не актуальны.
            var revived = ent.Comp;
            revived.LastDamager = null;
            revived.LastDamagerUserId = null;
            revived.LastDamagerName = null;
            revived.KillerEntity = null;
            revived.KillerUserId = null;
            revived.KillerName = null;
            revived.FalseKillerName = null;
            revived.Suicide = false;
            revived.LastWeaponName = null;
            revived.LastDamageTypes.Clear();
            revived.DeathDay = null;
            revived.LastSpokenPartnerName = null;
            revived.CarriedItems.Clear();
            revived.PendingHandItems.Clear();
            revived.NearbyPeople.Clear();

            return;
        }

        if (args.NewMobState != MobState.Dead || args.OldMobState == MobState.Dead)
            return;

        var comp = ent.Comp;
        FillStaticInfo(ent.Owner, comp);
        comp.DeathDay = _calendar.CurrentCycle + 1;
        CaptureBelongings(ent.Owner, comp);
        CaptureNearbyPeople(ent.Owner, comp);

        // Фиксируем убийцу по последнему нанёсшему урон.
        comp.Suicide = false;
        comp.KillerEntity = null;
        comp.KillerUserId = null;
        comp.KillerName = null;
        comp.FalseKillerName = null;

        if (comp.LastDamager is { } damager)
        {
            if (damager == ent.Owner)
            {
                comp.Suicide = true;
            }
            else
            {
                comp.KillerEntity = damager;
                comp.KillerUserId = comp.LastDamagerUserId;
                comp.KillerName = comp.LastDamagerName;

                // Убийца запоминает, кого он убил.
                if (TryComp<SpeakWithDeadComponent>(damager, out var killerMemory))
                    RecordKill(killerMemory, comp.DeadName);
            }
        }

        if (_mind.TryGetMind(ent.Owner, out var mindId, out var mind))
        {
            comp.PlayerUserId = mind.UserId;
            comp.MindOriginalEntity = mind.OriginalOwnedEntity ?? GetNetEntity(ent.Owner);
            if (_job.MindTryGetJob(mindId, out var job))
                comp.JobName = job.LocalizedName;
        }
        else if (TryComp<ActorComponent>(ent.Owner, out var actor))
        {
            comp.PlayerUserId = actor.PlayerSession.UserId;
        }
    }

    private void OnDropHandItems(Entity<SpeakWithDeadComponent> ent, ref DropHandItemsEvent args)
    {
        if (!_mobState.IsCritical(ent.Owner) && !_mobState.IsDead(ent.Owner))
            return;

        foreach (var hand in _hands.EnumerateHands(ent.Owner))
        {
            if (!_hands.TryGetHeldItem(ent.Owner, hand, out var held) || held == null)
                continue;

            var itemName = StripIdSuffix(Name(held.Value));
            if (string.IsNullOrWhiteSpace(itemName) ||
                ent.Comp.PendingHandItems.Contains(itemName) ||
                ent.Comp.PendingHandItems.Count >= 4)
            {
                continue;
            }

            ent.Comp.PendingHandItems.Add(itemName);
        }
    }

    private void CaptureBelongings(EntityUid uid, SpeakWithDeadComponent comp)
    {
        comp.CarriedItems.Clear();

        void TryAddName(string itemName)
        {
            if (comp.CarriedItems.Count >= 4 || string.IsNullOrWhiteSpace(itemName))
                return;

            itemName = StripIdSuffix(itemName);
            if (string.IsNullOrWhiteSpace(itemName) || comp.CarriedItems.Contains(itemName))
                return;

            comp.CarriedItems.Add(itemName);
        }

        void TryAdd(EntityUid item)
        {
            if (comp.CarriedItems.Count >= 4 || item == uid)
                return;

            TryAddName(Name(item));
        }

        // Предметы, выпавшие из рук при переходе в критическое состояние/смерть.
        foreach (var pending in comp.PendingHandItems)
            TryAddName(pending);
        comp.PendingHandItems.Clear();

        foreach (var hand in _hands.EnumerateHands(uid))
        {
            if (_hands.TryGetHeldItem(uid, hand, out var held) && held != null)
                TryAdd(held.Value);
        }

        var slots = _inventory.GetSlotEnumerator(uid, SlotFlags.POCKET | SlotFlags.BELT | SlotFlags.SUITSTORAGE);
        while (slots.NextItem(out var item, out _))
            TryAdd(item);
    }

    private List<(string Name, float Distance)> GetNearbyPeople(EntityUid center, float range)
    {
        var result = new List<(string Name, float Distance)>();
        if (!TryComp(center, out TransformComponent? centerXform))
            return result;

        var centerPos = _transform.GetWorldPosition(centerXform);
        var mapId = centerXform.MapID;

        var query = EntityQueryEnumerator<HumanoidAppearanceComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mobState, out var xform))
        {
            if (uid == center || mobState.CurrentState == MobState.Dead || xform.MapID != mapId)
                continue;

            if (HasComp<GhostComponent>(uid))
                continue;

            var pos = _transform.GetWorldPosition(xform);
            var distance = (pos - centerPos).Length();
            if (distance > range)
                continue;

            var personName = StripIdSuffix(Name(uid));
            if (string.IsNullOrWhiteSpace(personName))
                continue;

            result.Add((personName, distance));
        }

        result.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        return result;
    }

    private static void RecordKill(SpeakWithDeadComponent killerMemory, string victimName)
    {
        var name = StripIdSuffix(victimName);
        if (string.IsNullOrWhiteSpace(name) || killerMemory.KilledNames.Contains(name))
            return;

        killerMemory.KilledNames.Add(name);
        if (killerMemory.KilledNames.Count > MaxKilledNames)
            killerMemory.KilledNames.RemoveAt(0);
    }

    private void CaptureNearbyPeople(EntityUid uid, SpeakWithDeadComponent comp)
    {
        comp.NearbyPeople.Clear();

        foreach (var (personName, _) in GetNearbyPeople(uid, 6f))
        {
            if (comp.NearbyPeople.Contains(personName))
                continue;

            comp.NearbyPeople.Add(personName);
            if (comp.NearbyPeople.Count >= 2)
                break;
        }
    }

    private void RecordConversationPartner(EntityUid source, SpeakWithDeadComponent comp)
    {
        var nearby = GetNearbyPeople(source, 5f);
        if (nearby.Count > 0)
            comp.LastSpokenPartnerName = nearby[0].Name;
    }

    /// <summary>
    /// Возвращает компонент-снимок трупа, при необходимости создавая его «на лету»
    /// (например, для существ без HumanoidAppearance).
    /// </summary>
    private SpeakWithDeadComponent EnsureSnapshot(EntityUid uid)
    {
        if (TryComp<SpeakWithDeadComponent>(uid, out var existing))
        {
            if (string.IsNullOrEmpty(existing.DeadName))
                FillStaticInfo(uid, existing);
            return existing;
        }

        var comp = EnsureComp<SpeakWithDeadComponent>(uid);
        FillStaticInfo(uid, comp);
        return comp;
    }

    private void FillStaticInfo(EntityUid uid, SpeakWithDeadComponent comp)
    {
        comp.DeadName = Name(uid);

        if (TryComp<HumanoidAppearanceComponent>(uid, out var appearance))
        {
            comp.Age = appearance.Age;
            comp.Gender = appearance.Sex == Sex.Female ? "female" : "male";
        }

        if (TryComp<ReligionMemberComponent>(uid, out var religion) &&
            !string.IsNullOrWhiteSpace(religion.Religion) &&
            religion.Religion != "none")
        {
            comp.Religion = religion.Religion;
        }

        if (TryComp<LastWordsComponent>(uid, out var lastWords) && !string.IsNullOrWhiteSpace(lastWords.LastWords))
            comp.LastWords = UnescapeText(lastWords.LastWords);

        if (TryComp<MedievalFactionMemberComponent>(uid, out var member) && !string.IsNullOrEmpty(member.Faction.Id))
        {
            comp.Faction = member.Faction;
            if (_proto.TryIndex(member.Faction, out var factionProto))
                comp.FactionName = factionProto.Name;
        }

        if (TryComp<LanguageSpeakerComponent>(uid, out var speaker))
        {
            var langId = speaker.CurrentLanguage;

            if (string.IsNullOrEmpty(langId) ||
                !speaker.Languages.TryGetValue(langId, out var knowledge) ||
                knowledge < LanguageKnowledge.BadSpeak)
            {
                langId = speaker.Languages
                    .Where(kv => kv.Value >= LanguageKnowledge.BadSpeak)
                    .Select(kv => kv.Key)
                    .FirstOrDefault();
            }

            if (!string.IsNullOrEmpty(langId))
            {
                comp.Language = langId;
                if (_proto.TryIndex<LanguagePrototype>(langId, out var langProto))
                    comp.LanguageName = langProto.LocalizedName;
            }
        }
    }

    #endregion

    #region Cast

    private void OnAmuletAction(Entity<SpeakWithDeadAmuletComponent> ent, ref SpeakWithDeadActionEvent args)
    {
        if (args.Handled)
            return;

        var caster = args.Performer;
        var corpse = args.Target;

        if (!CanCast(caster, corpse, out var failKey))
        {
            _popup.PopupEntity(Loc.GetString(failKey), caster, caster);
            return;
        }

        if (!TryComp<ActorComponent>(caster, out var actor))
            return;

        // У заклинателя может быть открыт только один диалог.
        if (_casterDialogs.TryGetValue(caster, out var oldDialog))
            EndDialog(oldDialog, announce: true, notifyGhost: true);

        EnsureSnapshot(corpse);

        var dialog = new ActiveDialog
        {
            Corpse = corpse,
            Caster = caster,
            CasterSession = actor.PlayerSession,
            Amulet = ent.Owner,
            LastActivity = _timing.CurTime,
        };

        _dialogs[corpse] = dialog;
        _casterDialogs[caster] = dialog;
        dialog.Aura = Spawn("MedievalSpeakWithDeadAura", Transform(corpse).Coordinates);
        _transform.SetParent(dialog.Aura.Value, corpse);

        args.Handled = true;

        EmoteEntity(caster, "speak-with-dead-amulet-cast-emote");
        EmoteCorpse(corpse, "speak-with-dead-cast-emote");
        _audio.PlayPvs(AwakenSound, Transform(corpse).Coordinates);

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(caster):caster} cast Speak with Dead on {ToPrettyString(corpse):corpse}");
    }

    private void OnAmuletExamined(Entity<SpeakWithDeadAmuletComponent> ent, ref ExaminedEvent args)
    {
        if (!_casterDialogs.TryGetValue(args.Examiner, out var dialog))
            return;

        args.PushMarkup(Loc.GetString("speak-with-dead-amulet-examine-active",
            ("left", dialog.QuestionsLeft),
            ("max", MaxQuestions)));
    }

    private void OnAmuletUnequipped(Entity<SpeakWithDeadAmuletComponent> ent, ref GotUnequippedEvent args)
    {
        if (TerminatingOrDeleted(ent.Owner) || TerminatingOrDeleted(args.Equipee))
            return;

        if (!_casterDialogs.TryGetValue(args.Equipee, out var dialog) || dialog.Amulet != ent.Owner)
            return;

        EndDialog(dialog, announce: true, notifyGhost: true);
        ApplyAmuletCooldown(ent.Owner);
    }

    private void OnAmuletEquipped(Entity<SpeakWithDeadAmuletComponent> ent, ref GotEquippedEvent args)
    {
        if (TerminatingOrDeleted(ent.Owner) || TerminatingOrDeleted(args.Equipee))
            return;

        foreach (var dialog in _dialogs.Values.ToList())
        {
            if (dialog.Amulet != ent.Owner || dialog.Caster == args.Equipee)
                continue;

            EndDialog(dialog, announce: true, notifyGhost: true);
            ApplyAmuletCooldown(ent.Owner);
        }
    }

    private void ApplyAmuletCooldown(EntityUid amulet)
    {
        if (!TryComp<ActionGrantComponent>(amulet, out var grant))
            return;

        foreach (var action in grant.ActionEntities)
        {
            if (!TryComp<ActionComponent>(action, out var actionComp))
                continue;

            var delay = actionComp.UseDelay ?? TimeSpan.FromSeconds(600);
            _actions.SetCooldown(action, delay);
        }
    }

    private bool CanCast(EntityUid caster, EntityUid corpse, out string failKey)
    {
        failKey = string.Empty;

        if (_mobState.IsDead(caster))
        {
            failKey = "speak-with-dead-fail-caster-dead";
            return false;
        }

        if (HasSpeechDefect(caster))
        {
            failKey = "speak-with-dead-fail-caster-speech-defect";
            return false;
        }

        if (!Exists(corpse) || !_mobState.IsDead(corpse))
        {
            failKey = "speak-with-dead-fail-not-dead";
            return false;
        }

        if (IsUndead(corpse))
        {
            failKey = "speak-with-dead-fail-undead";
            return false;
        }

        if (_dialogs.ContainsKey(corpse))
        {
            failKey = "speak-with-dead-fail-busy";
            return false;
        }

        if (!_transform.InRange(caster, corpse, CastRange))
        {
            failKey = "speak-with-dead-fail-too-far";
            return false;
        }

        // Животные отвечают звуками, им «рот» не проверяем. Драконы отвечают как разумные существа.
        if (GetAnimalSpeech(corpse) == null)
        {
            if (HasSpeechDefect(corpse))
            {
                failKey = "speak-with-dead-fail-corpse-speech-defect";
                return false;
            }

            // «У трупа должен быть рот» — приближаем проверкой голосового аппарата.
            if (!HasComp<VocalComponent>(corpse) && !IsDragon(corpse))
            {
                failKey = "speak-with-dead-fail-no-mouth";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Дефекты речи: немота, «мим», иллитиды и выраженные речевые акценты-дефекты.
    /// </summary>
    private bool HasSpeechDefect(EntityUid uid)
    {
        if (HasComp<MutedComponent>(uid) ||
            HasComp<MimePowersComponent>(uid) ||
            HasComp<IllitidComponent>(uid))
        {
            return true;
        }

        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) &&
            humanoid.Species.Id == "Illitid")
        {
            return true;
        }

        return false;
    }

    private SpeakWithDeadAnimalSpeechPrototype? GetAnimalSpeech(EntityUid uid)
    {
        if (!TryComp(uid, out MetaDataComponent? meta) || meta.EntityPrototype is not { } proto)
            return null;

        return FindAnimalSpeech(proto);
    }

    private SpeakWithDeadAnimalSpeechPrototype? FindAnimalSpeech(EntityPrototype proto)
    {
        if (_proto.TryIndex<SpeakWithDeadAnimalSpeechPrototype>(proto.ID, out var speech))
            return speech;

        if (proto.Parents == null)
            return null;

        foreach (var parentId in proto.Parents)
        {
            if (_proto.TryIndex<EntityPrototype>(parentId, out var parent) && FindAnimalSpeech(parent) is { } found)
                return found;
        }

        return null;
    }

    private bool IsUndead(EntityUid uid)
    {
        if (HasComp<ZombieComponent>(uid))
            return true;

        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.Species.Id == "Skeleton")
            return true;

        return false;
    }

    private void OnGetVerbs(Entity<SpeakWithDeadComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        if (!_dialogs.TryGetValue(ent.Owner, out var dialog) || dialog.Caster != args.User)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("speak-with-dead-verb-stop"),
            Act = () =>
            {
                if (_dialogs.TryGetValue(ent.Owner, out var current) && current == dialog)
                    EndDialog(dialog, announce: true, notifyGhost: true);
            },
            Priority = 10,
        });
    }

    #endregion

    #region Hostility

    private bool RecognizesKiller(EntityUid caster, SpeakWithDeadComponent memory)
    {
        if (memory.Suicide)
            return false;

        // Привязка именно к телу убийцы: вселение игрока в другое тело не делает его убийцей.
        return memory.KillerEntity is { } killerEntity && killerEntity == caster;
    }

    private bool IsHostile(EntityUid caster, SpeakWithDeadComponent memory)
    {
        if (RecognizesKiller(caster, memory))
            return true;

        if (!string.IsNullOrEmpty(memory.Faction.Id) &&
            TryComp<MedievalFactionMemberComponent>(caster, out var member) &&
            !string.IsNullOrEmpty(member.Faction.Id) &&
            member.Faction != memory.Faction &&
            _factions.IsRelationEnemy(member.Faction, memory.Faction))
        {
            return true;
        }

        return false;
    }

    #endregion

    #region Oracle

    private static readonly HashSet<string> MagicDamageTypes = new()
    {
        "Heat", "Shock", "Cold", "Poison", "Caustic", "Radiation", "Asphyxiation", "Bloodloss", "Holy"
    };

    private static readonly string[] KillerQuestionWords =
    {
        "кто убил", "кто тебя убил", "убийц", "убил", "убива", "убийств", "умер", "умира", "смерт", "смерть",
        "погиб", "от чьей", "кто это сделал", "кто это сотворил", "моя смерть", "твоя смерть",
        "как ты погиб", "как ты умер", "как тебя убили",
        "who killed", "killed you", "killer", "murder", "how did i die", "how did you die", "cause of death",
        "who did this", "who did it", "who murdered", "your death", "how did you perish",
    };

    private static readonly string[] KnowledgeMarkers =
    {
        "что ты знаешь обо ", "что ты знаешь об ", "что ты знаешь о ", "что ты знаешь про ",
        "что знаешь обо ", "что знаешь об ", "что знаешь о ", "что знаешь про ",
        "что известно обо ", "что известно об ", "что известно о ", "что известно про ",
        "что ты говорил обо ", "что ты говорил об ", "что ты говорил о ", "что ты говорил про ",
        "что ты сказал обо ", "что ты сказал об ", "что ты сказал о ", "что ты сказал про ",
        "что можешь сказать обо ", "что можешь сказать об ", "что можешь сказать о ", "что можешь сказать про ",
        "знаешь ли ты обо ", "знаешь ли ты об ", "знаешь ли ты о ", "знаешь ли ты про ",
        "слышал ли ты обо ", "слышал ли ты об ", "слышал ли ты о ", "слышал ли ты про ",
        "кто такой ", "кто такая ", "кто такие ",
        "what do you know about ", "what did you say about ", "tell me about ", "do you know about ", "who is ",
    };

    private static readonly HashSet<string> KnowledgeStopWords = new()
    {
        "это", "этот", "эта", "эти", "того", "этого", "какой", "какая", "какое", "какие", "кто", "что", "где",
        "когда", "зачем", "почему", "как", "или", "про", "для", "его", "ее", "она", "они", "оно", "нем", "ней",
        "них", "том", "тебе", "меня", "тебя", "теперь", "всех", "всем",
        "the", "this", "that", "about", "who", "what", "where", "with", "from",
    };

    /// <summary>
    /// Запасной ответ, если душа умершего недоступна (нет призрака, таймаут, обрыв связи).
    /// Строится только по прижизненному снимку памяти.
    /// </summary>
    private string BuildOracleAnswer(string question, SpeakWithDeadComponent memory, bool hostile, EntityUid corpse, EntityUid caster)
    {
        var q = question.ToLowerInvariant().Replace('ё', 'е');
        var gender = memory.Gender;

        // Кастомные факты квестовых/сюжетных трупов проверяются первыми.
        if (TryFindCustomFact(corpse, q, hostile, out var customAnswer))
            return ResolveLocOrText(customAnswer);

        if (hostile)
        {
            // Убийца не получает даже ложного имени — только враждебный отказ, чтобы не путать, кто убил.
            if (IsKillerQuestion(q))
            {
                if (RecognizesKiller(caster, memory))
                {
                    return PickAnswer(gender,
                        "speak-with-dead-oracle-killer-refuse-1",
                        "speak-with-dead-oracle-killer-refuse-2",
                        "speak-with-dead-oracle-killer-refuse-3");
                }

                return BuildFalseKillerAnswer(corpse, caster, memory, gender);
            }

            return PickAnswer(gender,
                "speak-with-dead-oracle-hostile-1",
                "speak-with-dead-oracle-hostile-2",
                "speak-with-dead-oracle-hostile-3",
                "speak-with-dead-oracle-hostile-4",
                "speak-with-dead-oracle-hostile-5",
                "speak-with-dead-oracle-hostile-6",
                "speak-with-dead-oracle-hostile-7",
                "speak-with-dead-oracle-hostile-8");
        }

        // «Что ты знаешь о X?» — поиск по журналу жизни и известным фактам.
        if (TryExtractKnowledgeQuery(q, out var knowledgeTerm))
            return BuildKnowledgeAnswer(knowledgeTerm, memory, gender);

        // Любой пример/арифметика — оракул называет случайное число.
        if (IsMathQuestion(q))
        {
            var number = _random.Next(1, 101);
            return Loc.GetString("speak-with-dead-oracle-math-1", ("number", number));
        }

        if (IsShortWhenQuestion(q))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-when-1",
                "speak-with-dead-oracle-when-2",
                "speak-with-dead-oracle-when-3");
        }

        if (ContainsAny(q,
                "что помнишь", "что ты помнишь", "а что помнишь", "что помнишь обо мне",
                "что осталось в памяти", "что сохранилось в памяти",
                "what do you remember", "what do you recall"))
        {
            return BuildMemoryAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "после смерти", "после моей", "сейчас", "будущ", "что будет", "что случилось потом", "новост",
                "за гранью", "тот свет", "на том свете", "с того света", "после того как", "что там", "как там",
                "каково там", "там после", "что после", "мертв ли",
                "after death", "afterlife", "after i", "right now", "future", "what will happen", "what happened after",
                "news", "what is it like", "what's it like", "what comes after", "are you dead",
                "how is it there", "what is it like there", "how's it there", "what awaits"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-afterlife-1",
                "speak-with-dead-oracle-afterlife-2",
                "speak-with-dead-oracle-afterlife-3",
                "speak-with-dead-oracle-afterlife-4",
                "speak-with-dead-oracle-afterlife-5",
                "speak-with-dead-oracle-afterlife-6");
        }

        if (ContainsAny(q,
                "сколько времени", "как давно", "давно ли", "сколько я здесь", "сколько я лежу", "сколько прошло",
                "сколько ты тут", "сколько ты здесь", "сколько ты лежишь", "сколько ты уже тут",
                "сколько ты уже здесь", "сколько ты уже лежишь", "сколько дней", "сколько суток", "сколько часов",
                "сколько времени ты", "как долго", "как долго ты",
                "how long", "how much time", "how many days", "how long have you"))
        {
            return BuildTimeLyingAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "какой сегодня день", "какое сегодня число", "что сегодня за день",
                "what day is it", "what is the date today", "what date is today"))
        {
            var day = _calendar.CurrentCycle + 1;
            return Loc.GetString("speak-with-dead-oracle-today-1", ("day", day));
        }

        if (ContainsAny(q,
                "в какой день", "какой день", "какого числа", "когда ты умер", "когда ты погиб", "когда умер",
                "дата смерти", "день смерти",
                "what day", "when did you die", "what date"))
        {
            return BuildDeathDayAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "как тебя называли", "почему тебя так зовут", "что значит твое имя", "что означает твое имя",
                "твое прозвище", "твоё прозвище", "у тебя было прозвище", "nickname",
                "what does your name mean", "why are you called", "your nickname"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-nickname-1",
                "speak-with-dead-oracle-nickname-2",
                "speak-with-dead-oracle-nickname-3",
                "speak-with-dead-oracle-nickname-4");
        }

        if (ContainsAny(q,
                "любимое оружие", "какое оружие ты любишь", "какое оружие тебе нравится", "любимый клинок",
                "favorite weapon", "what weapon do you like", "favorite blade"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-favorite-weapon-1",
                "speak-with-dead-oracle-favorite-weapon-2",
                "speak-with-dead-oracle-favorite-weapon-3",
                "speak-with-dead-oracle-favorite-weapon-4",
                "speak-with-dead-oracle-favorite-weapon-5");
        }

        if (ContainsAny(q,
                "любимое место", "любимый уголок", "где ты любишь бывать", "где тебе нравилось бывать",
                "favorite place", "where did you like to be"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-favorite-place-1",
                "speak-with-dead-oracle-favorite-place-2",
                "speak-with-dead-oracle-favorite-place-3",
                "speak-with-dead-oracle-favorite-place-4");
        }

        if (ContainsAny(q,
                "любимое время суток", "любимый час", "какое время суток", "favorite time of day", "favorite hour"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-time-of-day-1",
                "speak-with-dead-oracle-time-of-day-2",
                "speak-with-dead-oracle-time-of-day-3",
                "speak-with-dead-oracle-time-of-day-4");
        }

        if (ContainsAny(q,
                "счастливое число", "любимое число", "твое счастливое число", "твоё счастливое число",
                "lucky number", "favorite number"))
        {
            return PickFormatted(gender,
                new[] { "speak-with-dead-oracle-lucky-number-1" },
                ("number", _random.Next(1, 101)));
        }

        if (ContainsAny(q, "детств", "каким ты был в детстве", "каким ты была в детстве",
                "childhood", "when you were a child"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-childhood-1",
                "speak-with-dead-oracle-childhood-2",
                "speak-with-dead-oracle-childhood-3",
                "speak-with-dead-oracle-childhood-4");
        }

        if (ContainsAny(q,
                "любимый человек", "любимая женщина", "любимый мужчина", "твоя любовь", "у тебя была любовь",
                "кого ты любил", "кого ты любила", "ты любил кого", "ты любила кого", "were you in love",
                "the one you loved", "your love", "who did you love"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-love-1",
                "speak-with-dead-oracle-love-2",
                "speak-with-dead-oracle-love-3",
                "speak-with-dead-oracle-love-4");
        }

        if (ContainsAny(q,
                "лучший друг", "лучшая подруга", "лучшего друга", "твой друг", "твоя подруга",
                "был ли у тебя друг", "best friend", "your friend"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-best-friend-1",
                "speak-with-dead-oracle-best-friend-2",
                "speak-with-dead-oracle-best-friend-3",
                "speak-with-dead-oracle-best-friend-4");
        }

        if (ContainsAny(q,
                "чем ты гордишься", "твоя гордость", "твое достижение", "твоё достижение", "главное достижение",
                "proud", "achievement", "greatest accomplishment"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-proud-1",
                "speak-with-dead-oracle-proud-2",
                "speak-with-dead-oracle-proud-3",
                "speak-with-dead-oracle-proud-4");
        }

        if (ContainsAny(q,
                "по чему ты скучаешь", "скучаешь", "чего тебе не хватает", "чего ты лишился", "чего ты лишилась",
                "what do you miss", "what do you long for"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-miss-1",
                "speak-with-dead-oracle-miss-2",
                "speak-with-dead-oracle-miss-3",
                "speak-with-dead-oracle-miss-4");
        }

        if (ContainsAny(q,
                "последний ужин", "последний обед", "последняя еда", "что ты ел перед смертью",
                "что ты пил перед смертью", "last meal", "last supper"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-last-meal-1",
                "speak-with-dead-oracle-last-meal-2",
                "speak-with-dead-oracle-last-meal-3",
                "speak-with-dead-oracle-last-meal-4");
        }

        if (ContainsAny(q,
                "что ты делал в последний день", "что ты делала в последний день", "чем ты занимался перед смертью",
                "чем ты занималась перед смертью", "последний день жизни",
                "what did you do on your last day", "what did you do before you died"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-last-day-1",
                "speak-with-dead-oracle-last-day-2",
                "speak-with-dead-oracle-last-day-3",
                "speak-with-dead-oracle-last-day-4");
        }

        if (ContainsAny(q,
                "твой секрет", "у тебя есть секрет", "расскажи секрет", "расскажи тайну", "личная тайна",
                "your secret", "tell me a secret", "deepest secret"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-secret-1",
                "speak-with-dead-oracle-secret-2",
                "speak-with-dead-oracle-secret-3",
                "speak-with-dead-oracle-secret-4");
        }

        if (ContainsAny(q, "шутк", "анекдот", "рассмеши", "смешную историю", "смешная история",
                "joke", "funny story", "make me laugh"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-joke-1",
                "speak-with-dead-oracle-joke-2",
                "speak-with-dead-oracle-joke-3",
                "speak-with-dead-oracle-joke-4");
        }

        if (ContainsAny(q, "спой", "прочти стих", "расскажи стих", "скажи стих", "sing", "recite a poem", "poem"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-song-1",
                "speak-with-dead-oracle-song-2",
                "speak-with-dead-oracle-song-3",
                "speak-with-dead-oracle-song-4");
        }

        if (ContainsAny(q, "загадк", "загадай", "riddle"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-riddle-1",
                "speak-with-dead-oracle-riddle-2",
                "speak-with-dead-oracle-riddle-3",
                "speak-with-dead-oracle-riddle-4");
        }

        if (ContainsAny(q, "тост", "выпьем", "за что выпьем", "toast", "let's drink"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-toast-1",
                "speak-with-dead-oracle-toast-2",
                "speak-with-dead-oracle-toast-3",
                "speak-with-dead-oracle-toast-4");
        }

        if (ContainsAny(q, "благослов", "помолись за", "молись за меня", "bless me", "pray for me"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-bless-1",
                "speak-with-dead-oracle-bless-2",
                "speak-with-dead-oracle-bless-3",
                "speak-with-dead-oracle-bless-4");
        }

        if (ContainsAny(q,
                "с кем ты последним говорил", "с кем ты говорил", "с кем последним", "с кем ты разговаривал",
                "кому ты говорил", "кому ты последним", "кто твой собеседник", "кто был твоим собеседником",
                "who did you last speak", "who were you talking to", "who did you talk to", "last person you spoke"))
        {
            return BuildPartnerAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "кто был рядом", "кто рядом", "кто стоял рядом", "кто тебя окружал", "кто видел твою смерть",
                "кто был с тобой в момент смерти",
                "who was near you", "who was beside you", "who saw you die", "who was with you when"))
        {
            return BuildNearbyPeopleAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "что у тебя было с собой", "что было при тебе", "что ты несешь", "что ты нес", "где твои вещи",
                "твои вещи", "что у тебя в карманах", "что в карманах", "что ты имел при себе",
                "что у тебя из вещей", "что у тебя есть из вещей", "какие у тебя вещи", "что при тебе",
                "вещи при себе", "что у тебя с собой", "что ты с собой", "что у тебя есть",
                "what did you have", "what were you carrying", "your belongings", "where are your things",
                "what is in your pockets", "what do you have on you", "what do you have with you",
                "what items do you have", "what do you carry", "what is on you"))
        {
            return BuildCarriedItemsAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "последнее желание", "о чем жалеешь", "о чем жалею", "жалеешь", "жалость", "сожалеешь", "сожаление",
                "что ты не успел", "что не успел", "чего ты хочешь", "твоя мечта", "о чем мечтаешь", "что бы ты хотел",
                "о чем мечтал", "о чем мечтала", "о чем ты мечтал", "о чем ты мечтала",
                "чего ты хотел", "чего ты хотела", "кем ты хотел стать", "кем ты хотела стать",
                "last wish", "regret", "what do you wish", "what did you not have time", "your dream",
                "what did you dream", "what did you want to be", "what have you always wanted"))
        {
            return BuildRegretAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "кого ты убил", "кого ты убивала", "кого ты убивал", "кого ты убила",
                "кого ты умертвил", "кого ты лишил жизни", "кого ты зарезал", "кого ты прикончил",
                "сколько ты убил", "сколько ты убивала", "сколько человек ты убил",
                "ты кого-нибудь убил", "ты кого-нибудь убивал", "ты убивал", "ты убивала",
                "твои жертвы", "твоих жертв",
                "who did you kill", "who have you killed", "have you killed", "did you kill",
                "whom did you kill", "who were your victims", "your victims", "how many did you kill",
                "people you killed", "anyone you killed"))
        {
            return BuildKilledVictimsAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "почему ты здесь", "почему ты оказался", "как ты здесь оказался", "как ты оказался здесь",
                "зачем ты здесь", "почему ты в этом месте", "что ты здесь делаешь", "что ты забыл здесь",
                "why are you here", "why are you in this place", "how did you end up here", "what are you doing here"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-why-here-1",
                "speak-with-dead-oracle-why-here-2",
                "speak-with-dead-oracle-why-here-3",
                "speak-with-dead-oracle-why-here-4",
                "speak-with-dead-oracle-why-here-5");
        }

        if (ContainsAny(q,
                "оружи", "маги", "заклинани", "чар", "колдовств", "чем тебя убили", "чем тебя убил",
                "чем он тебя", "чем она тебя", "чем тебя", "оружие твоего", "оружие твоей",
                "из чего он", "из чего она", "что было у него в руках", "что было у нее в руках",
                "от чего ты погиб", "от чего ты умер", "от чего погиб", "от чего умер", "от чего скончал",
                "что тебя убило", "что тебя сразило", "как именно тебя",
                "weapon", "spell", "magic", "what killed you", "what weapon", "what spell", "with what",
                "how were you killed", "what sort of", "what did he use", "what did she use", "what was the weapon"))
        {
            return BuildDeathCauseAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "как выглядит напавш", "как выглядел напавш", "как выглядит убийца", "как выглядел убийца",
                "опиши убийцу", "опиши напавшего", "кто на тебя напал", "кто тебя атаковал",
                "кто напал", "во что был одет", "как выглядит тот, кто", "как выглядел тот, кто",
                "what did the attacker look like", "what does the killer look like", "describe the attacker",
                "describe the killer", "who attacked you"))
        {
            return BuildAttackerAnswer(memory, gender);
        }

        if (IsKillerQuestion(q))
            return BuildKillerAnswer(memory, gender);

        if (ContainsAny(q,
                "главный враг", "кто твой враг", "кто твой главный", "кто тебе враг", "твой враг среди живых",
                "кто тебя ненавидит", "кого ты ненавидишь", "кто твой противник", "твой злейший враг",
                "main enemy", "your main enemy", "who is your enemy", "who is your greatest enemy",
                "your enemy among the living", "who do you hate", "who hates you", "your worst enemy"))
        {
            return BuildEnemyAnswer(memory, gender);
        }

        if (ContainsAny(q,
                "кто ты", "как тебя зовут", "твое имя", "твоё имя", "имя", "назовись", "ты кто", "как звать",
                "как тебя величать", "кто передо мной",
                "who are you", "your name", "what is your name", "what's your name", "name", "who am i speaking to"))
        {
            var name = string.IsNullOrEmpty(memory.DeadName) ? "..." : memory.DeadName;
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-name-1",
                    "speak-with-dead-oracle-name-2",
                    "speak-with-dead-oracle-name-3",
                },
                ("name", name));
        }

        if (ContainsAny(q,
                "сколько тебе лет", "сколько лет", "твой возраст", "какой возраст", "сколько зим",
                "когда ты родился", "когда родился", "возраст",
                "how old", "your age", "what is your age", "when were you born"))
        {
            if (memory.Age is { } age)
            {
                return PickFormatted(gender,
                    new[]
                    {
                        "speak-with-dead-oracle-age-1",
                        "speak-with-dead-oracle-age-2",
                        "speak-with-dead-oracle-age-3",
                    },
                    ("age", age));
            }

            return PickAnswer(gender,
                "speak-with-dead-oracle-age-unknown-1",
                "speak-with-dead-oracle-age-unknown-2");
        }

        if (ContainsAny(q,
                "кем ты был", "кем был", "кем работал", "кем служил", "работа", "ремесл", "професс", "должност",
                "занималс", "чем занималс", "твое дело", "твоё дело",
                "what did you do", "profession", "occupation", "job", "trade", "craft",
                "what was your job", "what was your trade"))
        {
            if (!string.IsNullOrEmpty(memory.JobName))
            {
                return PickFormatted(gender,
                    new[]
                    {
                        "speak-with-dead-oracle-job-1",
                        "speak-with-dead-oracle-job-2",
                        "speak-with-dead-oracle-job-3",
                    },
                    ("job", memory.JobName!));
            }

            return PickAnswer(gender,
                "speak-with-dead-oracle-job-unknown-1",
                "speak-with-dead-oracle-job-unknown-2");
        }

        if (ContainsAny(q,
                "фракц", "кому служил", "кому ты служил", "кому служишь", "кому ты служишь", "служишь",
                "кому присягал", "кому ты присягал", "за кого", "за кого ты", "твоя фракция", "какая фракция",
                "к какой фракции", "к какому ордену", "кто твой господин", "кто твой сюзерен", "кто твой король",
                "кто твой лидер", "кому ты верен",
                "faction", "who did you serve", "who do you serve", "served", "order", "legion", "collegium",
                "your faction", "what faction", "who are you loyal to", "allegiance"))
        {
            if (!string.IsNullOrEmpty(memory.FactionName))
            {
                return PickFormatted(gender,
                    new[]
                    {
                        "speak-with-dead-oracle-faction-1",
                        "speak-with-dead-oracle-faction-2",
                        "speak-with-dead-oracle-faction-3",
                    },
                    ("faction", memory.FactionName!));
            }

            return PickAnswer(gender,
                "speak-with-dead-oracle-faction-unknown-1",
                "speak-with-dead-oracle-faction-unknown-2");
        }

        if (ContainsAny(q,
                "последн", "прощальн", "предсмертн", "что ты сказал", "что ты говорил", "что ты сказал напоследок",
                "last words", "final words", "what did you say", "what were your last"))
        {
            if (!string.IsNullOrEmpty(memory.LastWords))
            {
                return PickFormatted(gender,
                    new[]
                    {
                        "speak-with-dead-oracle-lastwords-1",
                        "speak-with-dead-oracle-lastwords-2",
                        "speak-with-dead-oracle-lastwords-3",
                    },
                    ("words", memory.LastWords!));
            }

            return PickAnswer(gender,
                "speak-with-dead-oracle-lastwords-unknown-1",
                "speak-with-dead-oracle-lastwords-unknown-2");
        }

        if (ContainsAny(q, "язык", "language") && !string.IsNullOrEmpty(memory.LanguageName))
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-language-1",
                    "speak-with-dead-oracle-language-2",
                    "speak-with-dead-oracle-language-3",
                },
                ("language", memory.LanguageName!));
        }

        if (ContainsAny(q,
                "бог", "вера", "веру", "молишься", "молитв", "религи", "поклоня",
                "веришь в бога", "веришь в богов", "во что ты веришь", "твой бог", "какой бог",
                "god", "gods", "faith", "religion", "worship", "believe in god", "believe in gods"))
        {
            if (!string.IsNullOrEmpty(memory.Religion))
            {
                return PickFormatted(gender,
                    new[]
                    {
                        "speak-with-dead-oracle-god-1",
                        "speak-with-dead-oracle-god-2",
                        "speak-with-dead-oracle-god-3",
                    },
                    ("god", memory.Religion!));
            }

            return PickAnswer(gender,
                "speak-with-dead-oracle-god-unknown-1",
                "speak-with-dead-oracle-god-unknown-2",
                "speak-with-dead-oracle-god-unknown-3");
        }

        if (ContainsAny(q,
                "врешь", "вреш", "лжешь", "лжеш", "лжец", "правда", "обман", "не верю",
                "lying", "liar", "truth", "lie"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-truth-1",
                "speak-with-dead-oracle-truth-2",
                "speak-with-dead-oracle-truth-3");
        }

        if (ContainsAny(q,
                "кто твоя мать", "кто твой отец", "кто твои родители", "кто твой брат", "кто твоя сестра",
                "кто твой сын", "кто твоя дочь", "твоя семья", "у тебя есть семья", "расскажи о семье",
                "твоя жена", "твой муж", "твои дети", "кто твоя жена", "кто твой муж",
                "твоя мать", "твой отец", "твои родители", "твой брат", "твоя сестра",
                "mother", "father", "parents", "family", "brother", "sister", "wife", "husband", "children"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-family-1",
                "speak-with-dead-oracle-family-2",
                "speak-with-dead-oracle-family-3",
                "speak-with-dead-oracle-family-4",
                "speak-with-dead-oracle-family-5",
                "speak-with-dead-oracle-family-6",
                "speak-with-dead-oracle-family-7");
        }

        if (ContainsAny(q,
                "кто еще", "кто ещё", "кто с тобой", "с кем", "кто рядом", "кто был рядом", "кто тебя окружал",
                "друз", "семь", "родн", "близк",
                "who else", "who was with you", "friends", "family", "loved", "ally", "allies"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-company-1",
                "speak-with-dead-oracle-company-2",
                "speak-with-dead-oracle-company-3",
                "speak-with-dead-oracle-company-4");
        }

        if (ContainsAny(q,
                "больно", "болит", "боли", "чувствуешь", "ощущаешь", "как тебе", "как ты себя", "в порядке",
                "каково это",
                "how are you", "does it hurt", "pain", "what do you feel", "how does it feel"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-pain-1",
                "speak-with-dead-oracle-pain-2",
                "speak-with-dead-oracle-pain-3",
                "speak-with-dead-oracle-pain-4");
        }

        if (ContainsAny(q,
                "сокровищ", "клад", "тайник", "схрон", "золот", "ценност", "спрятал", "спрятан", "секрет", "тайн",
                "treasure", "secret", "hidden", "stash", "gold", "loot", "valuables"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-treasure-1",
                "speak-with-dead-oracle-treasure-2",
                "speak-with-dead-oracle-treasure-3",
                "speak-with-dead-oracle-treasure-4");
        }

        if (ContainsAny(q,
                "предупред", "предостерег", "о чем бы ты сказал живым", "о чём бы ты сказал живым",
                "что бы ты сказал живым", "что ты хочешь сказать живым", "напутствие", "последний совет",
                "warning", "warn us", "warn me", "what would you warn", "advice for the living"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-warning-1",
                "speak-with-dead-oracle-warning-2",
                "speak-with-dead-oracle-warning-3",
                "speak-with-dead-oracle-warning-4",
                "speak-with-dead-oracle-warning-5",
                "speak-with-dead-oracle-warning-6");
        }

        if (ContainsAny(q,
                "совет", "что мне делать", "что делать", "как мне", "помоги", "подскажи", "научи",
                "advice", "what should i do", "help me", "hint", "counsel"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-advice-1",
                "speak-with-dead-oracle-advice-2",
                "speak-with-dead-oracle-advice-3",
                "speak-with-dead-oracle-advice-4");
        }

        if (ContainsAny(q,
                "любимое животное", "какое животное", "любишь животных", "кого ты любишь из животных",
                "твое любимое животное", "твоё любимое животное", "favorite animal", "what animal", "what is your favorite animal"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-favorite-animal-1",
                "speak-with-dead-oracle-favorite-animal-2",
                "speak-with-dead-oracle-favorite-animal-3",
                "speak-with-dead-oracle-favorite-animal-4",
                "speak-with-dead-oracle-favorite-animal-5",
                "speak-with-dead-oracle-favorite-animal-6");
        }

        if (ContainsAny(q,
                "любимая еда", "любимое блюдо", "любишь есть", "что ты любишь есть", "что ты любишь кушать",
                "твоя любимая еда", "favorite food", "what do you like to eat", "what is your favorite food"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-favorite-food-1",
                "speak-with-dead-oracle-favorite-food-2",
                "speak-with-dead-oracle-favorite-food-3",
                "speak-with-dead-oracle-favorite-food-4",
                "speak-with-dead-oracle-favorite-food-5");
        }

        if (ContainsAny(q,
                "любимый напиток", "любишь пить", "что ты любишь пить", "что ты пьешь", "твой любимый напиток",
                "favorite drink", "what do you like to drink", "what is your favorite drink"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-favorite-drink-1",
                "speak-with-dead-oracle-favorite-drink-2",
                "speak-with-dead-oracle-favorite-drink-3",
                "speak-with-dead-oracle-favorite-drink-4",
                "speak-with-dead-oracle-favorite-drink-5");
        }

        if (ContainsAny(q,
                "любимый цвет", "какой цвет", "твой любимый цвет", "какой цвет тебе нравится",
                "favorite color", "favorite colour", "what color", "what colour"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-favorite-color-1",
                "speak-with-dead-oracle-favorite-color-2",
                "speak-with-dead-oracle-favorite-color-3",
                "speak-with-dead-oracle-favorite-color-4",
                "speak-with-dead-oracle-favorite-color-5",
                "speak-with-dead-oracle-favorite-color-6");
        }

        if (ContainsAny(q,
                "хобби", "любимое занятие", "чем ты любил", "чем ты любила", "чем занимался", "чем занималась",
                "что ты любил делать", "что ты любила делать", "что тебя радовало", "что тебе нравилось",
                "что приносило тебе радость",
                "hobby", "what did you like to do", "what made you happy", "favorite pastime"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-hobby-1",
                "speak-with-dead-oracle-hobby-2",
                "speak-with-dead-oracle-hobby-3",
                "speak-with-dead-oracle-hobby-4",
                "speak-with-dead-oracle-hobby-5");
        }

        if (ContainsAny(q,
                "любимое время года", "какое время года", "любимая погода", "какая погода", "какая твоя любимая погода",
                "favorite season", "favorite weather", "what weather", "what is your favorite season"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-weather-1",
                "speak-with-dead-oracle-weather-2",
                "speak-with-dead-oracle-weather-3",
                "speak-with-dead-oracle-weather-4",
                "speak-with-dead-oracle-weather-5");
        }

        if (ContainsAny(q,
                "любимая музыка", "какую музыку", "любимая песня", "что ты любишь слушать", "какая музыка тебе нравится",
                "favorite music", "favorite song", "what music", "what do you like to listen to"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-music-1",
                "speak-with-dead-oracle-music-2",
                "speak-with-dead-oracle-music-3",
                "speak-with-dead-oracle-music-4",
                "speak-with-dead-oracle-music-5");
        }

        if (ContainsAny(q,
                "чего ты боишься", "что тебя пугает", "твой страх", "самый большой страх", "что ты боялся",
                "что ты боялась", "чего ты боялся", "чего ты боялась",
                "what are you afraid of", "what do you fear", "your fear", "your biggest fear"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-fear-1",
                "speak-with-dead-oracle-fear-2",
                "speak-with-dead-oracle-fear-3",
                "speak-with-dead-oracle-fear-4",
                "speak-with-dead-oracle-fear-5");
        }

        if (ContainsAny(q,
                "о чем ты думаешь", "о чём ты думаешь", "что ты сейчас думаешь", "какие мысли", "что у тебя в голове",
                "что тебя тревожит", "what are you thinking", "what is on your mind", "what are you thinking about"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-think-1",
                "speak-with-dead-oracle-think-2",
                "speak-with-dead-oracle-think-3",
                "speak-with-dead-oracle-think-4",
                "speak-with-dead-oracle-think-5");
        }

        if (ContainsAny(q,
                "что ты больше всего ценишь", "что для тебя важно", "что ты ценишь", "что важнее всего",
                "что ты считаешь важным", "what do you value", "what matters to you", "what is important to you"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-values-1",
                "speak-with-dead-oracle-values-2",
                "speak-with-dead-oracle-values-3",
                "speak-with-dead-oracle-values-4");
        }

        if (ContainsAny(q,
                "какой у тебя характер", "какой ты человек", "что ты за человек", "опиши себя", "твой характер",
                "what kind of person", "your personality", "describe yourself"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-character-1",
                "speak-with-dead-oracle-character-2",
                "speak-with-dead-oracle-character-3",
                "speak-with-dead-oracle-character-4",
                "speak-with-dead-oracle-character-5");
        }

        if (ContainsAny(q,
                "о себе", "обо мне", "об мне", "свою жизнь", "твоя жизнь", "как ты жил", "о твоей жизни",
                "what do you know about yourself", "about yourself", "your life", "tell me about you"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-life-1",
                "speak-with-dead-oracle-life-2",
                "speak-with-dead-oracle-life-3",
                "speak-with-dead-oracle-life-4");
        }

        if (ContainsAny(q,
                "монстр", "чудовищ", "нежить", "твар", "дракон", "оборот", "вампир", "привид",
                "monster", "beast", "creature", "undead", "local monsters"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-monsters-1",
                "speak-with-dead-oracle-monsters-2",
                "speak-with-dead-oracle-monsters-3",
                "speak-with-dead-oracle-monsters-4",
                "speak-with-dead-oracle-monsters-5");
        }

        if (ContainsAny(q, "где", "место", "локац", "where", "place"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-location-1",
                "speak-with-dead-oracle-location-2",
                "speak-with-dead-oracle-location-3",
                "speak-with-dead-oracle-location-4");
        }

        if (ContainsAny(q,
                "что случилось", "что произошло", "расскажи", "что видел", "свидетел",
                "what happened", "tell me", "what did you see", "witness"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-event-1",
                "speak-with-dead-oracle-event-2",
                "speak-with-dead-oracle-event-3",
                "speak-with-dead-oracle-event-4",
                "speak-with-dead-oracle-event-5");
        }

        if (ContainsAny(q,
                "ты слышишь", "слышишь меня", "ответь", "отзовись", "привет", "здравствуй",
                "hello", "can you hear", "answer me", "are you there"))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-greet-1",
                "speak-with-dead-oracle-greet-2",
                "speak-with-dead-oracle-greet-3");
        }

        if (IsShortGreeting(q))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-greet-1",
                "speak-with-dead-oracle-greet-2",
                "speak-with-dead-oracle-greet-3");
        }

        if (IsFarewellMessage(q))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-farewell-1",
                "speak-with-dead-oracle-farewell-2",
                "speak-with-dead-oracle-farewell-3",
                "speak-with-dead-oracle-farewell-4");
        }

        if (IsThanksMessage(q))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-thanks-1",
                "speak-with-dead-oracle-thanks-2",
                "speak-with-dead-oracle-thanks-3");
        }

        if (IsApologyMessage(q))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-forgive-1",
                "speak-with-dead-oracle-forgive-2",
                "speak-with-dead-oracle-forgive-3");
        }

        if (IsAttentionMessage(q))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-attention-1",
                "speak-with-dead-oracle-attention-2",
                "speak-with-dead-oracle-attention-3",
                "speak-with-dead-oracle-attention-4");
        }

        // Простые вопросы, на которые можно ответить «да» или «нет», — отвечаем случайно.
        if (IsYesNoQuestion(q))
        {
            return _random.Next(2) == 0
                ? PickAnswer(gender,
                    "speak-with-dead-oracle-yes-1",
                    "speak-with-dead-oracle-yes-2")
                : PickAnswer(gender,
                    "speak-with-dead-oracle-no-1",
                    "speak-with-dead-oracle-no-2");
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-vague-1",
            "speak-with-dead-oracle-vague-2",
            "speak-with-dead-oracle-vague-3",
            "speak-with-dead-oracle-vague-4",
            "speak-with-dead-oracle-vague-5",
            "speak-with-dead-oracle-vague-6");
    }

    private static bool IsKillerQuestion(string normalizedQuestion)
    {
        return ContainsAny(normalizedQuestion, KillerQuestionWords);
    }

    private static bool IsYesNoQuestion(string normalizedQuestion)
    {
        var text = normalizedQuestion.Trim().TrimEnd('?', '!', '.').Trim();
        if (text.Length == 0)
            return false;

        if (text is "да" or "нет" or "правда" or "серьезно" or "точно" or "в самом деле" or "а" or "ну" or "и" or "и что")
            return true;

        if (text.Contains(" ли ", StringComparison.Ordinal) || text.StartsWith("ли ", StringComparison.Ordinal))
            return true;

        string[] prefixes =
        {
            "ты ", "вы ", "тебе ", "вам ", "у тебя есть", "у вас есть", "есть ли",
            "любишь", "любил", "любила", "боишься", "веришь", "хочешь", "помнишь", "знаешь",
            "умеешь", "нравится", "нравятся", "можно", "стоит ли", "правда ли", "согласен",
            "согласна", "бывает",
            "do you ", "did you ", "are you ", "is ", "was ", "were ", "have you ", "has ",
            "can you ", "could you ", "would you ", "will you ", "does ", "am i ", "do i ",
        };

        foreach (var prefix in prefixes)
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string TrimSocialText(string normalizedQuestion)
    {
        return normalizedQuestion
            .Trim(' ', '?', '!', '.', ',', '…', ':', ';', '-', '—', '"', '«', '»')
            .Trim();
    }

    private static bool IsShortGreeting(string normalizedQuestion)
    {
        var text = TrimSocialText(normalizedQuestion);
        return text is "привет" or "здравствуй" or "здравствуйте" or "hello"
            or "greetings" or "добрый день" or "доброе утро" or "добрый вечер" or "good morning"
            or "good day" or "good evening";
    }

    private static bool IsFarewellMessage(string normalizedQuestion)
    {
        var text = TrimSocialText(normalizedQuestion);
        return text is "пока" or "пока-пока" or "прощай" or "прощайте" or "до свидания" or "до встречи"
            or "бывай" or "увидимся" or "спокойной ночи" or "bye" or "bye-bye" or "goodbye"
            or "farewell" or "see you" or "see ya" or "good night";
    }

    private static bool IsThanksMessage(string normalizedQuestion)
    {
        var text = TrimSocialText(normalizedQuestion);
        return text.StartsWith("спасибо", StringComparison.Ordinal) ||
               text.StartsWith("благодар", StringComparison.Ordinal) ||
               text is "thanks" or "thank you" or "thx" or "ty";
    }

    private static bool IsApologyMessage(string normalizedQuestion)
    {
        var text = TrimSocialText(normalizedQuestion);
        return text.StartsWith("прости", StringComparison.Ordinal) ||
               text.StartsWith("извини", StringComparison.Ordinal) ||
               text.StartsWith("sorry", StringComparison.Ordinal) ||
               text.StartsWith("forgive", StringComparison.Ordinal);
    }

    private static bool IsAttentionMessage(string normalizedQuestion)
    {
        var text = TrimSocialText(normalizedQuestion);
        return text is "эй" or "ау" or "слушай" or "слушайте" or "эй ты" or "хм" or "ну"
            or "ладно" or "хорошо" or "ясно" or "понятно" or "listen"
            or "hmm" or "well" or "alright";
    }

    private static bool IsMathQuestion(string normalizedQuestion)
    {
        if (MathExpressionRegex.IsMatch(normalizedQuestion))
            return true;

        if (ContainsAny(normalizedQuestion,
                "реши пример", "решить пример", "реши-ка", "посчитай", "сосчитай", "вычисли", "математик",
                "плюс", "минус", "умножить", "разделить", "прибавить", "отнять",
                "calculate", "solve", "math problem", "plus", "minus", "times", "divided by"))
        {
            return true;
        }

        var hasDigit = normalizedQuestion.Any(char.IsDigit);
        if (hasDigit && ContainsAny(normalizedQuestion,
                "сколько будет", "сколько получится", "what is", "how much is", "what equals"))
        {
            return true;
        }

        return ContainsAny(normalizedQuestion, "сколько будет", "сколько получится") &&
               ContainsAny(normalizedQuestion, "+", "-", "*", "/", "=", "плюс", "минус", "умнож", "дел", "прибав", "отним");
    }

    private static bool IsShortWhenQuestion(string normalizedQuestion)
    {
        var trimmed = normalizedQuestion.Trim(' ', '?', '!', '.', '…');
        return trimmed is "когда" or "когда это" or "когда это было" or "когда именно" or "when" or "when exactly";
    }

    private string BuildMemoryAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.LifeLog.Count > 0)
        {
            var line = memory.LifeLog[_random.Next(memory.LifeLog.Count)];
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-memory-1",
                    "speak-with-dead-oracle-memory-2",
                },
                ("line", line));
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-memory-empty-1",
            "speak-with-dead-oracle-memory-empty-2",
            "speak-with-dead-oracle-memory-empty-3",
            "speak-with-dead-oracle-memory-empty-4");
    }

    private string BuildAttackerAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.Suicide)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-attacker-suicide-1",
                "speak-with-dead-oracle-attacker-suicide-2");
        }

        if (!string.IsNullOrEmpty(memory.KillerName))
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-attacker-1",
                    "speak-with-dead-oracle-attacker-2",
                },
                ("killer", StripIdSuffix(memory.KillerName!)));
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-attacker-unknown-1",
            "speak-with-dead-oracle-attacker-unknown-2",
            "speak-with-dead-oracle-attacker-unknown-3");
    }

    private string BuildKillerAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (!string.IsNullOrEmpty(memory.KillerName))
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-killer-1",
                    "speak-with-dead-oracle-killer-2",
                    "speak-with-dead-oracle-killer-3",
                },
                ("killer", StripIdSuffix(memory.KillerName!)));
        }

        if (memory.Suicide)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-suicide-1",
                "speak-with-dead-oracle-suicide-2");
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-killer-unknown-1",
            "speak-with-dead-oracle-killer-unknown-2",
            "speak-with-dead-oracle-killer-unknown-3");
    }

    private string BuildEnemyAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (!memory.Suicide && !string.IsNullOrEmpty(memory.KillerName))
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-enemy-killer-1",
                    "speak-with-dead-oracle-enemy-killer-2",
                },
                ("killer", StripIdSuffix(memory.KillerName!)));
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-enemy-1",
            "speak-with-dead-oracle-enemy-2",
            "speak-with-dead-oracle-enemy-3",
            "speak-with-dead-oracle-enemy-4",
            "speak-with-dead-oracle-enemy-5",
            "speak-with-dead-oracle-enemy-6",
            "speak-with-dead-oracle-enemy-7");
    }

    /// <summary>
    /// Враждебный оракул лжёт о личности убийцы, подставляя случайного живого гуманоида рядом
    /// (или уклончивую фразу, если никого подходящего нет).
    /// </summary>
    private string BuildFalseKillerAnswer(EntityUid corpse, EntityUid caster, SpeakWithDeadComponent memory, string gender)
    {
        var casterName = StripIdSuffix(Name(caster));
        if (!string.IsNullOrEmpty(memory.FalseKillerName) && memory.FalseKillerName != casterName)
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-killer-1",
                    "speak-with-dead-oracle-killer-2",
                    "speak-with-dead-oracle-killer-3",
                },
                ("killer", memory.FalseKillerName!));
        }

        var candidates = new List<string>();
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mobState, out _))
        {
            if (uid == corpse || uid == caster)
                continue;

            if (mobState.CurrentState == MobState.Dead)
                continue;

            if (memory.KillerEntity == uid)
                continue;

            if (!_transform.InRange(uid, corpse, 20f))
                continue;

            var name = StripIdSuffix(Name(uid));
            if (!string.IsNullOrWhiteSpace(name) && !candidates.Contains(name))
                candidates.Add(name);
        }

        if (candidates.Count == 0)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-false-killer-unknown-1",
                "speak-with-dead-oracle-false-killer-unknown-2");
        }

        var falseName = candidates[_random.Next(candidates.Count)];
        memory.FalseKillerName = falseName;
        return PickFormatted(gender,
            new[]
            {
                "speak-with-dead-oracle-killer-1",
                "speak-with-dead-oracle-killer-2",
                "speak-with-dead-oracle-killer-3",
            },
            ("killer", falseName));
    }

    private static readonly string[] RussianOrdinals =
    {
        "", "первый", "второй", "третий", "четвёртый", "пятый", "шестой", "седьмой", "восьмой", "девятый",
        "десятый", "одиннадцатый", "двенадцатый", "тринадцатый", "четырнадцатый", "пятнадцатый", "шестнадцатый",
        "семнадцатый", "восемнадцатый", "девятнадцатый", "двадцатый", "двадцать первый", "двадцать второй",
        "двадцать третий", "двадцать четвёртый", "двадцать пятый", "двадцать шестой", "двадцать седьмой",
        "двадцать восьмой", "двадцать девятый", "тридцатый", "тридцать первый",
    };

    private static string GetRussianOrdinal(int day)
    {
        if (day > 0 && day < RussianOrdinals.Length)
            return RussianOrdinals[day];

        return day.ToString();
    }

    private static string FormatRussianDays(int days)
    {
        var lastTwo = days % 100;
        var last = days % 10;
        if (lastTwo is >= 11 and <= 14)
            return $"{days} дней";

        return last switch
        {
            1 => $"{days} день",
            2 or 3 or 4 => $"{days} дня",
            _ => $"{days} дней",
        };
    }

    private static string FormatItemsList(List<string> items)
    {
        if (items.Count == 1)
            return items[0];
        if (items.Count == 2)
            return $"{items[0]} и {items[1]}";

        return string.Join(", ", items.Take(items.Count - 1)) + " и " + items[^1];
    }

    private string BuildTimeLyingAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.DeathDay is not { } deathDay)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-time-unknown-1",
                "speak-with-dead-oracle-time-unknown-2");
        }

        var elapsed = _calendar.CurrentCycle + 1 - deathDay;
        if (elapsed <= 0)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-time-today-1",
                "speak-with-dead-oracle-time-today-2");
        }

        return PickFormatted(gender,
            new[]
            {
                "speak-with-dead-oracle-time-lying-1",
                "speak-with-dead-oracle-time-lying-2",
                "speak-with-dead-oracle-time-lying-3",
            },
            ("days", elapsed),
            ("time", FormatRussianDays(elapsed)));
    }

    private string BuildDeathDayAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.DeathDay is not { } deathDay)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-deathday-unknown-1",
                "speak-with-dead-oracle-deathday-unknown-2");
        }

        return PickFormatted(gender,
            new[]
            {
                "speak-with-dead-oracle-deathday-1",
                "speak-with-dead-oracle-deathday-2",
                "speak-with-dead-oracle-deathday-3",
            },
            ("day", deathDay),
            ("ordinal", GetRussianOrdinal(deathDay)));
    }

    private string BuildPartnerAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (!string.IsNullOrEmpty(memory.LastSpokenPartnerName))
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-partner-1",
                    "speak-with-dead-oracle-partner-2",
                    "speak-with-dead-oracle-partner-3",
                },
                ("name", StripIdSuffix(memory.LastSpokenPartnerName!)));
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-partner-unknown-1",
            "speak-with-dead-oracle-partner-unknown-2");
    }

    private string BuildNearbyPeopleAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.NearbyPeople.Count == 0)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-nearby-unknown-1",
                "speak-with-dead-oracle-nearby-unknown-2");
        }

        if (memory.NearbyPeople.Count == 1)
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-nearby-1",
                    "speak-with-dead-oracle-nearby-2",
                },
                ("name", StripIdSuffix(memory.NearbyPeople[0])));
        }

        return PickFormatted(gender,
            new[]
            {
                "speak-with-dead-oracle-nearby-3",
                "speak-with-dead-oracle-nearby-4",
            },
            ("first", StripIdSuffix(memory.NearbyPeople[0])),
            ("second", StripIdSuffix(memory.NearbyPeople[1])));
    }

    private string BuildCarriedItemsAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.CarriedItems.Count == 0)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-items-unknown-1",
                "speak-with-dead-oracle-items-unknown-2");
        }

        return PickFormatted(gender,
            new[]
            {
                "speak-with-dead-oracle-items-1",
                "speak-with-dead-oracle-items-2",
                "speak-with-dead-oracle-items-3",
            },
            ("items", FormatItemsList(memory.CarriedItems)));
    }

    private string BuildKilledVictimsAnswer(SpeakWithDeadComponent memory, string gender)
    {
        if (memory.KilledNames.Count == 0)
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-killed-none-1",
                "speak-with-dead-oracle-killed-none-2",
                "speak-with-dead-oracle-killed-none-3");
        }

        var names = memory.KilledNames.Count <= 4
            ? memory.KilledNames
            : memory.KilledNames.GetRange(memory.KilledNames.Count - 4, 4);

        return PickFormatted(gender,
            new[]
            {
                "speak-with-dead-oracle-killed-1",
                "speak-with-dead-oracle-killed-2",
                "speak-with-dead-oracle-killed-3",
                "speak-with-dead-oracle-killed-4",
            },
            ("names", FormatItemsList(names)));
    }

    private string BuildRegretAnswer(SpeakWithDeadComponent memory, string gender)
    {
        var options = new List<(string Key, (string, object)[] Args)>
        {
            ("speak-with-dead-oracle-regret-generic-1", Array.Empty<(string, object)>()),
            ("speak-with-dead-oracle-regret-generic-2", Array.Empty<(string, object)>()),
            ("speak-with-dead-oracle-regret-generic-3", Array.Empty<(string, object)>()),
            ("speak-with-dead-oracle-regret-generic-4", Array.Empty<(string, object)>()),
            ("speak-with-dead-oracle-regret-generic-5", Array.Empty<(string, object)>()),
        };

        if (!string.IsNullOrEmpty(memory.JobName))
        {
            var job = new (string, object)[] { ("job", memory.JobName!) };
            options.Add(("speak-with-dead-oracle-regret-job-1", job));
            options.Add(("speak-with-dead-oracle-regret-job-2", job));
        }

        if (!string.IsNullOrEmpty(memory.FactionName))
        {
            var faction = new (string, object)[] { ("faction", memory.FactionName!) };
            options.Add(("speak-with-dead-oracle-regret-faction-1", faction));
            options.Add(("speak-with-dead-oracle-regret-faction-2", faction));
        }

        if (!string.IsNullOrEmpty(memory.Religion))
        {
            var god = new (string, object)[] { ("god", memory.Religion!) };
            options.Add(("speak-with-dead-oracle-regret-god-1", god));
            options.Add(("speak-with-dead-oracle-regret-god-2", god));
        }

        var pick = options[_random.Next(options.Count)];
        var locArgs = new (string, object)[pick.Args.Length + 1];
        locArgs[0] = ("gender", gender);
        Array.Copy(pick.Args, 0, locArgs, 1, pick.Args.Length);
        return Loc.GetString(pick.Key, locArgs);
    }

    private bool TryFindCustomFact(EntityUid corpse, string normalizedQuestion, bool hostile, out string answer)
    {
        answer = string.Empty;

        if (!TryComp<SpeakWithDeadKnowledgeComponent>(corpse, out var knowledge))
            return false;

        foreach (var fact in knowledge.Facts)
        {
            if (hostile && !fact.RevealToEnemies)
                continue;

            foreach (var keyword in fact.Keywords)
            {
                if (string.IsNullOrWhiteSpace(keyword))
                    continue;

                var key = keyword.ToLowerInvariant().Replace('ё', 'е');
                if (normalizedQuestion.Contains(key, StringComparison.Ordinal))
                {
                    answer = fact.Answer;
                    return true;
                }
            }
        }

        return false;
    }

    private string ResolveLocOrText(string text)
    {
        return Loc.TryGetString(text, out var localized) ? localized : text;
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        return needles.Any(n => text.Contains(n, StringComparison.Ordinal));
    }

    private static bool TryExtractKnowledgeQuery(string normalizedQuestion, out string term)
    {
        term = string.Empty;

        foreach (var marker in KnowledgeMarkers)
        {
            var index = normalizedQuestion.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0)
                continue;

            term = normalizedQuestion[(index + marker.Length)..]
                .Trim(' ', '?', '!', '.', ',', ';', ':', '«', '»', '"', '\'');
            if (term.Length == 0)
                return true;

            // «Расскажи о себе» и «Что ты знаешь обо мне» — это вопрос о жизни, а не поиск по имени «себе».
            if (term.StartsWith("себ", StringComparison.Ordinal) ||
                term is "мне" or "меня" or "обо мне" or "об мне")
            {
                return false;
            }

            return true;
        }

        return false;
    }

    private string BuildKnowledgeAnswer(string term, SpeakWithDeadComponent memory, string gender)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return PickAnswer(gender,
                "speak-with-dead-oracle-knowledge-empty-1",
                "speak-with-dead-oracle-knowledge-empty-2");
        }

        var stems = GetSearchStems(term);
        if (stems.Count > 0)
        {
            // Сначала ищем в журнале реальных реплик персонажа при жизни (свежие — первыми).
            for (var i = memory.LifeLog.Count - 1; i >= 0; i--)
            {
                var line = memory.LifeLog[i];
                if (ContainsAnyStem(line, stems))
                {
                    return PickFormatted(gender,
                        new[]
                        {
                            "speak-with-dead-oracle-knowledge-log-1",
                            "speak-with-dead-oracle-knowledge-log-2",
                        },
                        ("line", line));
                }
            }

            if (MatchesAnyField(stems, memory.KillerName))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-killer-1",
                    "speak-with-dead-oracle-knowledge-killer-2");
            }

            if (MatchesAnyField(stems, memory.FactionName, memory.Faction.Id))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-faction-1",
                    "speak-with-dead-oracle-knowledge-faction-2");
            }

            if (MatchesAnyField(stems, memory.JobName))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-job-1",
                    "speak-with-dead-oracle-knowledge-job-2");
            }

            if (MatchesAnyField(stems, memory.Religion))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-god-1",
                    "speak-with-dead-oracle-knowledge-god-2");
            }

            if (MatchesAnyField(stems, memory.LanguageName, memory.Language))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-language-1",
                    "speak-with-dead-oracle-knowledge-language-2");
            }

            if (MatchesAnyField(stems, memory.DeadName))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-self-1",
                    "speak-with-dead-oracle-knowledge-self-2");
            }

            if (MatchesAnyField(stems, memory.LastWeaponName, memory.LastWords))
            {
                return PickAnswer(gender,
                    "speak-with-dead-oracle-knowledge-generic-1",
                    "speak-with-dead-oracle-knowledge-generic-2");
            }
        }

        return PickAnswer(gender,
            "speak-with-dead-oracle-knowledge-unknown-1",
            "speak-with-dead-oracle-knowledge-unknown-2",
            "speak-with-dead-oracle-knowledge-unknown-3");
    }

    private static List<string> GetSearchStems(string term)
    {
        var stems = new List<string>();
        var cleaned = term.ToLowerInvariant().Replace('ё', 'е');

        foreach (var raw in cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = raw.Trim('"', '\'', '?', '!', '.', ',', ';', ':', '«', '»', '(', ')', '[', ']');
            if (word.Length < 3 || KnowledgeStopWords.Contains(word))
                continue;

            var stem = word.Length <= 4 ? word : word[..4];
            if (!stems.Contains(stem))
                stems.Add(stem);
        }

        return stems;
    }

    private static bool ContainsAnyStem(string text, List<string> stems)
    {
        var normalized = text.ToLowerInvariant().Replace('ё', 'е');
        foreach (var stem in stems)
        {
            if (normalized.Contains(stem, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool MatchesAnyField(List<string> stems, params string?[] fields)
    {
        foreach (var field in fields)
        {
            if (!string.IsNullOrEmpty(field) && ContainsAnyStem(field, stems))
                return true;
        }

        return false;
    }

    private string BuildDeathCauseAnswer(SpeakWithDeadComponent memory, string gender)
    {
        // Магия и стихии важнее имени предмета в руке нападавшего.
        var magicType = memory.LastDamageTypes.FirstOrDefault(MagicDamageTypes.Contains);
        if (magicType != null && GetDamageAnswerKeys(magicType) is { } magicKeys)
            return PickAnswer(gender, magicKeys);

        if (!string.IsNullOrEmpty(memory.LastWeaponName))
        {
            return PickFormatted(gender,
                new[]
                {
                    "speak-with-dead-oracle-weapon-1",
                    "speak-with-dead-oracle-weapon-2",
                    "speak-with-dead-oracle-weapon-3",
                },
                ("weapon", CleanWeaponName(memory.LastWeaponName!)));
        }

        if (memory.LastDamageTypes.Count > 0 && GetDamageAnswerKeys(memory.LastDamageTypes[0]) is { } keys)
            return PickAnswer(gender, keys);

        return PickAnswer(gender,
            "speak-with-dead-oracle-weapon-unknown-1",
            "speak-with-dead-oracle-weapon-unknown-2",
            "speak-with-dead-oracle-weapon-unknown-3");
    }

    private static string[]? GetDamageAnswerKeys(string damageType)
    {
        return damageType switch
        {
            "Heat" => new[]
            {
                "speak-with-dead-oracle-fire-1",
                "speak-with-dead-oracle-fire-2",
                "speak-with-dead-oracle-fire-3",
            },
            "Shock" => new[]
            {
                "speak-with-dead-oracle-lightning-1",
                "speak-with-dead-oracle-lightning-2",
            },
            "Cold" => new[]
            {
                "speak-with-dead-oracle-cold-1",
                "speak-with-dead-oracle-cold-2",
            },
            "Poison" => new[]
            {
                "speak-with-dead-oracle-poison-1",
                "speak-with-dead-oracle-poison-2",
            },
            "Caustic" => new[]
            {
                "speak-with-dead-oracle-caustic-1",
                "speak-with-dead-oracle-caustic-2",
            },
            "Radiation" => new[]
            {
                "speak-with-dead-oracle-radiation-1",
                "speak-with-dead-oracle-radiation-2",
            },
            "Asphyxiation" => new[]
            {
                "speak-with-dead-oracle-asphyxiation-1",
                "speak-with-dead-oracle-asphyxiation-2",
            },
            "Bloodloss" => new[]
            {
                "speak-with-dead-oracle-bloodloss-1",
                "speak-with-dead-oracle-bloodloss-2",
            },
            "Holy" => new[]
            {
                "speak-with-dead-oracle-holy-1",
                "speak-with-dead-oracle-holy-2",
            },
            "Slash" => new[]
            {
                "speak-with-dead-oracle-slash-1",
                "speak-with-dead-oracle-slash-2",
                "speak-with-dead-oracle-slash-3",
            },
            "Piercing" => new[]
            {
                "speak-with-dead-oracle-piercing-1",
                "speak-with-dead-oracle-piercing-2",
            },
            "Blunt" => new[]
            {
                "speak-with-dead-oracle-blunt-1",
                "speak-with-dead-oracle-blunt-2",
            },
            _ => null,
        };
    }

    private string BuildAnimalAnswer(SpeakWithDeadAnimalSpeechPrototype speech, bool hostile)
    {
        var phrases = hostile && speech.AngryPhrases.Count > 0 ? speech.AngryPhrases : speech.Phrases;

        if (phrases.Count == 0)
            return Loc.GetString("speak-with-dead-animal-generic-1");

        return Loc.GetString(phrases[_random.Next(phrases.Count)]);
    }

    private string PickAnswer(string gender, params string[] keys)
    {
        return Loc.GetString(keys[_random.Next(keys.Length)], ("gender", gender));
    }

    private string PickFormatted(string gender, string[] keys, params (string Key, object Value)[] args)
    {
        var locArgs = new (string, object)[args.Length + 1];
        locArgs[0] = ("gender", gender);
        Array.Copy(args, 0, locArgs, 1, args.Length);
        return Loc.GetString(keys[_random.Next(keys.Length)], locArgs);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Убирает суффикс-идентификатор в скобках, который игра добавляет к именам (например, «(MK-912)» или «(1234)»).
    /// </summary>
    private static string StripIdSuffix(string name)
    {
        if (string.IsNullOrEmpty(name))
            return name;

        var stripped = TrailingIdRegex.Replace(name, string.Empty).Trim();
        return string.IsNullOrEmpty(stripped) ? name : stripped;
    }

    private static string CleanWeaponName(string name)
    {
        var stripped = StripIdSuffix(name);
        var cleaned = TrailingDamageRegex.Replace(stripped, string.Empty).Trim();
        return string.IsNullOrEmpty(cleaned) ? stripped : cleaned;
    }

    private static string NormalizeText(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var cleaned = text.Replace('\r', ' ').Replace('\n', ' ').Trim();

        while (cleaned.Contains("  "))
            cleaned = cleaned.Replace("  ", " ");

        if (cleaned.Length > maxLength)
            cleaned = cleaned[..maxLength];

        return cleaned;
    }

    /// <summary>
    /// Обратная операция к <see cref="FormattedMessage.EscapeText"/> — чтобы не экранировать текст дважды.
    /// </summary>
    private static string UnescapeText(string text)
    {
        if (!text.Contains('\\'))
            return text;

        var result = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && (text[i + 1] == '\\' || text[i + 1] == '['))
            {
                result.Append(text[i + 1]);
                i++;
                continue;
            }

            result.Append(c);
        }

        return result.ToString();
    }

    private void EmoteCorpse(EntityUid corpse, string key)
    {
        EmoteText(corpse, Loc.GetString(key));
    }

    private void EmoteEntity(EntityUid entity, string key)
    {
        EmoteText(entity, Loc.GetString(key));
    }

    private void EmoteText(EntityUid source, string text)
    {
        if (!Exists(source))
            return;

        _chat.TrySendInGameICMessage(
            source,
            text,
            InGameICChatType.Emote,
            ChatTransmitRange.Normal,
            checkRadioPrefix: false,
            ignoreActionBlocker: true,
            checkNrp: false);
    }

    private void SpeakFromCorpse(EntityUid corpse, string answer, bool whispered = false)
    {
        if (!Exists(corpse) || string.IsNullOrWhiteSpace(answer))
            return;

        var memory = EnsureSnapshot(corpse);
        var language = _language.GetLanguage(memory.Language);

        _chat.TrySendInGameICMessage(
            corpse,
            answer,
            whispered ? InGameICChatType.Whisper : InGameICChatType.Speak,
            ChatTransmitRange.Normal,
            checkRadioPrefix: false,
            ignoreActionBlocker: true,
            color: CorpseSpeechColor,
            language: language,
            checkNrp: false);
    }

    public void SetNextGhostTarget(NetUserId userId)
    {
        _forcedGhostTarget = userId;
    }

    public void ClearNextGhostTarget()
    {
        _forcedGhostTarget = null;
    }

    private ICommonSession? FindGhostSession(EntityUid corpse, SpeakWithDeadComponent memory)
    {
        if (_forcedGhostTarget is { } forcedUserId)
        {
            _forcedGhostTarget = null;

            if (_players.TryGetSessionById(forcedUserId, out var forcedSession) &&
                forcedSession.AttachedEntity is { Valid: true } forcedAttached &&
                HasComp<GhostComponent>(forcedAttached))
            {
                return forcedSession;
            }
        }

        if (memory.PlayerUserId is not { } userId)
            return null;

        if (!_players.TryGetSessionById(userId, out var session))
            return null;

        if (session.AttachedEntity is not { Valid: true } attached)
            return null;

        // Дух либо уже стал наблюдателем, либо игрок ещё «сидит» в собственном трупе.
        if (!HasComp<GhostComponent>(attached) && attached != corpse)
            return null;

        if (!_mind.TryGetMind(session, out _, out var mind))
            return null;

        // Защита от чужого призрака: душа должна принадлежать именно этому телу.
        if (memory.MindOriginalEntity is not { } expected ||
            mind.OriginalOwnedEntity is not { } original ||
            !original.Equals(expected))
        {
            return null;
        }

        return session;
    }

    #endregion
}
