using Content.Shared.Actions;
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.SpeakWithDead;

/// <summary>
/// Событие действия амулета «Разговор с мёртвыми».
/// </summary>
public sealed partial class SpeakWithDeadActionEvent : EntityTargetActionEvent;

[Serializable, NetSerializable]
public struct SpeakWithDeadGhostHistoryEntry
{
    public string Question;
    public string Answer;
}

/// <summary>
/// Состояние панельки, которую видит призрак, отвечая на вопрос.
/// </summary>
[Serializable, NetSerializable]
public sealed class SpeakWithDeadGhostState : EuiStateBase
{
    public string CorpseName = string.Empty;
    public string CasterName = string.Empty;
    public string Question = string.Empty;
    public string Gender = "male";
    public bool Hostile;
    public bool RecognizesKiller;
    public bool Whispered;
    public int QuestionNumber;
    public int MaxQuestions;
    public int MaxAnswerLength;
    public int TimeoutSeconds;
    public List<string> Hints = new();
    public List<SpeakWithDeadGhostHistoryEntry> History = new();
}

[Serializable, NetSerializable]
public sealed class SpeakWithDeadAnswerMessage : EuiMessageBase
{
    public string Text = string.Empty;

    public SpeakWithDeadAnswerMessage(string text)
    {
        Text = text;
    }
}

[Serializable, NetSerializable]
public sealed class SpeakWithDeadRefuseMessage : EuiMessageBase;
