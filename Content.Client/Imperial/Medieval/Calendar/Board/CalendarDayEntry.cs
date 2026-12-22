using System.Numerics;
using Content.Shared.Imperial.Medieval.Calendar;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client.Imperial.Medieval.Calendar.Board.Elements;

public sealed class CalendarDayEntry : PanelContainer
{
    public CalendarDayEntry(
        int dayNumber,
        string eventId,
        bool isCurrentDay,
        string locKey = "calendar-board-day",
        string? predictionText = null)
    {
        var prototypeManager = IoCManager.Resolve<IPrototypeManager>();

        MinSize = new Vector2(250, 200);
        MaxSize = new Vector2(250, 200);

        var vBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            VerticalExpand = true,
            Margin = new Thickness(5)
        };

        var dayLabel = new Label
        {
            Text = Loc.GetString(locKey, ("day", dayNumber)),
            HorizontalAlignment = HAlignment.Center,
            FontColorOverride = Color.DarkGray
        };
        vBox.AddChild(dayLabel);

        CalendarEventPrototype? proto = null;
        if (!string.IsNullOrEmpty(eventId) && prototypeManager.TryIndex(eventId, out proto))
        {
            var nameLabel = new Label
            {
                Text = Loc.GetString(proto.Name),
                HorizontalAlignment = HAlignment.Center,
                FontColorOverride = isCurrentDay ? Color.Gold : Color.White
            };
            vBox.AddChild(nameLabel);

            var scrollContainer = new ScrollContainer
            {
                HorizontalExpand = true,
                VerticalExpand = true,
                HScrollEnabled = false,
                VScrollEnabled = true,
                Margin = new Thickness(0, 5, 0, 0)
            };

            var textLabel = new RichTextLabel
            {
                HorizontalExpand = true
            };

            var baseText = Loc.GetString(proto.Text);
            var fullText = string.IsNullOrWhiteSpace(predictionText)
                ? baseText
                : $"{baseText}\n\n{predictionText}";

            textLabel.SetMessage(fullText);

            scrollContainer.AddChild(textLabel);
            vBox.AddChild(scrollContainer);
        }

        AddChild(vBox);

        var defaultBgColor = isCurrentDay ? Color.FromHex("#334433") : Color.FromHex("#222222");

        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = proto?.BackgroundColor ?? defaultBgColor,
            BorderColor = isCurrentDay ? Color.LimeGreen : Color.DarkGray,
            BorderThickness = new Thickness(isCurrentDay ? 2 : 1)
        };
    }
}
