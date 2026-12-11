using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Content.Server.Administration;
using Content.Server.Imperial.DayTime;
using Content.Server.Imperial.Medieval.GameTicking.Rules;
using Content.Shared.Administration;
using Content.Shared.Alert;
using Content.Shared.DayTime;
using Content.Shared.FixedPoint;
using Content.Shared.Imperial.DayTime;
using Content.Shared.Imperial.Medieval.Lycantropy;
using Content.Shared.Mobs;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Imperial.Medieval.Lycantropy;

public sealed partial class LycantropySystem
{
    private static readonly ProtoId<AlertPrototype> AlertCureActive = "MedievalLycantropyCureActive";
    private static readonly EntProtoId<MindRoleComponent> WerewolfMindRoleId = "MindRoleWerewolf";
    private static readonly EntProtoId WolfMorphRewardActionId = "LycantropyWolfMorphAction";
    private static readonly EntProtoId PolymorphWerewolfActionId = "PolymorphWerewolfAction";
    private static readonly FixedPoint2 CureDoseAmount = FixedPoint2.New(5);
    private static readonly TimeSpan CurePopupCooldown = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CureMetabolizeIdleTimeout = TimeSpan.FromSeconds(3.5);
    private static readonly TimeSpan CureMetabolizeMaxWait = TimeSpan.FromSeconds(14);

    private readonly Dictionary<EntityUid, TimeSpan> _curePopupCooldowns = new();
    private TimeSpan? _cureTestDurationOverride;

    private void InitializeCure()
    {
        SubscribeLocalEvent<MetaDataComponent, LycantropyCureMetabolizeEvent>(OnCureMetabolize);
        SubscribeLocalEvent<LycantropyCureTreatmentComponent, ComponentStartup>(OnCureTreatmentStartup);
        SubscribeLocalEvent<LycantropyCureTreatmentComponent, ComponentShutdown>(OnCureTreatmentShutdown);
        SubscribeLocalEvent<LycantropyCureTreatmentComponent, MobStateChangedEvent>(OnCureTreatmentMobStateChanged);
        SubscribeLocalEvent<DayCycleStageChangedEvent>(OnCureDayStageChanged);

        _console.RegisterCommand("lycancure_duration",
            Loc.GetString("cmd-lycancure-duration-desc"),
            Loc.GetString("cmd-lycancure-duration-help"),
            CureDurationCommand);

        _console.RegisterCommand("lycancure_step",
            Loc.GetString("cmd-lycancure-step-desc"),
            Loc.GetString("cmd-lycancure-step-help"),
            CureStepCommand);
    }

    public bool IsProtectedByCureTreatment(EntityUid uid)
    {
        return HasComp<LycantropyCureTreatmentComponent>(uid) &&
               !_mobState.IsCritical(uid) &&
               !_mobState.IsDead(uid);
    }

    public bool IsProtectedFromBloodMoonByCure(EntityUid uid)
    {
        return TryComp<LycantropyCureTreatmentComponent>(uid, out var comp) &&
               !comp.ProtectionDisabledByCrit &&
               !_mobState.IsCritical(uid) &&
               !_mobState.IsDead(uid);
    }

    private void UpdateCure(TimeSpan curTime)
    {
        var query = EntityQueryEnumerator<LycantropyCureBufferComponent>();
        while (query.MoveNext(out var uid, out var buffer))
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid))
                continue;

            if (buffer.Amount <= FixedPoint2.Zero ||
                buffer.Amount >= CureDoseAmount ||
                buffer.InsufficientPopupShown)
            {
                continue;
            }

            if (curTime - buffer.LastMetabolizeTime < CureMetabolizeIdleTimeout &&
                curTime - buffer.FirstMetabolizeTime < CureMetabolizeMaxWait)
            {
                continue;
            }

            buffer.InsufficientPopupShown = true;
            var needed = (CureDoseAmount - buffer.Amount).Float();
            _popup.PopupEntity(
                Loc.GetString("popup-lycantropy-cure-need-more", ("amount", $"{needed:0.#}")),
                uid,
                uid);
        }

        UpdateTimerFallbackTreatments(curTime);
    }

    private void UpdateTimerFallbackTreatments(TimeSpan curTime)
    {
        var active = new List<(EntityUid Uid, LycantropyCureTreatmentComponent Comp)>();
        var treatmentQuery = EntityQueryEnumerator<LycantropyCureTreatmentComponent>();
        while (treatmentQuery.MoveNext(out var uid, out var comp))
        {
            if (comp.UsesTimerFallback)
                active.Add((uid, comp));
        }

        foreach (var (uid, comp) in active)
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid))
            {
                CancelCureTreatment(uid);
                continue;
            }

            if (curTime >= comp.ExpectedEndTime)
            {
                CompleteCureTreatmentCheck(uid, comp);
                continue;
            }

            if (!comp.MidpointNotified && IsDose2Unlocked(comp, curTime))
            {
                comp.MidpointNotified = true;
                if (comp.DosesCompleted < 2)
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose2-ready"), uid, uid);
            }

            if (!comp.FinalWindowNotified && IsDose3Unlocked(comp, curTime))
            {
                comp.FinalWindowNotified = true;
                if (comp.DosesCompleted < 3)
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose3-ready"), uid, uid);
            }
        }
    }

    public void CancelCureTreatment(EntityUid uid, string? popupKey = null)
    {
        RemComp<LycantropyCureBufferComponent>(uid);

        if (!RemComp<LycantropyCureTreatmentComponent>(uid))
            return;

        _alerts.ClearAlert(uid, AlertCureActive);

        if (!string.IsNullOrEmpty(popupKey) && !TerminatingOrDeleted(uid))
            _popup.PopupEntity(Loc.GetString(popupKey), uid, uid);
    }

    private void OnCureTreatmentStartup(EntityUid uid, LycantropyCureTreatmentComponent comp, ComponentStartup args)
    {
        _alerts.ShowAlert(uid, AlertCureActive, cooldown: (comp.StartTime, comp.ExpectedEndTime));
    }

    private void OnCureTreatmentShutdown(EntityUid uid, LycantropyCureTreatmentComponent comp, ComponentShutdown args)
    {
        _alerts.ClearAlert(uid, AlertCureActive);
    }

    private void OnCureTreatmentMobStateChanged(EntityUid uid, LycantropyCureTreatmentComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
        {
            CancelCureTreatment(uid);
            return;
        }

        if (args.NewMobState == MobState.Critical && !comp.ProtectionDisabledByCrit)
        {
            comp.ProtectionDisabledByCrit = true;
            if (!TerminatingOrDeleted(uid))
                _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-crit-protection-lost"), uid, uid);
        }
    }

    private void OnCureMetabolize(EntityUid uid, MetaDataComponent meta, LycantropyCureMetabolizeEvent args)
    {
        if (TerminatingOrDeleted(uid) || _mobState.IsCritical(uid) || _mobState.IsDead(uid))
            return;

        if (HasComp<LycantropyProgenitorComponent>(uid))
            return;

        if (HasComp<WerewolfComponent>(uid))
        {
            ShowCureCooldownPopup(uid, "popup-lycantropy-cure-need-human");
            return;
        }

        if (!HasComp<LycantropyComponent>(uid) && !HasComp<LycantropyInfectedComponent>(uid))
        {
            ShowCureCooldownPopup(uid, "popup-lycantropy-cure-useless");
            return;
        }

        if (HasComp<LycantropyCureImmuneComponent>(uid))
        {
            ShowCureCooldownPopup(uid, "popup-lycantropy-cure-immune");
            return;
        }

        if (TryComp<LycantropyCureTreatmentComponent>(uid, out var treatment))
        {
            HandleActiveTreatmentDose(uid, treatment, args.Amount);
            return;
        }

        var curTime = _timing.CurTime;
        var buffer = EnsureComp<LycantropyCureBufferComponent>(uid);
        if (buffer.Amount <= FixedPoint2.Zero || curTime - buffer.LastMetabolizeTime > CureMetabolizeIdleTimeout)
        {
            buffer.FirstMetabolizeTime = curTime;
            buffer.InsufficientPopupShown = false;
        }

        buffer.Amount += args.Amount;
        buffer.LastMetabolizeTime = curTime;

        if (buffer.Amount < CureDoseAmount)
            return;

        RemComp<LycantropyCureBufferComponent>(uid);
        StartCureTreatment(uid);
    }

    private void HandleActiveTreatmentDose(EntityUid uid, LycantropyCureTreatmentComponent treatment, FixedPoint2 amount)
    {
        if (treatment.DosesCompleted >= 3)
        {
            ShowTreatmentEarlyPopup(uid, treatment, "popup-lycantropy-cure-all-doses-taken");
            return;
        }

        var curTime = _timing.CurTime;
        if (treatment.DosesCompleted == 1)
        {
            if (!IsDose2Unlocked(treatment, curTime))
            {
                ShowTreatmentEarlyPopup(uid, treatment, "popup-lycantropy-cure-too-early-dose2");
                return;
            }

            treatment.DoseBuffer += amount;
            if (treatment.DoseBuffer >= CureDoseAmount)
            {
                treatment.DosesCompleted = 2;
                treatment.DoseBuffer = FixedPoint2.Zero;
                _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose2-complete"), uid, uid);
            }

            return;
        }

        if (treatment.DosesCompleted == 2)
        {
            if (!IsDose3Unlocked(treatment, curTime))
            {
                ShowTreatmentEarlyPopup(uid, treatment, "popup-lycantropy-cure-too-early-dose3");
                return;
            }

            treatment.DoseBuffer += amount;
            if (treatment.DoseBuffer >= CureDoseAmount)
            {
                treatment.DosesCompleted = 3;
                treatment.DoseBuffer = FixedPoint2.Zero;
                _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose3-complete"), uid, uid);
            }
        }
    }

    private bool IsDose2Unlocked(LycantropyCureTreatmentComponent treatment, TimeSpan curTime)
    {
        if (treatment.UsesTimerFallback)
        {
            var halfDuration = TimeSpan.FromTicks((treatment.ExpectedEndTime - treatment.StartTime).Ticks / 2);
            return curTime >= treatment.StartTime + halfDuration;
        }

        return treatment.StagesElapsed >= treatment.TotalStagesInCycle;
    }

    private bool IsDose3Unlocked(LycantropyCureTreatmentComponent treatment, TimeSpan curTime)
    {
        if (treatment.UsesTimerFallback)
        {
            var threeQuarters = TimeSpan.FromTicks((treatment.ExpectedEndTime - treatment.StartTime).Ticks * 3 / 4);
            return curTime >= treatment.StartTime + threeQuarters;
        }

        var finalWindowStage = treatment.TotalStagesInCycle + Math.Max(1, treatment.TotalStagesInCycle / 2);
        return treatment.StagesElapsed >= finalWindowStage;
    }

    private void StartCureTreatment(EntityUid uid)
    {
        var (currentStage, stageCount, expectedEnd, hasDayTime) = GetCureStageScheduleInfo(null, 2);
        var now = _timing.CurTime;
        var useTimerFallback = !hasDayTime || _cureTestDurationOverride is { } over && over > TimeSpan.Zero;

        if (_cureTestDurationOverride is { } overrideDuration && overrideDuration > TimeSpan.Zero)
            expectedEnd = now + overrideDuration;

        var treatment = EnsureComp<LycantropyCureTreatmentComponent>(uid);
        treatment.TargetStage = currentStage;
        treatment.RemainingStageOccurrences = 2;
        treatment.TotalStagesInCycle = stageCount;
        treatment.StagesElapsed = 0;
        treatment.DosesCompleted = 1;
        treatment.DoseBuffer = FixedPoint2.Zero;
        treatment.StartTime = now;
        treatment.ExpectedEndTime = expectedEnd;
        treatment.MidpointNotified = false;
        treatment.FinalWindowNotified = false;
        treatment.UsesTimerFallback = useTimerFallback;

        _alerts.ShowAlert(uid, AlertCureActive, cooldown: (treatment.StartTime, treatment.ExpectedEndTime));
        _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-started"), uid, uid);
    }

    private void OnCureDayStageChanged(ref DayCycleStageChangedEvent args)
    {
        var active = new List<(EntityUid Uid, LycantropyCureTreatmentComponent Comp)>();
        var query = EntityQueryEnumerator<LycantropyCureTreatmentComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.UsesTimerFallback)
                active.Add((uid, comp));
        }

        foreach (var (uid, comp) in active)
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid))
            {
                CancelCureTreatment(uid);
                continue;
            }

            comp.StagesElapsed++;
            if (args.NextStage == comp.TargetStage)
                comp.RemainingStageOccurrences--;

            if (comp.RemainingStageOccurrences <= 0)
            {
                CompleteCureTreatmentCheck(uid, comp);
                continue;
            }

            var (_, _, expectedEnd, _) = GetCureStageScheduleInfo(comp.TargetStage, comp.RemainingStageOccurrences);
            comp.ExpectedEndTime = expectedEnd;
            _alerts.ShowAlert(uid, AlertCureActive, cooldown: (comp.StartTime, comp.ExpectedEndTime));

            var midpointStage = comp.TotalStagesInCycle;
            var finalWindowStage = comp.TotalStagesInCycle + Math.Max(1, comp.TotalStagesInCycle / 2);

            if (!comp.MidpointNotified && comp.StagesElapsed >= midpointStage)
            {
                comp.MidpointNotified = true;
                if (comp.DosesCompleted < 2)
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose2-ready"), uid, uid);
            }

            if (!comp.FinalWindowNotified && comp.StagesElapsed >= finalWindowStage)
            {
                comp.FinalWindowNotified = true;
                if (comp.DosesCompleted < 3)
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose3-ready"), uid, uid);
            }
        }
    }

    private void CompleteCureTreatmentCheck(EntityUid uid, LycantropyCureTreatmentComponent comp)
    {
        if (comp.DosesCompleted >= 3)
        {
            CureLycantrope(uid);
            return;
        }

        var effectiveUnits = Math.Clamp(comp.DosesCompleted * 5f + comp.DoseBuffer.Float(), 0f, 15f);
        var chance = Math.Clamp(effectiveUnits / 15f, 0f, 1f);

        if (chance > 0f && _random.Prob(chance))
        {
            CureLycantrope(uid);
            return;
        }

        CancelCureTreatment(uid, "popup-lycantropy-cure-failed-incomplete");
    }

    private void CureLycantrope(EntityUid uid)
    {
        var actionsToRemove = new HashSet<EntityUid>();
        var actionProtoIdsToRemove = new HashSet<string>
        {
            WolfMorphRewardActionId.Id,
            PolymorphWerewolfActionId.Id,
            SelectWerewolfFormActionId.Id,
            LycantropyProgressMenuActionId.Id,
        };

        if (TryComp<LycantropyComponent>(uid, out var lycan))
        {
            foreach (var actionUid in lycan.Actions.Values)
            {
                actionsToRemove.Add(actionUid);
            }

            foreach (var abilityId in lycan.Abilities)
            {
                if (!_proto.TryIndex(abilityId, out var abilityProto))
                    continue;

                foreach (var humanAction in abilityProto.HumanActions)
                {
                    actionProtoIdsToRemove.Add(humanAction.Id);
                }
            }
        }

        foreach (var (actionUid, _) in _actions.GetActions(uid).ToList())
        {
            var protoId = MetaData(actionUid).EntityPrototype?.ID;
            if (actionsToRemove.Contains(actionUid) ||
                protoId != null && actionProtoIdsToRemove.Contains(protoId))
            {
                _actions.RemoveAction(uid, actionUid);
            }
        }

        RemComp<LycantropyCureTreatmentComponent>(uid);
        RemComp<LycantropyCureBufferComponent>(uid);
        RemComp<LycantropyComponent>(uid);
        RemComp<LycantropyInfectedComponent>(uid);
        RemComp<LycantropyCrimsonTreeAuraComponent>(uid);
        RemComp<LycantropyProgenitorAuraComponent>(uid);
        RemComp<LycantropyRoarSpeedBuffComponent>(uid);
        RemComp<LycantropyRoarRegenBuffComponent>(uid);
        RemComp<WerewolfBloodFeelComponent>(uid);

        _inProgenitorAura.Remove(uid);
        _morphingEntities.Remove(uid);

        _alerts.ClearAlert(uid, AlertCureActive);
        _alerts.ClearAlert(uid, AlertProgenitorAura);
        _alerts.ClearAlert(uid, AlertRoarSpeed);
        _alerts.ClearAlert(uid, AlertRoarRegen);
        _alerts.ClearAlert(uid, "MedievalWerewolfTransformation");

        _telepathy.RemoveChannel(uid, "LycantropyTelepathy");

        if (_mind.TryGetMind(uid, out var mindId, out var mind))
        {
            _role.MindRemoveRole<LycantropyBriefingRoleComponent>((mindId, mind));
            _role.MindRemoveRole((mindId, mind), WerewolfMindRoleId);
        }

        EnsureComp<LycantropyCureImmuneComponent>(uid);

        _rule.EvaluateBloodMoonState(announce: true);
        RaiseInfectionProgressEvent(uid);
        _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-success"), uid, uid);
    }

    private (int CurrentStage, int StageCount, TimeSpan ExpectedEnd, bool HasDayTime) GetCureStageScheduleInfo(
        int? targetStageOverride,
        int remainingOccurrences)
    {
        var curTime = _timing.CurTime;
        DayTimeComponent? targetDayTime = null;
        var query = EntityQueryEnumerator<DayTimeComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.GroupID == MedievalLycantropyRuleSystem.DefaultDayTimeGroup)
            {
                targetDayTime = comp;
                break;
            }
        }

        if (targetDayTime == null)
            return (0, 10, curTime + TimeSpan.FromMinutes(10 * Math.Max(1, remainingOccurrences)), false);

        var durations = GetDayTimeStageDurations(targetDayTime);
        if (durations.Count == 0)
            return (targetDayTime.CurrentStage, 10, curTime + TimeSpan.FromMinutes(10 * Math.Max(1, remainingOccurrences)), false);

        var stageCount = durations.Count;
        var currentStage = Math.Clamp(targetDayTime.CurrentStage, 0, stageCount - 1);
        var targetStage = Math.Clamp(targetStageOverride ?? currentStage, 0, stageCount - 1);

        var remainingTime = targetDayTime.StageUpdateTime > curTime
            ? targetDayTime.StageUpdateTime - curTime
            : TimeSpan.Zero;

        var occurrencesLeft = Math.Max(1, remainingOccurrences);
        var idx = (currentStage + 1) % stageCount;
        var safety = 0;
        var maxSteps = stageCount * (occurrencesLeft + 2);

        while (occurrencesLeft > 0 && safety < maxSteps)
        {
            if (idx == targetStage)
            {
                occurrencesLeft--;
                if (occurrencesLeft <= 0)
                    break;
            }

            remainingTime += durations[idx];
            idx = (idx + 1) % stageCount;
            safety++;
        }

        return (currentStage, stageCount, curTime + remainingTime, true);
    }

    [AdminCommand(AdminFlags.Fun)]
    private void CureDurationCommand(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1 ||
            !double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ||
            seconds < 0)
        {
            shell.WriteError(Loc.GetString("cmd-lycancure-duration-help"));
            return;
        }

        if (seconds <= 0)
        {
            _cureTestDurationOverride = null;
            shell.WriteLine(Loc.GetString("cmd-lycancure-duration-reset"));
            return;
        }

        var duration = TimeSpan.FromSeconds(seconds);
        _cureTestDurationOverride = duration;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<LycantropyCureTreatmentComponent>();
        var updated = 0;
        while (query.MoveNext(out var uid, out var comp))
        {
            comp.UsesTimerFallback = true;
            comp.StartTime = now;
            comp.ExpectedEndTime = now + duration;
            _alerts.ShowAlert(uid, AlertCureActive, cooldown: (comp.StartTime, comp.ExpectedEndTime));
            updated++;
        }

        shell.WriteLine(Loc.GetString("cmd-lycancure-duration-set", ("seconds", seconds), ("count", updated)));
    }

    [AdminCommand(AdminFlags.Fun)]
    private void CureStepCommand(IConsoleShell shell, string argStr, string[] args)
    {
        var now = _timing.CurTime;
        var active = new List<(EntityUid Uid, LycantropyCureTreatmentComponent Comp)>();
        var query = EntityQueryEnumerator<LycantropyCureTreatmentComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            active.Add((uid, comp));
        }

        var stepped = 0;
        foreach (var (uid, comp) in active)
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid))
            {
                CancelCureTreatment(uid);
                continue;
            }

            if (!comp.MidpointNotified)
            {
                var total = comp.ExpectedEndTime > comp.StartTime
                    ? comp.ExpectedEndTime - comp.StartTime
                    : TimeSpan.FromSeconds(1200);
                var half = TimeSpan.FromTicks(total.Ticks / 2);

                comp.UsesTimerFallback = true;
                comp.StartTime = now - half;
                comp.ExpectedEndTime = comp.StartTime + total;
                comp.MidpointNotified = true;
                _alerts.ShowAlert(uid, AlertCureActive, cooldown: (comp.StartTime, comp.ExpectedEndTime));

                if (comp.DosesCompleted < 2)
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose2-ready"), uid, uid);

                stepped++;
                continue;
            }

            if (!comp.FinalWindowNotified)
            {
                var total = comp.ExpectedEndTime > comp.StartTime
                    ? comp.ExpectedEndTime - comp.StartTime
                    : TimeSpan.FromSeconds(1200);
                var threeQuarters = TimeSpan.FromTicks(total.Ticks * 3 / 4);

                comp.UsesTimerFallback = true;
                comp.StartTime = now - threeQuarters;
                comp.ExpectedEndTime = comp.StartTime + total;
                comp.FinalWindowNotified = true;
                _alerts.ShowAlert(uid, AlertCureActive, cooldown: (comp.StartTime, comp.ExpectedEndTime));

                if (comp.DosesCompleted < 3)
                    _popup.PopupEntity(Loc.GetString("popup-lycantropy-cure-dose3-ready"), uid, uid);

                stepped++;
                continue;
            }

            CompleteCureTreatmentCheck(uid, comp);
            stepped++;
        }

        shell.WriteLine(Loc.GetString("cmd-lycancure-step-done", ("count", stepped)));
    }

    private List<TimeSpan> GetDayTimeStageDurations(DayTimeComponent comp)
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

    private void ShowCureCooldownPopup(EntityUid uid, string locKey)
    {
        var curTime = _timing.CurTime;
        if (_curePopupCooldowns.TryGetValue(uid, out var nextTime) && curTime < nextTime)
            return;

        _curePopupCooldowns[uid] = curTime + CurePopupCooldown;
        _popup.PopupEntity(Loc.GetString(locKey), uid, uid);
    }

    private void ShowTreatmentEarlyPopup(EntityUid uid, LycantropyCureTreatmentComponent treatment, string locKey)
    {
        var curTime = _timing.CurTime;
        if (curTime < treatment.NextEarlyDosePopup)
            return;

        treatment.NextEarlyDosePopup = curTime + CurePopupCooldown;
        _popup.PopupEntity(Loc.GetString(locKey), uid, uid);
    }
}
