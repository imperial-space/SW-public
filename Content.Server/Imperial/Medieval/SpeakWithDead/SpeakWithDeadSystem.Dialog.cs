using System.Linq;
using Content.Server.Chat.Systems;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Imperial.Medieval.CCVar;
using Content.Shared.Imperial.Medieval.SpeakWithDead;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Imperial.Medieval.SpeakWithDead;

public sealed partial class SpeakWithDeadSystem
{
    private sealed class ActiveDialog
    {
        public EntityUid Corpse;
        public EntityUid Caster;
        public EntityUid Amulet;
        public EntityUid? Aura;
        public ICommonSession CasterSession = default!;
        public int QuestionsLeft = MaxQuestions;
        public bool WaitingForGhost;
        public NetUserId? GhostUserId;
        public SpeakWithDeadGhostEui? GhostEui;
        public TimeSpan GhostDeadline;
        public TimeSpan LastActivity;
        public string PendingQuestion = string.Empty;
        public bool PendingWhisper;
        public readonly List<(string Question, string Answer)> History = new();
    }

    private readonly Dictionary<EntityUid, ActiveDialog> _dialogs = new();
    private readonly Dictionary<EntityUid, ActiveDialog> _casterDialogs = new();
    private readonly Dictionary<NetUserId, ActiveDialog> _ghostDialogs = new();

    private void InitializeDialog()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        foreach (var dialog in _dialogs.Values.ToList())
            EndDialog(dialog, announce: false, notifyGhost: false);

        _dialogs.Clear();
        _casterDialogs.Clear();
        _ghostDialogs.Clear();
    }

    private TimeSpan GetGhostTimeout()
    {
        var seconds = _cfg.GetCVar(MedievalCCVars.SpeakWithDeadGhostTimeout);
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 5f, 600f));
    }

    private TimeSpan GetIdleTimeout()
    {
        var seconds = _cfg.GetCVar(MedievalCCVars.SpeakWithDeadIdleTimeout);
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 10f, 3600f));
    }

    #region Caster chat

    /// <summary>
    /// Пока заклинание активно, любая произнесённая вслух фраза заклинателя становится вопросом трупу.
    /// </summary>
    private void OnEntitySpoke(EntitySpokeEvent args)
    {
        if (args.Channel != null)
            return;

        var plainMessage = UnescapeText(args.Message);
        RecordLifeLog(args.Source, plainMessage);

        if (!_casterDialogs.TryGetValue(args.Source, out var dialog))
            return;

        dialog.LastActivity = _timing.CurTime;
        HandleCasterQuestion(dialog, plainMessage, args.Whisper);
    }

    /// <summary>
    /// Запоминает последние реплики живого персонажа для вопросов «что ты знаешь о X».
    /// </summary>
    private void RecordLifeLog(EntityUid source, string message)
    {
        if (_mobState.IsDead(source))
            return;

        if (!TryComp<SpeakWithDeadComponent>(source, out var comp))
            return;

        var text = NormalizeText(message, MaxQuestionLength);
        if (text.Length == 0)
            return;

        comp.LifeLog.Add(text);
        if (comp.LifeLog.Count > MaxLifeLogEntries)
            comp.LifeLog.RemoveAt(0);

        RecordConversationPartner(source, comp);
    }

    private void HandleCasterQuestion(ActiveDialog dialog, string rawQuestion, bool whispered = false)
    {
        if (!_dialogs.TryGetValue(dialog.Corpse, out var current) || current != dialog)
            return;

        if (!IsDialogValid(dialog))
        {
            EndDialog(dialog, announce: true, notifyGhost: true);
            return;
        }

        if (dialog.WaitingForGhost)
        {
            _popup.PopupEntity(Loc.GetString("speak-with-dead-waiting"), dialog.Caster, dialog.Caster);
            return;
        }

        if (dialog.QuestionsLeft <= 0)
            return;

        var question = NormalizeText(rawQuestion, MaxQuestionLength);
        if (question.Length == 0)
            return;

        var memory = EnsureSnapshot(dialog.Corpse);
        if (!memory.TestAnswerMode)
            dialog.QuestionsLeft--;

        dialog.PendingQuestion = question;
        dialog.PendingWhisper = whispered;
        dialog.LastActivity = _timing.CurTime;

        // Трупы животных отвечают характерными звуками, без призрака и без человеческой речи.
        // Драконы считаются разумными и отвечают как обычные люди.
        var animalSpeech = IsDragon(dialog.Corpse) ? null : GetAnimalSpeech(dialog.Corpse);
        if (animalSpeech != null)
        {
            var animalAnswer = BuildAnimalAnswer(animalSpeech, IsHostile(dialog.Caster, memory));
            LogQa(dialog, question, animalAnswer, "animal");
            DeliverAnswer(dialog, animalAnswer, animalSound: true);
            return;
        }

        // Тестовый админский режим: отвечает оракул, даже если душа на связи, и без лимита вопросов.
        if (memory.TestAnswerMode)
        {
            var testAnswer = BuildOracleAnswerAvoidingRepeat(dialog, question, memory, dialog.Corpse, dialog.Caster);
            LogQa(dialog, question, testAnswer, "test");
            DeliverAnswer(dialog, testAnswer);
            return;
        }

        var ghostSession = FindGhostSession(dialog.Corpse, memory);

        if (ghostSession != null && !_ghostDialogs.ContainsKey(ghostSession.UserId))
        {
            var timeout = GetGhostTimeout();

            dialog.WaitingForGhost = true;
            dialog.GhostUserId = ghostSession.UserId;
            dialog.GhostDeadline = _timing.CurTime + timeout;
            _ghostDialogs[ghostSession.UserId] = dialog;

            NotifyGhostQuestion(dialog, memory, ghostSession, question, timeout);

            _adminLog.Add(LogType.Action, LogImpact.Low,
                $"Speak with Dead: {ToPrettyString(dialog.Caster):caster} asked {ToPrettyString(dialog.Corpse):corpse}: \"{question}\" (awaiting ghost)");
            return;
        }

        // Души нет на связи — отвечает оракул по прижизненной памяти.
        var oracle = BuildOracleAnswerAvoidingRepeat(dialog, question, memory, dialog.Corpse, dialog.Caster);
        LogQa(dialog, question, oracle, "oracle");
        DeliverAnswer(dialog, oracle);
    }

    private string BuildOracleAnswerAvoidingRepeat(
        ActiveDialog dialog,
        string question,
        SpeakWithDeadComponent memory,
        EntityUid corpse,
        EntityUid caster)
    {
        var hostile = IsHostile(caster, memory);
        var lastAnswer = dialog.History.Count > 0 ? dialog.History[^1].Answer : null;
        var answer = BuildOracleAnswer(question, memory, hostile, corpse, caster);

        for (var i = 0; i < 3 && !string.IsNullOrEmpty(lastAnswer) && answer == lastAnswer; i++)
            answer = BuildOracleAnswer(question, memory, hostile, corpse, caster);

        return answer;
    }

    private void NotifyGhostQuestion(
        ActiveDialog dialog,
        SpeakWithDeadComponent memory,
        ICommonSession ghostSession,
        string question,
        TimeSpan timeout)
    {
        var casterName = Name(dialog.Caster);
        var corpseName = string.IsNullOrEmpty(memory.DeadName) ? Name(dialog.Corpse) : memory.DeadName;
        var seconds = (int) MathF.Ceiling((float) timeout.TotalSeconds);
        var hostile = IsHostile(dialog.Caster, memory);
        var killer = RecognizesKiller(dialog.Caster, memory);

        var state = new SpeakWithDeadGhostState
        {
            CorpseName = corpseName,
            CasterName = StripIdSuffix(casterName),
            Question = question,
            Gender = memory.Gender,
            Hostile = hostile,
            RecognizesKiller = killer,
            Whispered = dialog.PendingWhisper,
            QuestionNumber = MaxQuestions - dialog.QuestionsLeft,
            MaxQuestions = MaxQuestions,
            MaxAnswerLength = MaxAnswerLength,
            TimeoutSeconds = seconds,
            Hints = BuildGhostHints(memory, corpseName),
            History = dialog.History
                .Select(h => new SpeakWithDeadGhostHistoryEntry { Question = h.Question, Answer = h.Answer })
                .ToList(),
        };

        var ghostEui = new SpeakWithDeadGhostEui(this, dialog.Corpse, state);
        dialog.GhostEui = ghostEui;
        _eui.OpenEui(ghostEui, ghostSession);

        if (ghostSession.AttachedEntity is { Valid: true } ghostEntity && HasComp<GhostComponent>(ghostEntity))
        {
            _popup.PopupEntity(
                Loc.GetString("speak-with-dead-ghost-popup", ("caster", casterName)),
                ghostEntity,
                ghostEntity);
        }
    }

    private List<string> BuildGhostHints(SpeakWithDeadComponent memory, string corpseName)
    {
        var hints = new List<string>
        {
            Loc.GetString("speak-with-dead-ghost-hint-name", ("name", corpseName)),
        };

        if (memory.Age is { } age)
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-age", ("age", age)));

        if (!string.IsNullOrEmpty(memory.JobName))
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-job", ("job", memory.JobName!)));

        if (!string.IsNullOrEmpty(memory.FactionName))
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-faction", ("faction", memory.FactionName!)));

        if (!string.IsNullOrEmpty(memory.Religion))
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-god", ("god", memory.Religion!)));

        if (!string.IsNullOrEmpty(memory.LastWords))
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-lastwords", ("words", memory.LastWords!)));

        if (!string.IsNullOrEmpty(memory.KillerName))
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-killer", ("killer", StripIdSuffix(memory.KillerName!))));
        else if (memory.Suicide)
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-suicide", ("gender", memory.Gender)));

        if (!string.IsNullOrEmpty(memory.LanguageName))
            hints.Add(Loc.GetString("speak-with-dead-ghost-hint-language", ("language", memory.LanguageName!)));

        return hints;
    }

    private void SendToGhostChat(ICommonSession session, string text, EntityUid? source = null)
    {
        var wrapped = $"[color={GhostChatColor.ToHex()}]{FormattedMessage.EscapeText(text)}[/color]";
        _chatManager.ChatMessageToOne(ChatChannel.Dead, text, wrapped, source ?? EntityUid.Invalid, false, session.Channel);
    }

    private void NotifyGhost(NetUserId userId, string key)
    {
        if (!_players.TryGetSessionById(userId, out var session))
            return;

        SendToGhostChat(session, Loc.GetString(key));
    }

    #endregion

    #region Ghost panel

    public void OnGhostAnswer(EntityUid corpse, SpeakWithDeadGhostEui eui, string text)
    {
        if (!_dialogs.TryGetValue(corpse, out var dialog))
            return;

        if (dialog.GhostEui != eui || !dialog.WaitingForGhost)
            return;

        var answer = NormalizeText(text, MaxAnswerLength);
        if (answer.Length == 0 || answer is "..." or "…" or "-")
        {
            OnGhostRefuse(corpse, eui);
            return;
        }

        dialog.GhostEui = null;
        dialog.WaitingForGhost = false;
        if (dialog.GhostUserId is { } ghostUserId)
            _ghostDialogs.Remove(ghostUserId);
        dialog.GhostUserId = null;
        eui.Close();

        if (!IsDialogValid(dialog))
        {
            EndDialog(dialog, announce: true, notifyGhost: false);
            return;
        }

        LogQa(dialog, dialog.PendingQuestion, answer, "ghost");
        DeliverAnswer(dialog, answer);
    }

    public void OnGhostRefuse(EntityUid corpse, SpeakWithDeadGhostEui eui)
    {
        if (!_dialogs.TryGetValue(corpse, out var dialog))
            return;

        if (dialog.GhostEui != eui || !dialog.WaitingForGhost)
            return;

        dialog.GhostEui = null;
        dialog.WaitingForGhost = false;
        if (dialog.GhostUserId is { } ghostUserId)
            _ghostDialogs.Remove(ghostUserId);
        dialog.GhostUserId = null;
        eui.Close();

        if (!IsDialogValid(dialog))
        {
            EndDialog(dialog, announce: true, notifyGhost: false);
            return;
        }

        LogQa(dialog, dialog.PendingQuestion, "(silence)", "ghost");
        DeliverAnswer(dialog, null);
    }

    public void OnGhostEuiClosed(EntityUid corpse, SpeakWithDeadGhostEui eui)
    {
        if (!_dialogs.TryGetValue(corpse, out var dialog))
            return;

        if (dialog.GhostEui != eui)
            return;

        dialog.GhostEui = null;

        if (!dialog.WaitingForGhost)
            return;

        dialog.WaitingForGhost = false;
        if (dialog.GhostUserId is { } ghostUserId)
            _ghostDialogs.Remove(ghostUserId);
        dialog.GhostUserId = null;

        // Призрак закрыл панельку, не ответив — отвечает оракул.
        var memory = EnsureSnapshot(corpse);
        var oracle = BuildOracleAnswerAvoidingRepeat(dialog, dialog.PendingQuestion, memory, dialog.Corpse, dialog.Caster);
        LogQa(dialog, dialog.PendingQuestion, oracle, "oracle");
        DeliverAnswer(dialog, oracle);
    }

    private void CloseGhostEui(ActiveDialog dialog)
    {
        var ghostEui = dialog.GhostEui;
        dialog.GhostEui = null;
        ghostEui?.Close();
    }

    private void DeliverAnswer(ActiveDialog dialog, string? answer, bool animalSound = false)
    {
        dialog.History.Add((dialog.PendingQuestion, string.IsNullOrEmpty(answer)
            ? Loc.GetString("speak-with-dead-silence")
            : answer));

        if (!string.IsNullOrEmpty(answer))
        {
            if (animalSound)
                EmoteText(dialog.Corpse, answer);
            else
                SpeakFromCorpse(dialog.Corpse, answer, dialog.PendingWhisper);
        }
        else
        {
            EmoteCorpse(dialog.Corpse, "speak-with-dead-silence-emote");
        }

        dialog.PendingWhisper = false;

        if (!Exists(dialog.Caster))
        {
            EndDialog(dialog, announce: true, notifyGhost: false);
            return;
        }

        if (dialog.QuestionsLeft <= 0)
            EndDialog(dialog, announce: true, notifyGhost: false);
    }

    private void LogQa(ActiveDialog dialog, string question, string answer, string source)
    {
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"Speak with Dead Q/A [{source}]: {ToPrettyString(dialog.Caster):caster} -> {ToPrettyString(dialog.Corpse):corpse}; Q: \"{question}\"; A: \"{answer}\"");
    }

    #endregion

    #region Lifecycle

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_dialogs.Count == 0)
            return;

        List<ActiveDialog>? expired = null;
        List<ActiveDialog>? timedOut = null;
        List<ActiveDialog>? idle = null;
        var now = _timing.CurTime;

        foreach (var dialog in _dialogs.Values)
        {
            if (!IsDialogValid(dialog))
            {
                (expired ??= new List<ActiveDialog>()).Add(dialog);
                continue;
            }

            if (dialog.WaitingForGhost && now >= dialog.GhostDeadline)
                (timedOut ??= new List<ActiveDialog>()).Add(dialog);

            if (now - dialog.LastActivity >= GetIdleTimeout())
                (idle ??= new List<ActiveDialog>()).Add(dialog);
        }

        if (expired != null)
        {
            foreach (var dialog in expired)
            {
                if (_dialogs.ContainsKey(dialog.Corpse))
                    EndDialog(dialog, announce: true, notifyGhost: true);
            }
        }

        if (timedOut != null)
        {
            foreach (var dialog in timedOut)
            {
                if (!_dialogs.TryGetValue(dialog.Corpse, out var current) ||
                    current != dialog ||
                    !dialog.WaitingForGhost)
                {
                    continue;
                }

                CloseGhostEui(dialog);

                if (dialog.GhostUserId is { } ghostUserId)
                {
                    _ghostDialogs.Remove(ghostUserId);
                    dialog.GhostUserId = null;
                    NotifyGhost(ghostUserId, "speak-with-dead-ghost-timeout");
                }

                dialog.WaitingForGhost = false;

                var memory = EnsureSnapshot(dialog.Corpse);
                var oracle = BuildOracleAnswerAvoidingRepeat(dialog, dialog.PendingQuestion, memory, dialog.Corpse, dialog.Caster);
                LogQa(dialog, dialog.PendingQuestion, oracle, "oracle-timeout");
                DeliverAnswer(dialog, oracle);
            }
        }

        if (idle != null)
        {
            foreach (var dialog in idle)
            {
                if (!_dialogs.TryGetValue(dialog.Corpse, out var current) || current != dialog)
                    continue;

                EndDialog(dialog, announce: true, notifyGhost: true);
                ApplyAmuletCooldown(dialog.Amulet);
            }
        }
    }

    private void EndDialog(ActiveDialog dialog, bool announce, bool notifyGhost)
    {
        if (_dialogs.TryGetValue(dialog.Corpse, out var current) && current == dialog)
            _dialogs.Remove(dialog.Corpse);

        if (_casterDialogs.TryGetValue(dialog.Caster, out var casterCurrent) && casterCurrent == dialog)
            _casterDialogs.Remove(dialog.Caster);

        CloseGhostEui(dialog);

        if (dialog.WaitingForGhost && dialog.GhostUserId is { } ghostUserId)
        {
            _ghostDialogs.Remove(ghostUserId);
            if (notifyGhost)
                NotifyGhost(ghostUserId, "speak-with-dead-ghost-cancelled");
        }

        dialog.WaitingForGhost = false;
        dialog.GhostUserId = null;

        if (dialog.Aura is { } aura && Exists(aura))
            QueueDel(aura);
        dialog.Aura = null;

        if (announce)
        {
            if (Exists(dialog.Corpse) && !TerminatingOrDeleted(dialog.Corpse))
            {
                var xform = Transform(dialog.Corpse);
                var gridTerminating = xform.GridUid is { } grid && TerminatingOrDeleted(grid);
                var mapTerminating = xform.MapUid is { } map && TerminatingOrDeleted(map);
                if (!gridTerminating && !mapTerminating)
                {
                    EmoteCorpse(dialog.Corpse, "speak-with-dead-end-emote");
                    _audio.PlayPvs(SleepSound, xform.Coordinates);
                }
            }

            if (Exists(dialog.Caster) && !TerminatingOrDeleted(dialog.Caster) && !_mobState.IsDead(dialog.Caster))
                EmoteEntity(dialog.Caster, "speak-with-dead-amulet-end-emote");
        }
    }

    private bool IsDialogValid(ActiveDialog dialog)
    {
        if (!Exists(dialog.Corpse) || TerminatingOrDeleted(dialog.Corpse))
            return false;

        if (!_mobState.IsDead(dialog.Corpse))
            return false;

        if (!Exists(dialog.Caster) || _mobState.IsDead(dialog.Caster))
            return false;

        if (!_transform.InRange(dialog.Caster, dialog.Corpse, DialogRange))
            return false;

        return true;
    }

    #endregion
}
