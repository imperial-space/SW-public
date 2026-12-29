using System.Numerics;
using Content.Client.Imperial.Medieval.CapturePoint.UI.MedievalWindow;
using Content.Client.Imperial.Medieval.UserInterface.Elements;
using Content.Client.Message;
using Content.Shared.Imperial.Medieval.SpeakWithDead;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.SpeakWithDead;

public sealed class SpeakWithDeadGhostWindow : MedievalWindow
{
    public event Action<string>? OnAnswer;
    public event Action? OnRefuse;

    private static readonly Color WindowBg = Color.FromHex("#15111e");
    private static readonly Color CardBg = Color.FromHex("#1d182b");
    private static readonly Color CardInset = Color.FromHex("#171321");
    private static readonly Color CardBorder = Color.FromHex("#5f4d87");
    private static readonly Color CardBorderSoft = Color.FromHex("#3c3152");
    private static readonly Color DividerColor = Color.FromHex("#554574");
    private static readonly Color Accent = Color.FromHex("#c9b8f5");
    private static readonly Color AccentBright = Color.FromHex("#eee7ff");
    private static readonly Color TextNormal = Color.FromHex("#d8d2e6");
    private static readonly Color TextDim = Color.FromHex("#a49bbd");
    private static readonly Color Warning = Color.FromHex("#e0b0b0");
    private static readonly Color InputBg = Color.FromHex("#100d18");
    private static readonly Color ButtonBg = Color.FromHex("#2b2142");
    private static readonly Color ButtonHover = Color.FromHex("#3d2f5e");
    private static readonly Color ButtonBorder = Color.FromHex("#8b76bd");

    private readonly LineEdit _input;
    private readonly RichTextLabel _info;
    private readonly List<RichTextLabel> _textLabels = new();
    private readonly int _questionNumber;
    private readonly int _maxQuestions;
    private float _remainingSeconds;
    private int _shownSeconds = -1;
    private bool _finished;

    public SpeakWithDeadGhostWindow(SpeakWithDeadGhostState state)
    {
        var cache = IoCManager.Resolve<IResourceCache>();
        Title = Loc.GetString("speak-with-dead-ghost-window-title");
        TitleFont = MedievalUiStyle.TitleFont(cache);
        MinSize = new Vector2(420, 360);
        SetSize = new Vector2(580, 560);
        Resizable = true;

        var textFont = MedievalUiStyle.TextFont(cache);

        var root = new PanelContainer
        {
            HorizontalExpand = true,
            VerticalExpand = true,
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = WindowBg,
                BorderColor = CardBorder,
                BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 12,
                ContentMarginRightOverride = 12,
                ContentMarginTopOverride = 12,
                ContentMarginBottomOverride = 12,
            }
        };

        var layout = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            HorizontalExpand = true,
            VerticalExpand = true,
        };

        // Вопрос и таймер.
        var prompt = MakeTextLabel();
        prompt.SetMarkup($"[color={AccentBright.ToHexNoAlpha()}]{FormattedMessage.EscapeText(Loc.GetString("speak-with-dead-ghost-prompt", ("caster", state.CasterName), ("question", state.Question)))}[/color]");

        var promptCard = MakeCard(CardBg, CardBorder, new Thickness(1), 10);
        promptCard.AddChild(prompt);
        layout.AddChild(promptCard);

        _info = MakeTextLabel();
        _questionNumber = Math.Clamp(state.QuestionNumber, 1, Math.Max(1, state.MaxQuestions));
        _maxQuestions = state.MaxQuestions;
        _remainingSeconds = Math.Max(0, state.TimeoutSeconds);
        UpdateProgress();

        var progressCard = MakeCard(CardInset, CardBorderSoft, new Thickness(2, 0, 0, 0), 8);
        progressCard.AddChild(_info);
        layout.AddChild(progressCard);

        layout.AddChild(MakeDivider());

        var details = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            HorizontalExpand = true,
        };

        var hasPreviousSection = false;

        if (state.History.Count > 0)
        {
            details.AddChild(MakeSectionHeader(Loc.GetString("speak-with-dead-ghost-history-header"), textFont));
            foreach (var entry in state.History)
            {
                var historyLabel = MakeTextLabel();
                historyLabel.SetMarkup($"[color={TextNormal.ToHexNoAlpha()}]{FormattedMessage.EscapeText(Loc.GetString("speak-with-dead-ghost-history-entry", ("question", entry.Question), ("answer", entry.Answer)))}[/color]");
                var historyCard = MakeCard(CardInset, CardBorderSoft, new Thickness(2, 0, 0, 0), 8);
                historyCard.AddChild(historyLabel);
                details.AddChild(historyCard);
            }

            hasPreviousSection = true;
        }

        if (state.Whispered)
        {
            if (hasPreviousSection)
                details.AddChild(MakeDivider());
            var whisperLabel = MakeTextLabel();
            whisperLabel.SetMarkup($"[color={Accent.ToHexNoAlpha()}]{FormattedMessage.EscapeText(Loc.GetString("speak-with-dead-ghost-whispered"))}[/color]");
            var whisperCard = MakeCard(CardBg, Accent, new Thickness(2, 0, 0, 0), 8);
            whisperCard.AddChild(whisperLabel);
            details.AddChild(whisperCard);
            hasPreviousSection = true;
        }

        if (hasPreviousSection)
            details.AddChild(MakeDivider());

        // Роль и отношение к спрашивающему.
        details.AddChild(MakeSectionHeader(Loc.GetString("speak-with-dead-ghost-role-header"), textFont));

        var rulesCard = MakeCard(CardBg, CardBorderSoft, new Thickness(1), 10);
        var rulesList = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 6,
            HorizontalExpand = true,
        };

        AddText(rulesList, Loc.GetString("speak-with-dead-ghost-rules", ("gender", state.Gender)), TextNormal);
        if (state.RecognizesKiller)
            AddText(rulesList, Loc.GetString("speak-with-dead-ghost-killer"), Warning);
        else if (state.Hostile)
            AddText(rulesList, Loc.GetString("speak-with-dead-ghost-hostile"), Warning);

        rulesCard.AddChild(rulesList);
        details.AddChild(rulesCard);

        details.AddChild(MakeDivider());

        // Подсказки памяти.
        details.AddChild(MakeSectionHeader(Loc.GetString("speak-with-dead-ghost-hints-header"), textFont));

        var hintsCard = MakeCard(CardBg, CardBorderSoft, new Thickness(1), 10);
        var hintsList = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            HorizontalExpand = true,
        };

        foreach (var hint in state.Hints)
            AddBullet(hintsList, hint);

        hintsCard.AddChild(hintsList);
        details.AddChild(hintsCard);

        var scroll = new ScrollContainer
        {
            HScrollEnabled = false,
            HorizontalExpand = true,
            VerticalExpand = true,
            Children =
            {
                details
            }
        };
        layout.AddChild(scroll);

        layout.AddChild(MakeDivider());

        // Ввод ответа.
        var inputCard = MakeCard(CardInset, CardBorder, new Thickness(1), 10);
        var inputLayout = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            HorizontalExpand = true,
        };

        _input = new LineEdit
        {
            HorizontalExpand = true,
            PlaceHolder = Loc.GetString("speak-with-dead-ghost-input-placeholder"),
            IsValid = s => s.Length <= state.MaxAnswerLength,
            StyleBoxOverride = new StyleBoxFlat
            {
                BackgroundColor = InputBg,
                BorderColor = CardBorder,
                BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 8,
                ContentMarginRightOverride = 8,
                ContentMarginTopOverride = 6,
                ContentMarginBottomOverride = 6,
            }
        };

        var answerButton = new GameButton(Loc.GetString("speak-with-dead-ghost-answer"), textFont, true);
        var refuseButton = new GameButton(Loc.GetString("speak-with-dead-ghost-refuse"), textFont, false);

        answerButton.OnPressed += _ => SubmitAnswer();
        _input.OnTextEntered += _ => SubmitAnswer();
        refuseButton.OnPressed += _ => SubmitRefuse();

        var buttons = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            HorizontalExpand = true,
        };
        answerButton.HorizontalExpand = true;
        refuseButton.HorizontalExpand = true;
        buttons.AddChild(answerButton);
        buttons.AddChild(refuseButton);

        inputLayout.AddChild(_input);
        inputLayout.AddChild(buttons);
        inputCard.AddChild(inputLayout);
        layout.AddChild(inputCard);

        root.AddChild(layout);
        Contents.AddChild(root);

        OnResized += UpdateTextWidths;
        UpdateTextWidths();
    }

    private void UpdateTextWidths()
    {
        var width = Size.X > 0 ? Size.X : SetSize.X;
        var maxWidth = Math.Max(220, width - 110);
        foreach (var label in _textLabels)
            label.MaxWidth = maxWidth;
    }

    private RichTextLabel MakeTextLabel()
    {
        var label = new RichTextLabel
        {
            MaxWidth = 520,
            HorizontalExpand = true,
        };
        _textLabels.Add(label);
        return label;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_finished || _remainingSeconds <= 0)
            return;

        _remainingSeconds = Math.Max(0, _remainingSeconds - args.DeltaSeconds);
        UpdateProgress();
    }

    private void UpdateProgress()
    {
        var seconds = (int) MathF.Ceiling(_remainingSeconds);
        if (seconds == _shownSeconds)
            return;

        _shownSeconds = seconds;
        _info.SetMarkup($"[color={Accent.ToHexNoAlpha()}]{FormattedMessage.EscapeText(Loc.GetString("speak-with-dead-ghost-progress", ("number", _questionNumber), ("max", _maxQuestions), ("seconds", seconds)))}[/color]");
    }

    private static PanelContainer MakeCard(Color background, Color border, Thickness borderThickness, int margin)
    {
        return new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = background,
                BorderColor = border,
                BorderThickness = borderThickness,
                ContentMarginLeftOverride = margin,
                ContentMarginRightOverride = margin,
                ContentMarginTopOverride = margin,
                ContentMarginBottomOverride = margin,
            }
        };
    }

    private static PanelContainer MakeDivider()
    {
        return new PanelContainer
        {
            HorizontalExpand = true,
            SetHeight = 1,
            Margin = new Thickness(0, 4, 0, 4),
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = DividerColor,
            }
        };
    }

    private static Label MakeSectionHeader(string text, Font font)
    {
        return new Label
        {
            Text = text,
            FontOverride = font,
            FontColorOverride = Accent,
            Margin = new Thickness(2, 2, 0, 0),
        };
    }

    private void AddText(BoxContainer container, string text, Color color)
    {
        var label = MakeTextLabel();
        label.SetMarkup($"[color={color.ToHexNoAlpha()}]{FormattedMessage.EscapeText(text)}[/color]");
        container.AddChild(label);
    }

    private void AddBullet(BoxContainer container, string text)
    {
        var label = MakeTextLabel();
        label.SetMarkup($"[color={Accent.ToHexNoAlpha()}]-[/color] [color={TextNormal.ToHexNoAlpha()}]{FormattedMessage.EscapeText(text)}[/color]");
        container.AddChild(label);
    }

    private void SubmitAnswer()
    {
        if (_finished)
            return;

        var text = _input.Text.Trim();
        if (text.Length == 0)
            return;

        _finished = true;
        OnAnswer?.Invoke(text);
    }

    private void SubmitRefuse()
    {
        if (_finished)
            return;

        _finished = true;
        OnRefuse?.Invoke();
    }

    private sealed class GameButton : Button
    {
        private readonly StyleBoxFlat _normal;
        private readonly StyleBoxFlat _hover;
        private readonly Color _textColor;
        private readonly Color _hoverTextColor;

        public GameButton(string text, Font font, bool primary)
        {
            Text = text;
            Label.FontOverride = font;
            Label.FontColorOverride = primary ? AccentBright : TextDim;
            _textColor = primary ? AccentBright : TextDim;
            _hoverTextColor = primary ? Color.White : AccentBright;

            _normal = new StyleBoxFlat
            {
                BackgroundColor = primary ? ButtonBg : CardBg,
                BorderColor = primary ? ButtonBorder : CardBorderSoft,
                BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 14,
                ContentMarginRightOverride = 14,
                ContentMarginTopOverride = 6,
                ContentMarginBottomOverride = 6,
            };

            _hover = new StyleBoxFlat
            {
                BackgroundColor = primary ? ButtonHover : CardInset,
                BorderColor = primary ? Accent : CardBorder,
                BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 14,
                ContentMarginRightOverride = 14,
                ContentMarginTopOverride = 6,
                ContentMarginBottomOverride = 6,
            };

            StyleBoxOverride = _normal;

            OnMouseEntered += _ =>
            {
                StyleBoxOverride = _hover;
                Label.FontColorOverride = _hoverTextColor;
            };

            OnMouseExited += _ =>
            {
                StyleBoxOverride = _normal;
                Label.FontColorOverride = _textColor;
            };
        }
    }
}
