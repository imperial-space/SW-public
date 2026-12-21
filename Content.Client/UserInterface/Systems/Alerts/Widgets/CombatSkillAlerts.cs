using System.Numerics;
using Content.Client.Actions;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Shared.Imperial.Medieval.CombatSkills;
using Content.Shared.Input;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client.UserInterface.Systems.Alerts.Widgets;

/// <summary>Weapon skills stay above regular alerts, in binding order.</summary>
public sealed class CombatSkillAlerts : BoxContainer
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IInputManager _input = default!;

    private readonly SkillBanner _primary;
    private readonly SkillBanner _secondary;

    public CombatSkillAlerts()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;
        AddChild(_primary = new SkillBanner(_entities));
        AddChild(_secondary = new SkillBanner(_entities));
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _input.OnKeyBindingAdded += BindingChanged;
        _input.OnKeyBindingRemoved += BindingChanged;
        _input.OnInputModeChanged += UpdateBindings;
        UpdateBindings();
    }

    protected override void ExitedTree()
    {
        _input.OnKeyBindingAdded -= BindingChanged;
        _input.OnKeyBindingRemoved -= BindingChanged;
        _input.OnInputModeChanged -= UpdateBindings;
        base.ExitedTree();
    }

    private void BindingChanged(IKeyBinding binding) => UpdateBindings();

    private void UpdateBindings()
    {
        _primary.Shortcut.Text = _input.GetKeyFunctionButtonString(ContentKeyFunctions.MedievalCombatSkill1);
        _secondary.Shortcut.Text = _input.GetKeyFunctionButtonString(ContentKeyFunctions.MedievalCombatSkill2);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var user = _player.LocalEntity;
        _entities.TryGetComponent<CombatSkillUserComponent>(user, out var skills);
        UpdateSlot(_primary, user, skills?.PrimaryAction);
        UpdateSlot(_secondary, user, skills?.SecondaryAction);
    }

    private void UpdateSlot(SkillBanner banner, EntityUid? user, EntityUid? id)
    {
        // Unequipped actions can remain attached but disabled to preserve their cooldowns.
        if (id == null || _entities.System<ActionsSystem>().GetAction(id, false) is not { } action ||
            !action.Comp.Enabled || action.Comp.AttachedEntity != user)
        {
            banner.HideSkill();
            return;
        }

        _entities.TryGetComponent<CombatSkillSequenceStateComponent>(id, out var sequence);
        banner.ShowSkill(action.Owner, sequence?.EquipmentProvider, _entities);
    }

    private sealed class SkillBanner : BoxContainer
    {
        private const float DisplaySeconds = 10f;
        private const float SlideSeconds = 0.3f;
        private const float PanelWidth = 220f;
        private readonly ActionButton _icon;
        private readonly SummaryPanel _panel = new();
        private readonly Label _title = new() { FontColorOverride = Color.FromHex("#FFE59A") };
        private readonly Label _summary = new() { StyleClasses = { StyleNano.StyleClassLabelSmall } };
        public readonly Label Shortcut = new()
        {
            StyleClasses = { StyleNano.StyleClassLabelSmall },
            FontColorOverride = Color.FromHex("#F4C577"),
        };

        private EntityUid? _weapon;
        private float _remaining;
        private float _progress;
        private bool _appearing;

        public SkillBanner(IEntityManager entities)
        {
            Visible = false;
            HorizontalAlignment = HAlignment.Right;
            Orientation = LayoutOrientation.Horizontal;
            SeparationOverride = 0;
            // Keep the action button alive through the slide so its cooldown and ready
            // animation run continuously, even when the description is hidden.
            _icon = new ActionButton(entities) { Locked = true, SetSize = new Vector2(64, 64) };
            AddChild(_icon);
            AddChild(_panel);
            var text = new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                VerticalAlignment = VAlignment.Center,
                HorizontalAlignment = HAlignment.Center,
                SeparationOverride = 0,
                SetWidth = PanelWidth - 20,
            };
            foreach (var line in new[] { _title, _summary, Shortcut })
            {
                line.Align = Label.AlignMode.Center;
                line.ClipText = true;
                text.AddChild(line);
            }
            _panel.AddChild(text);
        }

        public void HideSkill()
        {
            if (!Visible)
                return;

            Visible = false;
            _icon.ClearData();
            _weapon = null;
        }

        public void ShowSkill(EntityUid id, EntityUid? weapon, IEntityManager entities)
        {
            if (_icon.Action?.Owner == id && _weapon == weapon)
                return;

            _weapon = weapon;
            _icon.UpdateData(id, entities.System<ActionsSystem>());
            var meta = entities.GetComponent<MetaDataComponent>(id);
            _title.Text = meta.EntityName;
            _summary.Text = Loc.TryGetString($"combat-skill-summary-{meta.EntityPrototype?.ID}", out var summary)
                ? summary
                : meta.EntityDescription;
            Visible = true;
            _remaining = DisplaySeconds + SlideSeconds;
            _appearing = true;
            SetExpansion(0f);
        }

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            if (!Visible)
                return;

            _remaining -= args.DeltaSeconds;
            var expand = _remaining > 0 || IsHovered();
            var delta = args.DeltaSeconds / SlideSeconds;
            var next = Math.Clamp(_progress + (expand ? delta : -delta), 0f, 1f);
            if (next != _progress)
                SetExpansion(next);
        }

        private bool IsHovered()
        {
            // The icon slides away from the pointer. Keep the banner open over the text too.
            for (var control = UserInterfaceManager.CurrentlyHovered; control != null; control = control.Parent)
            {
                if (control == this)
                    return true;
            }

            return false;
        }

        private void SetExpansion(float progress)
        {
            _progress = progress;
            var eased = progress * progress * (3f - 2f * progress);
            _panel.Visible = progress > 0;
            _panel.SetWidth = PanelWidth * eased;
            _panel.Modulate = Color.White.WithAlpha(eased);

            // Fade the icon only on equip. It stays visible when the summary collapses.
            if (_appearing)
            {
                _icon.Modulate = Color.White.WithAlpha(eased);
                _appearing = progress < 1f;
            }
        }
    }

    private sealed class SummaryPanel : Control
    {
        private static readonly Color Gold = Color.FromHex("#E8B835");
        private static readonly Color Highlight = Color.FromHex("#FFF195");
        private static readonly Color Shadow = Color.FromHex("#632E0D");
        private static readonly Color Fill = Color.FromHex("#531B10");

        public SummaryPanel()
        {
            SetHeight = 64;
            RectClipContent = true;
            MouseFilter = MouseFilterMode.Pass;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            var w = PixelWidth;
            var h = PixelHeight;
            var step = Math.Max(1, (int) MathF.Round(2 * UIScale));
            if (w <= 8 * step)
                return;

            // Stepped gold corners and an inset dark edge, in the medieval slot palette.
            handle.DrawRect(new UIBox2(2 * step, 0, w - 2 * step, h), Gold);
            handle.DrawRect(new UIBox2(step, step, w - step, h - step), Gold);
            handle.DrawRect(new UIBox2(0, 2 * step, w, h - 2 * step), Gold);
            handle.DrawRect(new UIBox2(step, step, w - step, h - step), Shadow);
            handle.DrawRect(new UIBox2(2 * step, 2 * step, w - 2 * step, h - 2 * step), Fill);
            handle.DrawRect(new UIBox2(step, step, 3 * step, 2 * step), Highlight);
            handle.DrawRect(new UIBox2(w - 3 * step, h - 2 * step, w - step, h - step), Highlight);
        }
    }
}
