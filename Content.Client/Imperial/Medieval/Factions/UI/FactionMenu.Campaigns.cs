using System.Linq;
using Content.Shared.Imperial.Medieval.Factions;
using Content.Shared.Imperial.Medieval.Factions.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.Utility;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.Factions.UI;

public sealed partial class FactionMenu
{
    private Control BuildCampaignPicker(List<ProtoId<FactionGoalsPackPrototype>> choices)
    {
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        if (_pendingGoalPack is not { } selected || !choices.Contains(selected))
            _pendingGoalPack = selected = choices[0];

        var root = Column(10);
        root.Margin = new Thickness(10, 8);
        var columns = Row(14);
        root.AddChild(columns);

        var navigation = Column(7);
        navigation.MinWidth = 272;
        columns.AddChild(navigation);

        foreach (var choice in choices)
        {
            var pack = prototypes.Index(choice);
            var active = selected == choice;
            var card = new ContainerButton
            {
                MinHeight = 58,
                HorizontalExpand = true,
                ToggleMode = true,
                Pressed = active,
                StyleBoxOverride = new StyleBoxFlat(Color.FromHex(active ? "#302A25" : "#1C2028"))
                {
                    BorderColor = active ? pack.Accent : Color.FromHex("#343A45"),
                    BorderThickness = active ? new Thickness(3, 1, 1, 1) : new Thickness(1),
                },
            };
            var content = Row(10);
            content.Margin = new Thickness(9, 5);
            content.MouseFilter = MouseFilterMode.Ignore;
            content.AddChild(Icon(pack.Icon, 38));
            var cardText = Column(2);
            cardText.MouseFilter = MouseFilterMode.Ignore;
            cardText.AddChild(Caption(CampaignName(pack), active ? pack.Accent : Color.White));
            foreach (var goal in pack.Goals)
            {
                if (!pack.Bonuses.TryGetValue(goal, out var first) || first.Description.Length == 0)
                    continue;

                cardText.AddChild(Paragraph(Loc.GetString(first.Description), 208));
                break;
            }
            content.AddChild(cardText);
            foreach (var child in cardText.Children)
                child.MouseFilter = MouseFilterMode.Ignore;
            card.AddChild(content);
            card.OnPressed += _ =>
            {
                _pendingGoalPack = choice;
                PopulateGoals(Data.Goals);
            };
            navigation.AddChild(card);
        }

        var selectedPack = prototypes.Index(selected);
        var details = Column(9);
        details.HorizontalExpand = true;
        columns.AddChild(details);

        var intro = Row(12);
        intro.AddChild(Icon(selectedPack.Icon, 54));
        var title = Column(4);
        title.HorizontalExpand = true;
        intro.AddChild(title);
        title.AddChild(Caption(CampaignName(selectedPack), selectedPack.Accent));
        if (selectedPack.Summary.Length > 0)
            title.AddChild(Paragraph(Loc.GetString(selectedPack.Summary), 475));

        if (Data.Access == FactionMenuAccess.Full)
        {
            var commit = new Button
            {
                Text = Loc.GetString("faction-campaign-select"),
                ToolTip = Loc.GetString("faction-campaign-select-hint"),
                MinHeight = 36,
                VerticalAlignment = VAlignment.Center,
            };
            commit.OnPressed += _ => GoalPackSelected?.Invoke(selected);
            intro.AddChild(commit);
        }
        else
            title.AddChild(Paragraph(Loc.GetString("faction-goals-awaiting-choice"), 475));
        details.AddChild(Surface(intro, "#252932", selectedPack.Accent));

        var variant = Data.CampaignRoutes.GetValueOrDefault(selected);
        var stages = selectedPack.Resolve(variant);
        var milestones = Column(1);
        for (var index = 0; index < stages.Count; index++)
        {
            if (stages[index].Bonus is { Description.Length: > 0 } effect)
                milestones.AddChild(Paragraph(Loc.GetString("campaign-milestone",
                    ("stage", index + 1), ("effect", Loc.GetString(effect.Description))), 565));
        }

        if (stages.Count > selectedPack.Goals.Count)
        {
            var route = selectedPack.Routes[variant];
            var mission = prototypes.Index(route.Mission);
            var heading = Caption(Loc.GetString("campaign-route-preview", ("stage", route.Order.IndexOf(0) + 1),
                ("mission", Loc.GetString(mission.Name))), selectedPack.Accent);
            heading.ToolTip = Loc.GetString(mission.Description);
            milestones.AddChild(heading);
            milestones.AddChild(Paragraph(selectedPack.Benefit(), 565));
        }

        if (milestones.ChildCount > 0)
            details.AddChild(Surface(milestones, "#1D2129", selectedPack.Accent));

        var stageList = Column(7);
        details.AddChild(new ScrollContainer
        {
            HScrollEnabled = false,
            HorizontalExpand = true,
            SetHeight = 236,
            Children = { stageList },
        });

        for (var index = 0; index < stages.Count; index++)
        {
            var goal = prototypes.Index(stages[index].Id);
            var stage = Row(10);
            stage.AddChild(new Label
            {
                Text = (index + 1).ToString("00"),
                FontColorOverride = selectedPack.Accent,
                MinWidth = 22,
            });

            stage.AddChild(Icon(goal.Icon, 24));
            var description = Column(3);
            description.HorizontalExpand = true;
            stage.AddChild(description);
            description.AddChild(Caption(Loc.GetString(goal.Name), Color.White));

            if (stages[index].Rewards is { Count: > 0 } rewards)
            {
                var rewardIcons = Row(5);
                var sprites = _entMan.System<SpriteSystem>();
                rewardIcons.AddChild(Caption(Loc.GetString("faction-campaign-rewards"), selectedPack.Accent));
                foreach (var reward in rewards.GroupBy(id => id))
                {
                    var item = prototypes.Index(reward.Key);
                    var texture = new TextureRect
                    {
                        Texture = sprites.GetPrototypeIcon(reward.Key).Default,
                        Stretch = TextureRect.StretchMode.KeepAspectCentered,
                        SetSize = new(25, 25),
                        ToolTip = item.Name,
                    };
                    rewardIcons.AddChild(texture);
                    if (reward.Count() > 1)
                        rewardIcons.AddChild(new Label { Text = Loc.GetString("faction-menu-reward-count", ("count", reward.Count())) });
                }
                description.AddChild(rewardIcons);
            }

            stageList.AddChild(Surface(stage, index % 2 == 0 ? "#1D2129" : "#21252E", Color.FromHex("#353B47")));
        }

        return root;
    }

    private static string CampaignName(FactionGoalsPackPrototype pack) =>
        pack.Name.Length == 0 ? pack.ID : Loc.GetString(pack.Name);

    private static BoxContainer Row(int spacing) =>
        new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = spacing };

    private static BoxContainer Column(int spacing) =>
        new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = spacing };

    private static TextureRect Icon(SpriteSpecifier? sprite, int size) =>
        new()
        {
            Texture = sprite?.Frame0(),
            SetSize = new(size, size),
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            MouseFilter = MouseFilterMode.Ignore,
            VerticalAlignment = VAlignment.Center,
        };

    private static Label Caption(string text, Color color) =>
        new() { Text = text, FontColorOverride = color, VerticalAlignment = VAlignment.Center };

    private static RichTextLabel Paragraph(string text, float width)
    {
        var label = new RichTextLabel { MaxWidth = width };
        label.SetMessage(text, defaultColor: Color.FromHex("#BEC7D5"));
        return label;
    }

    private static PanelContainer Surface(Control content, string background, Color border)
    {
        var panel = new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat(Color.FromHex(background))
            {
                BorderColor = border,
                BorderThickness = new Thickness(1),
            },
        };
        content.Margin = new Thickness(10, 7);
        panel.AddChild(content);
        return panel;
    }
}
