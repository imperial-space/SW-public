using System.Numerics;
using Content.Client.UserInterface.Systems.Guidebook;
using Content.Shared.Guidebook;
using Content.Shared.Imperial.Medieval.BoardGame;
using Content.Shared.Imperial.Medieval.BoardGame.Knights;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Input;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.BoardGame.Knights;

public sealed class MedievalKnightBoardView : IMedievalBoardGameView
{
    private static readonly ProtoId<GuideEntryPrototype> MedievalKnightBattleId = "MedievalKnightBattle";

    private readonly BoxContainer _root;
    private readonly MedievalKnightBoardControl _board;
    private readonly Label _detail;
    private readonly Label _last;
    private readonly BoxContainer _actions;
    private readonly BoxContainer _blueDice;
    private readonly BoxContainer _redDice;
    private readonly BoxContainer _downgrade;
    private readonly BoxContainer _momentum;
    private readonly BoxContainer _reactions;
    private readonly Button _roll;
    private readonly Button _pass;
    private readonly BoxContainer _weapons;
    private readonly BoxContainer _armors;
    private MedievalKnightWeapon _weapon = MedievalKnightWeapon.Sword;
    private MedievalKnightArmor _armor = MedievalKnightArmor.Heavy;

    private MedievalBoardGameUiState? _state;
    private int? _localSeat;
    private byte? _heard;

    public Control Root => _root;
    public event Action<MedievalBoardGameAction>? OnAction;

    public MedievalKnightBoardView()
    {
        _board = new MedievalKnightBoardControl();
        _board.OnCell += OnCell;
        _detail = new Label();
        _last = new Label { FontColorOverride = Color.FromHex("#D7D0C0") };
        _actions = ActionLegend();
        _blueDice = Row();
        _redDice = Row();
        _downgrade = Row();
        _momentum = Row();
        _reactions = Row();
        _roll = new Button
        {
            Text = Loc.GetString("medieval-knight-roll"),
            HorizontalExpand = true,
            ToolTip = Loc.GetString("medieval-knight-tip-roll"),
        };
        _pass = new Button
        {
            Text = Loc.GetString("medieval-knight-pass"),
            HorizontalExpand = true,
            ToolTip = Loc.GetString("medieval-knight-tip-pass"),
        };
        _weapons = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
        _armors = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
        var rules = new Button { Text = Loc.GetString("medieval-knight-rules"), HorizontalExpand = true };
        _roll.OnPressed += _ => Send(MedievalKnightAction.Roll, 0, 0);
        _pass.OnPressed += _ => Send(MedievalKnightAction.Pass, 0, 0);
        rules.OnPressed += _ => OpenRules();
        var panel = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            MinWidth = 280,
            Children =
            {
                _detail,
                _actions,
                new Label { Text = Loc.GetString("medieval-knight-blue") },
                _blueDice,
                new Label { Text = Loc.GetString("medieval-knight-red") },
                _redDice,
                _downgrade,
                _momentum,
                _reactions,
                _weapons,
                _armors,
                _roll,
                _pass,
                _last,
                rules,
            },
        };
        _root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            Children = { _board, panel },
        };
    }

    public void Update(MedievalBoardGameUiState state, int? localSeat)
    {
        _state = state;
        _localSeat = localSeat;
        var position = MedievalKnightCodec.Read(state.Data);
        Play(position);
        _detail.Text = Detail(position);
        _last.Text = Last(position);
        _actions.Visible = position.Phase is MedievalKnightPhase.ChooseAction
            or MedievalKnightPhase.ChooseKnight
            or MedievalKnightPhase.ChooseTarget
            or MedievalKnightPhase.ChooseReaction
            or MedievalKnightPhase.ChooseDodge;
        var mine = localSeat == position.Turn && position.Phase != MedievalKnightPhase.GameOver;
        FillDice(_blueDice, position.BlueDice, position, mine && localSeat == 0, 0);
        FillDice(_redDice, position.RedDice, position, mine && localSeat == 1, 1);
        _downgrade.RemoveAllChildren();
        _momentum.RemoveAllChildren();
        _reactions.RemoveAllChildren();
        _roll.Visible = mine && position.Phase is MedievalKnightPhase.OpeningRoll or MedievalKnightPhase.RoundRoll && !position.Rolled(position.Turn);
        _pass.Visible = mine && position.Phase == MedievalKnightPhase.ChooseAction;
        var deploying = mine && position.Phase == MedievalKnightPhase.Deploy;
        FillWeapons(deploying);
        FillArmors(deploying);
        if (mine && position.Phase == MedievalKnightPhase.ChooseReaction)
            AddReactions(position);
        _board.Show(position, Targets(position, localSeat));
    }

    private void Play(MedievalKnightState position)
    {
        if (_heard == position.SoundSerial)
            return;

        var opening = _heard == null;
        _heard = position.SoundSerial;
        if (opening || position.SoundCue == (byte)MedievalKnightSound.None || Sound(position.SoundCue) is not { } sound)
            return;

        IoCManager.Resolve<IEntityManager>().System<AudioSystem>().PlayGlobal(
            sound,
            Filter.Local(),
            false,
            AudioParams.Default.WithVolume(Volume(position.SoundCue)));
    }

    private static SoundSpecifier? Sound(byte cue)
    {
        return (MedievalKnightSound)cue switch
        {
            MedievalKnightSound.Dice => new SoundCollectionSpecifier("Dice"),
            MedievalKnightSound.Place => new SoundPathSpecifier("/Audio/Imperial/Medieval/chainmail_hit.ogg"),
            MedievalKnightSound.Select => new SoundPathSpecifier("/Audio/Weapons/click.ogg"),
            MedievalKnightSound.Pass => new SoundPathSpecifier("/Audio/Machines/button.ogg"),
            MedievalKnightSound.Move => new SoundCollectionSpecifier("FootstepGrass"),
            MedievalKnightSound.Sword => new SoundPathSpecifier("/Audio/Imperial/Medieval/sword_swing.ogg"),
            MedievalKnightSound.Axe => new SoundPathSpecifier("/Audio/Weapons/bladeslice.ogg"),
            MedievalKnightSound.Spear => new SoundPathSpecifier("/Audio/Imperial/Medieval/spear_swing.ogg"),
            MedievalKnightSound.Flail => new SoundPathSpecifier("/Audio/Effects/metal_thud1.ogg"),
            MedievalKnightSound.Bow => new SoundPathSpecifier("/Audio/Imperial/Medieval/ES_Arrow_Release_1_-_SFX_Producer.ogg"),
            MedievalKnightSound.Crossbow => new SoundPathSpecifier("/Audio/Imperial/Medieval/ES_Crossbow_Fire_10_-_SFX_Producer.ogg"),
            MedievalKnightSound.Bash => new SoundPathSpecifier("/Audio/Effects/metal_thud1.ogg"),
            MedievalKnightSound.Hit => new SoundPathSpecifier("/Audio/Imperial/Medieval/chainmail_hit.ogg"),
            MedievalKnightSound.Block => new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg"),
            MedievalKnightSound.Dodge => new SoundPathSpecifier("/Audio/Weapons/punchmiss.ogg"),
            MedievalKnightSound.Parry => new SoundCollectionSpecifier("MeleeParry"),
            MedievalKnightSound.Counter => new SoundPathSpecifier("/Audio/Weapons/bladeslice.ogg"),
            MedievalKnightSound.Surrender => new SoundPathSpecifier("/Audio/Effects/metal_thud1.ogg"),
            MedievalKnightSound.Restart => new SoundPathSpecifier("/Audio/Imperial/Medieval/Foliant/page_turn.ogg"),
            _ => null,
        };
    }

    private static float Volume(byte cue)
    {
        return (MedievalKnightSound)cue switch
        {
            MedievalKnightSound.Select or MedievalKnightSound.Pass => -8f,
            MedievalKnightSound.Dice or MedievalKnightSound.Move or MedievalKnightSound.Restart => -4f,
            _ => -2f,
        };
    }

    private void OnCell(int cell)
    {
        if (_state == null || _localSeat == null)
            return;

        var position = MedievalKnightCodec.Read(_state.Data);
        if (_localSeat != position.Turn || position.Phase == MedievalKnightPhase.GameOver)
            return;

        switch (position.Phase)
        {
            case MedievalKnightPhase.Deploy:
                Send(MedievalKnightAction.Place, cell, (int)_weapon, (int)_armor);
                break;
            case MedievalKnightPhase.ChooseKnight:
                var knight = MedievalKnightRules.KnightAt(position, cell);
                if (knight >= 0)
                    Send(MedievalKnightAction.ChooseKnight, knight, 0);
                break;
            case MedievalKnightPhase.ChooseTarget when MedievalKnight.IsAttack(position.PendingAction):
                ShowMomentum(position, cell);
                _board.Show(position, Targets(position, _localSeat));
                break;
            case MedievalKnightPhase.ChooseTarget:
                Send(MedievalKnightAction.Move, cell, 0);
                break;
            case MedievalKnightPhase.ChooseDodge:
                Send(MedievalKnightAction.Dodge, cell, 0);
                break;
        }
    }

    private void ShowMomentum(MedievalKnightState position, int cell)
    {
        _momentum.RemoveAllChildren();
        var knight = position.SelectedKnight;
        if (knight == MedievalKnight.None || !MedievalKnightRules.AttackCells(position, knight, position.PendingAction).Contains(cell))
            return;

        if (MedievalKnightRules.IsRangedShot(position.Knights[knight].Weapon, position.PendingAction))
        {
            Send(MedievalKnightAction.Attack, cell, 0);
            return;
        }

        var momentum = position.Knights[knight].Momentum;
        for (var spent = 0; spent <= momentum; spent++)
        {
            var amount = spent;
            var button = new Button { Text = Loc.GetString("medieval-knight-momentum", ("count", amount)) };
            button.OnPressed += _ => Send(MedievalKnightAction.Attack, cell, amount);
            _momentum.AddChild(button);
        }
    }

    private void AddReactions(MedievalKnightState position)
    {
        AddReaction(position, MedievalKnightReaction.Block, "medieval-knight-block");
        AddReaction(position, MedievalKnightReaction.Dodge, "medieval-knight-dodge");
        AddReaction(position, MedievalKnightReaction.Parry, "medieval-knight-parry");
        AddReaction(position, MedievalKnightReaction.Counter, "medieval-knight-counter");
    }

    private void FillWeapons(bool visible)
    {
        _weapons.Visible = visible;
        _weapons.RemoveAllChildren();
        if (!visible)
            return;

        foreach (var weapon in Enum.GetValues<MedievalKnightWeapon>())
        {
            var chosen = weapon;
            var rangedWithHeavy = _armor == MedievalKnightArmor.Heavy
                && chosen is MedievalKnightWeapon.Bow or MedievalKnightWeapon.Crossbow;
            var button = new Button
            {
                Text = (chosen == _weapon ? "● " : "") + Loc.GetString("medieval-knight-weapon-" + (byte)chosen),
                HorizontalExpand = true,
                Disabled = rangedWithHeavy,
                ToolTip = Loc.GetString(rangedWithHeavy ? "medieval-knight-no-heavy-ranged" : WeaponTip(chosen)),
            };
            button.OnPressed += _ =>
            {
                _weapon = chosen;
                if (_state != null)
                {
                    FillWeapons(Deploying());
                    FillArmors(Deploying());
                }
            };
            _weapons.AddChild(button);
        }
    }

    private void FillArmors(bool visible)
    {
        _armors.Visible = visible;
        _armors.RemoveAllChildren();
        if (!visible)
            return;

        foreach (var armor in Enum.GetValues<MedievalKnightArmor>())
        {
            var chosen = armor;
            var heavyWithRanged = chosen == MedievalKnightArmor.Heavy
                && _weapon is MedievalKnightWeapon.Bow or MedievalKnightWeapon.Crossbow;
            var button = new Button
            {
                Text = (chosen == _armor ? "● " : "") + Loc.GetString("medieval-knight-armor-" + (byte)chosen),
                HorizontalExpand = true,
                Disabled = heavyWithRanged,
                ToolTip = Loc.GetString(heavyWithRanged ? "medieval-knight-no-heavy-ranged" : ArmorTip(chosen)),
            };
            button.OnPressed += _ =>
            {
                _armor = chosen;
                if (_state != null)
                {
                    FillWeapons(Deploying());
                    FillArmors(Deploying());
                }
            };
            _armors.AddChild(button);
        }
    }

    private bool Deploying()
    {
        if (_state == null)
            return false;

        var position = MedievalKnightCodec.Read(_state.Data);
        return _localSeat == position.Turn && position.Phase == MedievalKnightPhase.Deploy;
    }

    private void AddReaction(MedievalKnightState position, MedievalKnightReaction reaction, string key)
    {
        if (!MedievalKnightRules.ReactionAllowed(position, reaction))
            return;

        var button = new Button
        {
            Text = Loc.GetString(key),
            HorizontalExpand = true,
            ToolTip = Loc.GetString(ReactionTip(reaction)),
        };
        button.OnPressed += _ => Send(MedievalKnightAction.Reaction, (int)reaction, 0);
        _reactions.AddChild(button);
    }

    private void FillDice(BoxContainer row, List<byte> dice, MedievalKnightState position, bool interactive, int seat)
    {
        row.RemoveAllChildren();
        if (dice.Count == 0 && position.Shown(seat).Count > 0 && position.Phase is MedievalKnightPhase.OpeningRoll or MedievalKnightPhase.Deploy)
            dice = position.Shown(seat);

        var order = new List<int>(dice.Count);
        for (var i = 0; i < dice.Count; i++)
            order.Add(i);
        order.Sort((left, right) => dice[right].CompareTo(dice[left]));

        foreach (var index in order)
        {
            var dieIndex = index;
            var value = dice[dieIndex];
            var button = new Button
            {
                Text = value.ToString(),
                Disabled = !interactive,
                MinWidth = 28,
                ToolTip = Loc.GetString($"medieval-knight-face-{value}"),
            };
            button.OnPressed += _ => OnDie(position, dieIndex, value);
            row.AddChild(button);
        }
    }

    private void OnDie(MedievalKnightState position, int index, byte value)
    {
        if (_localSeat != position.Turn || position.Phase != MedievalKnightPhase.ChooseAction)
            return;

        _downgrade.RemoveAllChildren();
        if (value == position.Step)
        {
            var action = ActionName(value);
            var possible = AnyoneCan(position, value);
            var use = new Button
            {
                Text = Loc.GetString("medieval-knight-use-die"),
                MinWidth = 28,
                Disabled = !possible,
                ToolTip = Loc.GetString(possible ? "medieval-knight-tip-use" : "medieval-knight-no-actor", ("action", action)),
            };
            use.OnPressed += _ => Send(MedievalKnightAction.UseDie, index, 0);
            _downgrade.AddChild(use);
            if (!possible)
                _last.Text = Loc.GetString("medieval-knight-no-actor", ("action", action));
        }

        for (var face = value - 1; face >= 1; face--)
        {
            var chosen = face;
            var button = new Button
            {
                Text = Loc.GetString("medieval-knight-downgrade", ("value", chosen)),
                MinWidth = 28,
                ToolTip = Loc.GetString("medieval-knight-tip-downgrade", ("value", chosen)),
            };
            button.OnPressed += _ => Send(MedievalKnightAction.Downgrade, index, chosen);
            _downgrade.AddChild(button);
        }
    }

    private HashSet<int> Targets(MedievalKnightState position, int? localSeat)
    {
        var cells = new HashSet<int>();
        if (localSeat != position.Turn)
            return cells;

        switch (position.Phase)
        {
            case MedievalKnightPhase.Deploy:
                var col = position.Turn == 0 ? 0 : MedievalKnight.Board - 1;
                for (var row = 0; row < MedievalKnight.Board; row++)
                {
                    var cell = MedievalKnight.Cell(col, row);
                    if (MedievalKnightRules.KnightAt(position, cell) < 0)
                        cells.Add(cell);
                }
                break;
            case MedievalKnightPhase.ChooseKnight:
                for (var i = 0; i < position.Knights.Length; i++)
                {
                    if (Owns(position.Turn, i) && position.Knights[i].Alive && CanAct(position, i))
                        cells.Add(position.Knights[i].Cell);
                }
                break;
            case MedievalKnightPhase.ChooseTarget when position.SelectedKnight != MedievalKnight.None && MedievalKnight.IsAttack(position.PendingAction):
                foreach (var cell in MedievalKnightRules.AttackCells(position, position.SelectedKnight, position.PendingAction))
                    cells.Add(cell);
                break;
            case MedievalKnightPhase.ChooseTarget when position.SelectedKnight != MedievalKnight.None:
                foreach (var cell in MedievalKnightRules.Reachable(position, position.SelectedKnight, MedievalKnightRules.TravelRange(position, position.SelectedKnight, position.PendingAction)))
                    cells.Add(cell);
                break;
            case MedievalKnightPhase.ChooseDodge:
                foreach (var cell in MedievalKnightRules.Reachable(position, position.PendingTarget, MedievalKnightRules.DodgeDistance(position, position.PendingTarget)))
                    cells.Add(cell);
                break;
        }

        return cells;
    }

    private static bool AnyoneCan(MedievalKnightState position, byte action)
    {
        for (var i = 0; i < position.Knights.Length; i++)
        {
            if (Owns(position.Turn, i) && position.Knights[i].Alive && KnightCan(position, i, action))
                return true;
        }

        return false;
    }

    private static bool KnightCan(MedievalKnightState position, int knight, byte action)
    {
        return MedievalKnight.IsAttack(action)
            ? MedievalKnightRules.AttackCells(position, knight, action).Count > 0
            : MedievalKnightRules.Reachable(position, knight, MedievalKnightRules.TravelRange(position, knight, action)).Count > 0;
    }

    private static bool CanAct(MedievalKnightState position, int knight)
    {
        return KnightCan(position, knight, position.PendingAction);
    }

    private static string WeaponTip(MedievalKnightWeapon weapon)
    {
        return weapon switch
        {
            MedievalKnightWeapon.Axe => "medieval-knight-guide-weapon-axe",
            MedievalKnightWeapon.Spear => "medieval-knight-guide-weapon-spear",
            MedievalKnightWeapon.Flail => "medieval-knight-guide-weapon-flail",
            MedievalKnightWeapon.Crossbow => "medieval-knight-guide-weapon-crossbow",
            MedievalKnightWeapon.Bow => "medieval-knight-guide-weapon-bow",
            _ => "medieval-knight-guide-weapon-sword",
        };
    }

    private static string ArmorTip(MedievalKnightArmor armor)
    {
        return armor switch
        {
            MedievalKnightArmor.Medium => "medieval-knight-guide-armor-medium",
            MedievalKnightArmor.Light => "medieval-knight-guide-armor-light",
            _ => "medieval-knight-guide-armor-heavy",
        };
    }

    private static string ReactionTip(MedievalKnightReaction reaction)
    {
        return reaction switch
        {
            MedievalKnightReaction.Block => "medieval-knight-guide-reaction-block",
            MedievalKnightReaction.Dodge => "medieval-knight-guide-reaction-dodge",
            MedievalKnightReaction.Parry => "medieval-knight-guide-reaction-parry",
            _ => "medieval-knight-guide-reaction-counter",
        };
    }

    private static bool Owns(int seat, int knight)
    {
        return knight >= 0 && knight < 12 && (knight < MedievalKnight.PerSide ? 0 : 1) == seat;
    }

    private void Send(byte kind, int a, int b, int c = 0)
    {
        OnAction?.Invoke(new MedievalBoardGameAction { Kind = kind, A = a, B = b, C = c });
    }

    private static void OpenRules()
    {
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        if (!prototypes.TryIndex(MedievalKnightBattleId, out var guide))
            return;

        var guidebook = IoCManager.Resolve<IUserInterfaceManager>().GetUIController<GuidebookUIController>();
        guidebook.OpenGuidebook(
            new Dictionary<ProtoId<GuideEntryPrototype>, GuideEntry> { { "MedievalKnightBattle", guide } },
            includeChildren: true,
            selected: "MedievalKnightBattle");
    }

    private static string Detail(MedievalKnightState position)
    {
        var side = Loc.GetString(position.Turn == 0 ? "medieval-knight-blue" : "medieval-knight-red");
        return position.Phase switch
        {
            MedievalKnightPhase.OpeningRoll => Loc.GetString("medieval-knight-detail-opening", ("side", side)),
            MedievalKnightPhase.Deploy => Loc.GetString("medieval-knight-detail-deploy", ("side", side), ("count", position.Placed), ("total", MedievalKnight.PerSide * 2)),
            MedievalKnightPhase.RoundRoll => Loc.GetString("medieval-knight-detail-roll", ("side", side), ("round", position.Round)),
            MedievalKnightPhase.ChooseAction => Loc.GetString("medieval-knight-detail-step", ("side", side), ("step", position.Step)),
            MedievalKnightPhase.ChooseKnight => Loc.GetString("medieval-knight-detail-knight", ("side", side), ("action", ActionName(position.PendingAction))),
            MedievalKnightPhase.ChooseTarget => Loc.GetString("medieval-knight-detail-target", ("side", side), ("action", ActionName(position.PendingAction))),
            MedievalKnightPhase.ChooseReaction => Loc.GetString("medieval-knight-detail-reaction", ("side", side)),
            MedievalKnightPhase.ChooseDodge => Loc.GetString("medieval-knight-detail-dodge", ("side", side)),
            MedievalKnightPhase.GameOver => Loc.GetString(position.Winner switch
            {
                0 => "medieval-knight-status-blue-win",
                1 => "medieval-knight-status-red-win",
                _ => "medieval-knight-status-draw",
            }),
            _ => "",
        };
    }

    private static string Last(MedievalKnightState position)
    {
        return position.LastKind switch
        {
            1 => Loc.GetString("medieval-knight-last-roll", ("side", Loc.GetString(position.LastA == 0 ? "medieval-knight-blue" : "medieval-knight-red"))),
            2 => Loc.GetString("medieval-knight-last-tie"),
            3 => Loc.GetString("medieval-knight-last-initiative", ("side", Loc.GetString(position.LastA == 0 ? "medieval-knight-blue" : "medieval-knight-red"))),
            4 => Loc.GetString("medieval-knight-last-downgrade", ("value", position.LastA)),
            5 => Loc.GetString("medieval-knight-last-bash", ("attack", position.LastA), ("defense", position.LastB)),
            6 => Loc.GetString("medieval-knight-last-hit", ("attack", position.LastA), ("defense", position.LastB), ("armor", position.LastC), ("wounds", position.LastD)),
            7 => Loc.GetString("medieval-knight-last-defend", ("attack", position.LastA), ("defense", position.LastB), ("reaction", ReactionName((MedievalKnightReaction)position.LastC))),
            _ => "",
        };
    }

    private static string ActionName(byte action)
    {
        var key = action switch
        {
            6 => "medieval-knight-sprint",
            5 => "medieval-knight-encircle",
            4 => "medieval-knight-bash",
            3 => "medieval-knight-shift",
            2 => "medieval-knight-light",
            1 => "medieval-knight-heavy",
            _ => "",
        };
        return key.Length == 0 ? "" : Loc.GetString(key);
    }

    private static string ReactionName(MedievalKnightReaction reaction)
    {
        var key = reaction switch
        {
            MedievalKnightReaction.Block => "medieval-knight-block",
            MedievalKnightReaction.Dodge => "medieval-knight-dodge",
            MedievalKnightReaction.Parry => "medieval-knight-parry",
            _ => "medieval-knight-counter",
        };
        return Loc.GetString(key);
    }

    private static BoxContainer ActionLegend()
    {
        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 0,
        };
        for (byte face = 6; face >= 1; face--)
            box.AddChild(new Label { Text = Loc.GetString($"medieval-knight-face-{face}") });
        return box;
    }

    private static BoxContainer Row()
    {
        return new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 2,
        };
    }
}

public sealed class MedievalKnightBoardControl : Control
{
    private const float Cell = 34f;

    private static readonly Color Blue = Color.FromHex("#3E6FA8");
    private static readonly Color Red = Color.FromHex("#A33B3B");
    private static readonly Color Grid = new(0f, 0f, 0f, 0.35f);
    private static readonly Color Move = new(0.95f, 0.9f, 0.45f, 0.45f);
    private static readonly Color Attack = new(0.85f, 0.25f, 0.2f, 0.45f);
    private static readonly Color GrassFallback = Color.FromHex("#4C7A3C");

    [Dependency] private readonly IResourceCache _cache = default!;

    private readonly Font _font;
    private Texture? _grass;
    private readonly Dictionary<MedievalKnightArmor, Texture> _armorIcons = new();
    private readonly Dictionary<MedievalKnightWeapon, Texture> _weaponIcons = new();
    private Texture? _shield;
    private MedievalKnightState _position = new();
    private HashSet<int> _targets = new();
    private readonly Control[] _cells = new Control[MedievalKnight.Board * MedievalKnight.Board];

    public event Action<int>? OnCell;

    public MedievalKnightBoardControl()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Stop;
        MinSize = new Vector2(Cell * MedievalKnight.Board, Cell * MedievalKnight.Board);
        _font = new VectorFont(_cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 11);
        if (_cache.TryGetResource<TextureResource>(new ResPath("/Textures/Imperial/Medieval/Tiles/Planet/GrassCP/grass.png"), out var grass))
            _grass = grass.Texture;
        LoadIcons();
        for (var i = 0; i < _cells.Length; i++)
        {
            var cell = i;
            var hit = new Control { MouseFilter = MouseFilterMode.Stop };
            hit.OnKeyBindDown += args =>
            {
                if (args.Function != EngineKeyFunctions.UIClick)
                    return;
                OnCell?.Invoke(cell);
                args.Handle();
            };
            _cells[i] = hit;
            AddChild(hit);
        }
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var cell = finalSize.X / MedievalKnight.Board;
        for (var row = 0; row < MedievalKnight.Board; row++)
        {
            for (var col = 0; col < MedievalKnight.Board; col++)
            {
                var index = MedievalKnight.Cell(col, row);
                _cells[index].Arrange(UIBox2.FromDimensions(new Vector2(col * cell, row * cell), new Vector2(cell, cell)));
            }
        }

        return finalSize;
    }

    private void LoadIcons()
    {
        LoadArmor(MedievalKnightArmor.Heavy, "/Textures/Imperial/Medieval/Clothing/Armor/iron_armor.rsi", "icon");
        LoadArmor(MedievalKnightArmor.Medium, "/Textures/Imperial/Medieval/Clothing/Armor/chainmail_armor.rsi", "icon");
        LoadArmor(MedievalKnightArmor.Light, "/Textures/Imperial/Medieval/Clothing/Armor/leather_armor_light.rsi", "icon");
        LoadWeapon(MedievalKnightWeapon.Sword, "/Textures/Imperial/Medieval/Melee/iron_sword.rsi", "icon");
        LoadWeapon(MedievalKnightWeapon.Axe, "/Textures/Imperial/Medieval/Melee/mcdonalds_axe.rsi", "icon");
        LoadWeapon(MedievalKnightWeapon.Spear, "/Textures/Imperial/Medieval/Melee/iron_spear_rusty.rsi", "spear");
        LoadWeapon(MedievalKnightWeapon.Flail, "/Textures/Imperial/Medieval/Melee/iron_chainmace.rsi", "icon");
        LoadWeapon(MedievalKnightWeapon.Crossbow, "/Textures/Imperial/Medieval/Gun/crossbow.rsi", "base");
        LoadWeapon(MedievalKnightWeapon.Bow, "/Textures/Imperial/Medieval/Gun/bow.rsi", "base");
        if (Icon("/Textures/Imperial/Medieval/Shields/gs_buckler.rsi", "shield") is { } shield)
            _shield = shield;
    }

    private void LoadArmor(MedievalKnightArmor armor, string path, string state)
    {
        if (Icon(path, state) is { } texture)
            _armorIcons[armor] = texture;
    }

    private void LoadWeapon(MedievalKnightWeapon weapon, string path, string state)
    {
        if (Icon(path, state) is { } texture)
            _weaponIcons[weapon] = texture;
    }

    private Texture? Icon(string path, string state)
    {
        return _cache.TryGetResource<RSIResource>(new ResPath(path), out var resource) && resource.RSI.TryGetState(state, out var rsiState)
            ? rsiState.Frame0
            : null;
    }

    public void Show(MedievalKnightState position, HashSet<int> targets)
    {
        _position = position;
        _targets = targets;
        foreach (var cell in _cells)
            cell.ToolTip = null;
        for (var i = 0; i < position.Knights.Length; i++)
        {
            var knight = position.Knights[i];
            if (!knight.Alive)
                continue;
            _cells[knight.Cell].ToolTip = KnightTip(i, knight);
        }
    }

    private static string KnightTip(int index, MedievalKnightPiece knight)
    {
        var side = index < MedievalKnight.PerSide ? "medieval-knight-blue" : "medieval-knight-red";
        return Loc.GetString("medieval-knight-tip-unit",
            ("side", Loc.GetString(side)),
            ("weapon", Loc.GetString("medieval-knight-weapon-" + (byte)knight.Weapon)),
            ("armor", Loc.GetString("medieval-knight-armor-" + (byte)knight.Armor)),
            ("hp", knight.Hp),
            ("momentum", knight.Momentum));
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        return MinSize;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var cell = PixelSize.X / MedievalKnight.Board;
        for (var row = 0; row < MedievalKnight.Board; row++)
        {
            for (var col = 0; col < MedievalKnight.Board; col++)
            {
                var origin = new Vector2(col * cell, row * cell);
                var rect = UIBox2.FromDimensions(origin, new Vector2(cell, cell));
                if (_grass != null)
                    handle.DrawTextureRect(_grass, rect);
                else
                    handle.DrawRect(rect, GrassFallback);

                var index = MedievalKnight.Cell(col, row);
                if (_targets.Contains(index))
                {
                    var attack = _position.Phase is MedievalKnightPhase.ChooseTarget && MedievalKnight.IsAttack(_position.PendingAction);
                    handle.DrawRect(rect, attack ? Attack : Move);
                }

                handle.DrawRect(new UIBox2(origin.X, origin.Y, origin.X + cell, origin.Y + 1f), Grid);
                handle.DrawRect(new UIBox2(origin.X, origin.Y, origin.X + 1f, origin.Y + cell), Grid);
            }
        }

        for (var i = 0; i < _position.Knights.Length; i++)
        {
            var knight = _position.Knights[i];
            if (!knight.Alive)
                continue;

            var origin = new Vector2(knight.Col * cell, knight.Row * cell);
            var team = i < MedievalKnight.PerSide ? Blue : Red;
            if (_armorIcons.TryGetValue(knight.Armor, out var armor))
            {
                var armorSize = cell * 1.46f;
                var armorOrigin = origin - new Vector2(armorSize - cell, armorSize - cell) * 0.5f;
                handle.DrawTextureRect(armor, UIBox2.FromDimensions(armorOrigin, new Vector2(armorSize, armorSize)));
            }
            else
            {
                handle.DrawCircle(origin + new Vector2(cell * 0.5f, cell * 0.42f), cell * 0.28f, team, true);
            }

            if (knight.Weapon == MedievalKnightWeapon.Sword && _shield != null)
            {
                var shieldSize = cell * 0.96f;
                handle.DrawTextureRect(_shield, UIBox2.FromDimensions(origin + new Vector2(-cell * 0.08f, cell * 0.16f), new Vector2(shieldSize, shieldSize)));
            }

            if (_weaponIcons.TryGetValue(knight.Weapon, out var weapon))
            {
                var weaponSize = cell * 1.24f;
                handle.DrawTextureRect(weapon, UIBox2.FromDimensions(origin + new Vector2(cell * 0.04f, cell * 0.02f), new Vector2(weaponSize, weaponSize)));
            }

            DrawOutline(handle, origin, cell, team);
            if (i == _position.SelectedKnight || i == _position.PendingAttacker)
                handle.DrawRect(new UIBox2(origin.X, origin.Y, origin.X + cell, origin.Y + 2f), Color.White);
            handle.DrawString(_font, new Vector2(origin.X + cell - 8f, origin.Y), knight.Hp.ToString(), Color.White);
            if (knight.Momentum > 0)
                handle.DrawString(_font, new Vector2(origin.X + cell - 8f, origin.Y + cell - 9f), knight.Momentum.ToString(), Color.FromHex("#F2D16B"));
        }
    }

    private static void DrawOutline(DrawingHandleScreen handle, Vector2 origin, float cell, Color color)
    {
        const float thickness = 2f;
        handle.DrawRect(new UIBox2(origin.X, origin.Y, origin.X + cell, origin.Y + thickness), color);
        handle.DrawRect(new UIBox2(origin.X, origin.Y + cell - thickness, origin.X + cell, origin.Y + cell), color);
        handle.DrawRect(new UIBox2(origin.X, origin.Y, origin.X + thickness, origin.Y + cell), color);
        handle.DrawRect(new UIBox2(origin.X + cell - thickness, origin.Y, origin.X + cell, origin.Y + cell), color);
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || PixelSize.X <= 0)
            return;

        var local = args.PointerLocation.Position - GlobalPixelPosition;
        var cell = PixelSize.X / MedievalKnight.Board;
        var col = (int)(local.X / cell);
        var row = (int)(local.Y / cell);
        if (col is < 0 or >= MedievalKnight.Board || row is < 0 or >= MedievalKnight.Board)
            return;

        OnCell?.Invoke(MedievalKnight.Cell(col, row));
        args.Handle();
    }
}

public sealed class MedievalKnightUiSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        MedievalBoardGameViews.Register(MedievalKnightRules.GameId, () => new MedievalKnightBoardView());
    }
}
