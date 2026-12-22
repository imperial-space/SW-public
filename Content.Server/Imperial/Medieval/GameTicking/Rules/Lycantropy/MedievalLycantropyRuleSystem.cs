using System;
using System.Collections.Generic;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.Imperial.DayTime;
using Content.Server.Imperial.Medieval.Lycantropy;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Server.Roles;
using Content.Shared.Alert;
using Content.Shared.DayTime;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Imperial.DayTime;
using Content.Shared.Imperial.Medieval.Calendar;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.GameTicking.Rules;

public sealed class MedievalLycantropyRuleSystem : GameRuleSystem<MedievalLycantropyRuleComponent>
{
    [Dependency] private readonly LycantropySystem _lycantropy = default!;
    [Dependency] private readonly PolymorphSystem _polymorph = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly LycantropyCrimsonTreeSystem _crimsonTree = default!;
    [Dependency] private readonly LycantropyProgenitorSystem _progenitor = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly RoleSystem _role = default!;

    private static readonly ProtoId<AlertPrototype> AlertMoon = "MedievalWerewolfTransformation";
    private static readonly ProtoId<LycantropyAbilityPrototype> ForceMorphAbilityId = "ForceMorph";

    public const int NightStartStage = 5;
    public const int NightEndStage = 10;
    public const string DefaultDayTimeGroup = "0";
    public const string BloodMoonPresetId = "bloody";

    private const short AlertSeverityDay = 0;
    private const short AlertSeverityNight = 1;

    private static readonly TimeSpan BloodMoonCheckInterval = TimeSpan.FromSeconds(1);

    public static bool IsBloodMoon = false;

    private int _curCycle = 0;
    private int _currentStage = 0;

    private TimeSpan _roundStartTime = TimeSpan.Zero;
    private TimeSpan _nextBloodMoonCheck = TimeSpan.Zero;
    private TimeSpan _phaseStartTime = TimeSpan.Zero;
    private TimeSpan _phaseEndTime = TimeSpan.Zero;

    private readonly Dictionary<EntityUid, (string PresetId, List<(Color color, TimeSpan time)> Stages)> _savedDayTimeState = new();

    public bool IsRegularNight => _currentStage >= NightStartStage && _currentStage < NightEndStage;
    public bool IsNight => IsBloodMoon || IsRegularNight;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DayCycleFinishedEvent>(OnDayCycleFinished);
        SubscribeLocalEvent<DayCycleStageChangedEvent>(OnDayStageChanged);
        SubscribeLocalEvent<RoundStartedEvent>(OnRoundStart);
        SubscribeLocalEvent<RoundEndedEvent>(OnRoundEnd);

        SubscribeLocalEvent<LycantropyComponent, ComponentStartup>(OnHumanStartup);
        SubscribeLocalEvent<LycantropyComponent, ComponentShutdown>(OnHumanShutdown);
        SubscribeLocalEvent<LycantropyComponent, WerewolfTransformAlertEvent>(OnHumanAlertClicked);

        SubscribeLocalEvent<WerewolfComponent, ComponentStartup>(OnWolfStartup);
        SubscribeLocalEvent<WerewolfComponent, ComponentShutdown>(OnWolfShutdown);
        SubscribeLocalEvent<WerewolfComponent, WerewolfTransformAlertEvent>(OnWolfAlertClicked);

        SubscribeLocalEvent<LycantropyBriefingRoleComponent, GetBriefingEvent>(OnGetBriefing);
        SubscribeLocalEvent<LycantropyHunterBriefingRoleComponent, GetBriefingEvent>(OnGetHunterBriefing);
        SubscribeLocalEvent<LycantropyInfectionProgressEvent>(OnInfectionProgress);
        SubscribeLocalEvent<CalendarSpawnAttemptEvent>(OnCalendarSpawnAttempt);
    }

    private void OnCalendarSpawnAttempt(ref CalendarSpawnAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (!TryGetActiveRule(out _, out var rule) ||
            string.IsNullOrWhiteSpace(rule.SpawnConditionId))
        {
            return;
        }

        if (!string.Equals(args.ConditionId, rule.SpawnConditionId, StringComparison.OrdinalIgnoreCase))
            return;

        if (_lycantropy.GetLivingLycanthropeCount() <= 0)
            args.Cancelled = true;
    }

    private bool HasTransformAura(EntityUid uid)
    {
        return HasComp<LycantropyCrimsonTreeAuraComponent>(uid) ||
               HasComp<LycantropyProgenitorAuraComponent>(uid);
    }

    private void OnGetBriefing(EntityUid uid, LycantropyBriefingRoleComponent comp, ref GetBriefingEvent args)
    {
        var briefing = BuildLycantropyBriefing();
        if (!string.IsNullOrWhiteSpace(briefing))
            args.Append(briefing);
    }

    private void OnGetHunterBriefing(EntityUid uid, LycantropyHunterBriefingRoleComponent comp, ref GetBriefingEvent args)
    {
        if (_role.MindHasRole<LycantropyBriefingRoleComponent>(args.Mind.Owner))
            return;

        var briefing = BuildLycantropyBriefing();
        if (!string.IsNullOrWhiteSpace(briefing))
            args.Append(briefing);
    }

    private string BuildLycantropyBriefing()
    {
        var stats = _lycantropy.GetInfectionStats();
        var percent = (int) Math.Round(stats.Ratio * 100f);

        var infectionLine = Loc.GetString(
            "character-info-lycantropy-infection",
            ("infected", stats.Infected),
            ("total", stats.Total),
            ("percent", percent));

        if (IsBloodMoon)
        {
            var activeLine = Loc.GetString("character-info-lycantropy-bloodmoon-active");
            return $"{infectionLine}\n{activeLine}";
        }

        if (!TryGetActiveRule(out _, out var rule))
            return infectionLine;

        string bloodMoonLine;
        if (stats.Infected <= 0 || stats.Ratio < rule.BloodMoonMinInfectionThreshold)
        {
            var minPercent = (int) Math.Round(rule.BloodMoonMinInfectionThreshold * 100f);
            bloodMoonLine = Loc.GetString("character-info-lycantropy-bloodmoon-not-enough", ("minPercent", minPercent));
        }
        else
        {
            var currentDay = _curCycle + 1;
            var requiredDay = GetRequiredBloodMoonDay(rule, stats.Ratio);
            var daysLeft = requiredDay - currentDay;

            if (daysLeft <= 0)
            {
                bloodMoonLine = IsRegularNight
                    ? Loc.GetString("character-info-lycantropy-bloodmoon-imminent")
                    : Loc.GetString("character-info-lycantropy-bloodmoon-tonight");
            }
            else
            {
                bloodMoonLine = Loc.GetString(
                    "character-info-lycantropy-bloodmoon-in-days",
                    ("days", daysLeft),
                    ("day", requiredDay));
            }
        }

        return $"{infectionLine}\n{bloodMoonLine}";
    }

    public float GetPointsMultiplier()
    {
        if (!IsBloodMoon)
            return 1f;

        if (TryGetActiveRule(out _, out var rule))
            return Math.Max(1f, rule.BloodMoonPointsMultiplier);

        return 2f;
    }

    public int GetRequiredBloodMoonDay(MedievalLycantropyRuleComponent rule, float infectedRatio)
    {
        if (infectedRatio < rule.BloodMoonMinInfectionThreshold)
            return int.MaxValue;

        if (infectedRatio > rule.BloodMoonImmediateInfectionThreshold)
            return 1;

        var span = rule.BloodMoonImmediateInfectionThreshold - rule.BloodMoonMinInfectionThreshold;
        if (span <= 0.0001f)
            return rule.BloodMoonBaseDay;

        var progress = Math.Clamp((infectedRatio - rule.BloodMoonMinInfectionThreshold) / span, 0f, 1f);
        var maxShift = Math.Max(0, rule.BloodMoonBaseDay - rule.BloodMoonEarliestScheduledDay);
        var shift = (int) Math.Floor(progress * maxShift);

        return Math.Max(rule.BloodMoonEarliestScheduledDay, rule.BloodMoonBaseDay - shift);
    }

    public bool IsCurseBlockedForNormalTransforms()
    {
        if (IsBloodMoon)
            return false;

        if (TryGetActiveRule(out _, out var rule))
            return rule.RemainingBlockedNights > 0 || rule.BlockNightStartsThisCycle;

        return false;
    }

    public bool CanHumanTransformNormally(EntityUid uid)
    {
        if (!_mobState.IsAlive(uid))
            return false;

        if (HasTransformAura(uid))
            return true;

        if (IsCurseBlockedForNormalTransforms())
            return false;

        return IsNight || HasForceMorphAbility(uid);
    }

    private bool HasForceMorphAbility(EntityUid uid)
    {
        if (TryComp<LycantropyComponent>(uid, out var lycan) && lycan.Abilities.Contains(ForceMorphAbilityId))
            return true;

        if (TryComp<PolymorphedEntityComponent>(uid, out var polymorphed) &&
            polymorphed.Parent is { } parent &&
            TryComp<LycantropyComponent>(parent, out var parentLycan) &&
            parentLycan.Abilities.Contains(ForceMorphAbilityId))
        {
            return true;
        }

        return false;
    }

    public void ApplyProgenitorDeathCursePenalty(int? nightsOverride = null)
    {
        if (IsBloodMoon)
            return;

        if (!TryGetActiveRule(out var uid, out var rule))
            return;

        var nights = Math.Max(0, nightsOverride ?? rule.CurseBlockedNightsDefault);
        if (nights <= 0)
            return;

        rule.RemainingBlockedNights = Math.Max(rule.RemainingBlockedNights, nights);

        if (IsRegularNight)
            rule.BlockNightStartsThisCycle = true;

        _popup.PopupEntity(
            Loc.GetString("popup-lycantropy-curse-weakened", ("nights", rule.RemainingBlockedNights)),
            uid,
            uid);

        UpdateAllAlerts();
    }

    private bool TryGetActiveRule(out EntityUid ruleUid, out MedievalLycantropyRuleComponent rule)
    {
        var query = EntityQueryEnumerator<MedievalLycantropyRuleComponent, GameRuleComponent>();
        while (query.MoveNext(out var uid, out var comp, out var gameRule))
        {
            if (!GameTicker.IsGameRuleActive(uid, gameRule))
                continue;

            ruleUid = uid;
            rule = comp;
            return true;
        }

        ruleUid = default;
        rule = default!;
        return false;
    }

    private void OnInfectionProgress(ref LycantropyInfectionProgressEvent ev)
    {
        if (!TryGetActiveRule(out _, out var rule))
            return;

        EvaluateBloodMoonState(announce: true);

        if (!rule.BarrierBreachAnnounced && ev.InfectedRatio >= rule.BarrierBreachInfectionThreshold)
        {
            rule.BarrierBreachAnnounced = true;

            var percent = (int) Math.Round(ev.InfectedRatio * 100f);
            _chat.DispatchGlobalAnnouncement(
                Loc.GetString("medieval-magic-barrier-lycantropy-breach",
                    ("percent", percent),
                    ("infected", ev.InfectedCount),
                    ("total", ev.TotalRolePlayers)),
                playSound: true,
                colorOverride: Color.FromHex("#C83E4D"),
                sender: Loc.GetString("medieval-magic-barrier-sender"));
        }
    }

    public void EvaluateBloodMoonState(bool announce)
    {
        if (!TryGetActiveRule(out _, out var rule))
            return;

        var livingLycanthropes = _lycantropy.GetLivingLycanthropeCount();
        if (livingLycanthropes <= 0)
        {
            if (IsBloodMoon)
                DeactivateBloodMoon(announceCancel: announce);

            return;
        }

        rule.HasSeenLivingLycanthrope = true;

        if (!IsRegularNight)
        {
            if (IsBloodMoon)
                DeactivateBloodMoon(announceCancel: false);

            return;
        }

        var stats = _lycantropy.GetInfectionStats();
        var currentDay = _curCycle + 1;
        var shouldBeBloodMoon = stats.Infected > 0 &&
                                stats.Ratio >= rule.BloodMoonMinInfectionThreshold &&
                                (stats.Ratio > rule.BloodMoonImmediateInfectionThreshold ||
                                 currentDay >= GetRequiredBloodMoonDay(rule, stats.Ratio));

        if (shouldBeBloodMoon && !IsBloodMoon)
        {
            ActivateBloodMoon(rule, announce);
        }
        else if (!shouldBeBloodMoon && IsBloodMoon)
        {
            DeactivateBloodMoon(announceCancel: announce);
        }
    }

    private void ActivateBloodMoon(MedievalLycantropyRuleComponent rule, bool announce)
    {
        IsBloodMoon = true;
        ApplyBloodMoonLighting(string.IsNullOrWhiteSpace(rule.BloodMoonPresetId) ? BloodMoonPresetId : rule.BloodMoonPresetId);

        _lycantropy.ForceMorphAllForBloodMoon();
        UpdateAllAlerts();

        if (announce)
        {
            _chat.DispatchGlobalAnnouncement(
                Loc.GetString("announcement-lycantropy-bloodmoon-started"),
                playSound: true,
                colorOverride: Color.FromHex("#C83E4D"),
                sender: Loc.GetString("announcement-lycantropy-sender"));
        }
    }

    private void DeactivateBloodMoon(bool announceCancel)
    {
        if (!IsBloodMoon)
            return;

        IsBloodMoon = false;
        RestoreDayTimeLighting();
        UpdateAllAlerts();

        if (announceCancel)
        {
            _chat.DispatchGlobalAnnouncement(
                Loc.GetString("announcement-lycantropy-bloodmoon-cancelled"),
                playSound: true,
                colorOverride: Color.FromHex("#C83E4D"),
                sender: Loc.GetString("announcement-lycantropy-sender"));
        }
    }

    private void ApplyBloodMoonLighting(string presetId)
    {
        if (!_proto.TryIndex<DayTimePrototype>(presetId, out var proto) || proto.ColorStages.Count == 0)
            return;

        var query = EntityQueryEnumerator<DayTimeComponent>();
        while (query.MoveNext(out var uid, out var dayTime))
        {
            if (dayTime.GroupID != DefaultDayTimeGroup)
                continue;

            if (dayTime.StageColorTimeData.Count == 0 &&
                _proto.TryIndex<DayTimePrototype>(dayTime.PresetID, out var currentProto) &&
                currentProto.ColorStages.Count == currentProto.TimeStages.Count)
            {
                for (var i = 0; i < currentProto.TimeStages.Count; i++)
                {
                    dayTime.StageColorTimeData.Add((Color.FromHex(currentProto.ColorStages[i]), TimeSpan.FromSeconds(currentProto.TimeStages[i])));
                }
            }

            if (dayTime.StageColorTimeData.Count == 0)
                continue;

            if (!_savedDayTimeState.ContainsKey(uid))
            {
                _savedDayTimeState[uid] = (dayTime.PresetID, new List<(Color color, TimeSpan time)>(dayTime.StageColorTimeData));
            }

            var endStage = Math.Min(NightEndStage, dayTime.StageColorTimeData.Count);
            for (var i = NightStartStage; i < endStage; i++)
            {
                var colorIdx = Math.Clamp(i - NightStartStage, 0, proto.ColorStages.Count - 1);
                var bloodColor = Color.FromHex(proto.ColorStages[colorIdx]);
                dayTime.StageColorTimeData[i] = (bloodColor, dayTime.StageColorTimeData[i].time);
            }

            if (dayTime.CurrentStage >= NightStartStage && dayTime.CurrentStage < endStage)
            {
                dayTime.ColorTo = dayTime.StageColorTimeData[dayTime.CurrentStage].color;
            }
        }
    }

    private void RestoreDayTimeLighting()
    {
        foreach (var (uid, saved) in _savedDayTimeState)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<DayTimeComponent>(uid, out var dayTime))
                continue;

            dayTime.PresetID = saved.PresetId;
            dayTime.StageColorTimeData.Clear();
            dayTime.StageColorTimeData.AddRange(saved.Stages);

            if (dayTime.CurrentStage >= 0 && dayTime.CurrentStage < dayTime.StageColorTimeData.Count)
            {
                dayTime.ColorTo = dayTime.StageColorTimeData[dayTime.CurrentStage].color;
            }
        }

        _savedDayTimeState.Clear();
    }

    private void OnRoundStart(RoundStartedEvent args)
    {
        _curCycle = 0;
        _currentStage = 0;
        _roundStartTime = _timing.CurTime;
        _nextBloodMoonCheck = _roundStartTime + BloodMoonCheckInterval;
        _phaseStartTime = TimeSpan.Zero;
        _phaseEndTime = TimeSpan.Zero;
        IsBloodMoon = false;
        _savedDayTimeState.Clear();

        var ruleQuery = EntityQueryEnumerator<MedievalLycantropyRuleComponent>();
        while (ruleQuery.MoveNext(out _, out var rule))
        {
            rule.RemainingBlockedNights = 0;
            rule.BlockNightStartsThisCycle = false;
            rule.BarrierBreachAnnounced = false;
            rule.HasSeenLivingLycanthrope = false;
            rule.CalendarEventsDisabled = false;
        }

        SyncInternalTimer(isStageChangeEvent: false);
    }

    private void OnRoundEnd(RoundEndedEvent args)
    {
        IsBloodMoon = false;
        _savedDayTimeState.Clear();
        ClearAllTransformationAlerts();
    }

    #region Human Handlers (LycantropyComponent)

    private void OnHumanStartup(EntityUid uid, LycantropyComponent component, ComponentStartup args)
    {
        RemComp<LycantropyRevealSightComponent>(uid);
        _crimsonTree.SyncEntityAura(uid);
        _lycantropy.SyncProgenitorAura(uid);
        _progenitor.SyncHumanRewards(uid);

        if (_phaseEndTime <= _timing.CurTime)
            SyncInternalTimer(isStageChangeEvent: false);

        UpdateHumanAlert(uid);
        _lycantropy.RaiseInfectionProgressEvent(uid);
    }

    private void OnHumanShutdown(EntityUid uid, LycantropyComponent component, ComponentShutdown args)
    {
        _alerts.ClearAlert(uid, AlertMoon);
    }

    private void OnHumanAlertClicked(EntityUid uid, LycantropyComponent component, WerewolfTransformAlertEvent args)
    {
        if (args.Handled || !CanHumanTransformNormally(uid))
            return;

        if (_lycantropy.HasEquippedCrossProtection(uid))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("popup-lycantropy-cross-protected"), uid, uid);
            return;
        }

        args.Handled = true;
        _lycantropy.CancelCureTreatment(uid, "popup-lycantropy-cure-interrupted-morph");
        _lycantropy.Morph(uid, component);
    }

    #endregion

    #region Werewolf Handlers (WerewolfComponent)

    private void OnWolfStartup(EntityUid uid, WerewolfComponent component, ComponentStartup args)
    {
        RemComp<LycantropyRevealSightComponent>(uid);
        _crimsonTree.SyncEntityAura(uid);
        _lycantropy.SyncProgenitorAura(uid);
        _progenitor.SyncWolfRewards(uid);

        if (_phaseEndTime <= _timing.CurTime)
            SyncInternalTimer(isStageChangeEvent: false);

        UpdateWolfAlert(uid);
    }

    private void OnWolfShutdown(EntityUid uid, WerewolfComponent component, ComponentShutdown args)
    {
        _alerts.ClearAlert(uid, AlertMoon);
    }

    private void OnWolfAlertClicked(EntityUid uid, WerewolfComponent component, WerewolfTransformAlertEvent args)
    {
        var inTransformAura = HasTransformAura(uid);
        var hasForceMorph = HasForceMorphAbility(uid);
        if (args.Handled || IsBloodMoon || (!inTransformAura && !hasForceMorph && IsNight) || !_mobState.IsAlive(uid))
            return;

        args.Handled = true;

        _polymorph.Revert(uid);
        UpdateAllAlerts();
    }

    #endregion

    private void OnDayCycleFinished(ref DayCycleFinishedEvent args)
    {
        _curCycle++;

        if (TryGetActiveRule(out _, out var rule))
        {
            if (rule.BlockNightStartsThisCycle)
            {
                rule.BlockNightStartsThisCycle = false;
            }
            else if (rule.RemainingBlockedNights > 0)
            {
                rule.RemainingBlockedNights = Math.Max(0, rule.RemainingBlockedNights - 1);
            }
        }

        EvaluateBloodMoonState(announce: true);
        UpdateAllAlerts();
    }

    private void OnDayStageChanged(ref DayCycleStageChangedEvent args)
    {
        _currentStage = args.NextStage;

        if (_currentStage == NightEndStage)
        {
            if (IsBloodMoon)
                DeactivateBloodMoon(announceCancel: false);

            _lycantropy.OnNightEnded();
        }
        else if (IsRegularNight)
        {
            EvaluateBloodMoonState(announce: true);
            if (IsBloodMoon)
                _lycantropy.ForceMorphAllForBloodMoon();
        }

        SyncInternalTimer(isStageChangeEvent: true);
        UpdateAllAlerts();
    }

    private void SyncInternalTimer(bool isStageChangeEvent)
    {
        DayTimeComponent? targetDayTime = null;
        var query = EntityQueryEnumerator<DayTimeComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.GroupID == DefaultDayTimeGroup)
            {
                targetDayTime = comp;
                break;
            }
        }

        if (targetDayTime == null)
            return;

        var stageDurations = GetStageDurations(targetDayTime);
        if (stageDurations.Count == 0)
            return;

        _currentStage = Math.Clamp(targetDayTime.CurrentStage, 0, stageDurations.Count - 1);
        var curTime = _timing.CurTime;

        var currentStageDuration = stageDurations[_currentStage];
        var elapsedInCurrentStage = TimeSpan.Zero;

        if (!isStageChangeEvent && targetDayTime.StageUpdateTime > curTime)
        {
            var remainingInCurrent = targetDayTime.StageUpdateTime - curTime;
            if (remainingInCurrent < currentStageDuration)
                elapsedInCurrentStage = currentStageDuration - remainingInCurrent;
        }

        int phaseStartStage;
        int phaseTargetStage;

        if (_currentStage >= NightStartStage && _currentStage < NightEndStage)
        {
            phaseStartStage = NightStartStage;
            phaseTargetStage = NightEndStage;
        }
        else
        {
            phaseStartStage = NightEndStage;
            phaseTargetStage = NightStartStage;
        }

        var elapsedBeforeCurrentStage = GetDurationBetweenStages(stageDurations, phaseStartStage, _currentStage);
        var totalPhaseDuration = GetDurationBetweenStages(stageDurations, phaseStartStage, phaseTargetStage);

        _phaseStartTime = curTime - (elapsedBeforeCurrentStage + elapsedInCurrentStage);
        _phaseEndTime = _phaseStartTime + totalPhaseDuration;
    }

    private List<TimeSpan> GetStageDurations(DayTimeComponent comp)
    {
        var list = new List<TimeSpan>();

        if (comp.StageColorTimeData.Count > 0)
        {
            foreach (var item in comp.StageColorTimeData)
            {
                list.Add(item.time);
            }

            return list;
        }

        if (_proto.TryIndex<DayTimePrototype>(comp.PresetID, out var proto))
        {
            foreach (var sec in proto.TimeStages)
            {
                list.Add(TimeSpan.FromSeconds(sec));
            }
        }

        return list;
    }

    private TimeSpan GetDurationBetweenStages(List<TimeSpan> stages, int fromStage, int toStage)
    {
        var total = TimeSpan.Zero;
        var count = stages.Count;
        if (count == 0)
            return total;

        var idx = fromStage % count;
        var target = toStage % count;
        var safety = 0;

        while (idx != target && safety < count)
        {
            total += stages[idx];
            idx = (idx + 1) % count;
            safety++;
        }

        return total;
    }

    public void UpdateAllAlerts()
    {
        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out _))
        {
            UpdateHumanAlert(uid);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent>();
        while (wolfQuery.MoveNext(out var uid, out _))
        {
            UpdateWolfAlert(uid);
        }
    }

    private void UpdateHumanAlert(EntityUid uid)
    {
        var canTransform = CanHumanTransformNormally(uid);
        var severity = canTransform ? AlertSeverityNight : AlertSeverityDay;

        if (canTransform)
        {
            _alerts.ShowAlert(uid, AlertMoon, severity, cooldown: null);
        }
        else
        {
            _alerts.ShowAlert(uid, AlertMoon, severity, cooldown: (_phaseStartTime, _phaseEndTime));
        }
    }

    private void UpdateWolfAlert(EntityUid uid)
    {
        var canRevert = !IsBloodMoon && (!IsNight || HasTransformAura(uid) || HasForceMorphAbility(uid));
        var severity = IsNight ? AlertSeverityNight : AlertSeverityDay;

        if (canRevert)
        {
            _alerts.ShowAlert(uid, AlertMoon, severity, cooldown: null);
        }
        else
        {
            _alerts.ShowAlert(uid, AlertMoon, severity, cooldown: (_phaseStartTime, _phaseEndTime));
        }
    }

    private void ClearAllTransformationAlerts()
    {
        var humanQuery = EntityQueryEnumerator<LycantropyComponent>();
        while (humanQuery.MoveNext(out var uid, out _))
        {
            _alerts.ClearAlert(uid, AlertMoon);
        }

        var wolfQuery = EntityQueryEnumerator<WerewolfComponent>();
        while (wolfQuery.MoveNext(out var uid, out _))
        {
            _alerts.ClearAlert(uid, AlertMoon);
        }
    }

    protected override void AppendRoundEndText(EntityUid uid, MedievalLycantropyRuleComponent component, GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(uid, component, gameRule, ref args);

        var werewolves = new List<EntityUid>();
        var query = EntityQueryEnumerator<LycantropyComponent>();
        while (query.MoveNext(out var ent, out _))
        {
            werewolves.Add(ent);
        }

        if (werewolves.Count == 0)
            return;

        args.AddLine(Loc.GetString("round-end-lycantropy-werewolf-count-summary",
            ("count", werewolves.Count)));

        foreach (var item in werewolves)
        {
            args.AddLine(Loc.GetString("round-end-lycantropy-werewolf-summary",
                ("name", Name(item))));
        }
    }

    protected override void ActiveTick(EntityUid uid, MedievalLycantropyRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        if (_timing.CurTime < _nextBloodMoonCheck)
            return;

        _nextBloodMoonCheck = _timing.CurTime + BloodMoonCheckInterval;
        EvaluateBloodMoonState(announce: true);

        if (IsBloodMoon)
            _lycantropy.ForceMorphAllForBloodMoon();
    }
}
