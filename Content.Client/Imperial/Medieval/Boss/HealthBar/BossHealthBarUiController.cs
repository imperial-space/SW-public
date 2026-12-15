using System.Numerics;
using Content.Client.Imperial.Medieval.UserInterface.Elements;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Gameplay;
using Content.Server.Imperial.Medieval.Boss;
using Content.Shared.Imperial.Medieval.Boss;
using JetBrains.Annotations;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.Shared.Toolshed.Commands.Values;
using Robust.Shared.Physics;
using System.Linq;

namespace Content.Client.Imperial.Medieval.Boss.HealthBar;

[UsedImplicitly]
public sealed partial class BossHealthBarUiController : UIController
{
    [Dependency] private readonly IPlayerManager _player = default!;

    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IGameTiming _timing = default!;


    private BoxContainer? _bossBarContainer;
    private readonly Dictionary<EntityUid, BossHealthBarUI> _bars = new();
    private BossEncounterHealthBarUI? _encounterBar;
    private Control? _encounterParent;

    public override void Initialize()
    {
        base.Initialize();
        var gameplayStateLoad = UIManager.GetUIController<GameplayStateLoadController>();
        gameplayStateLoad.OnScreenLoad += OnScreenLoad;
        gameplayStateLoad.OnScreenUnload += OnScreenUnload;
    }

    private void OnScreenLoad()
    {
        _bossBarContainer = GetBossBarContainer();
        _encounterBar = UIManager.ActiveScreen switch
        {
            DefaultGameScreen game => game.EncounterHealthBar,
            SeparatedChatGameScreen separated => separated.EncounterHealthBar,
            _ => null
        };
        _encounterParent = _encounterBar?.Parent;
        if (_encounterBar != null) _encounterBar.Visible = false;

        if (_bossBarContainer != null)
        {
            LayoutContainer.SetAnchorPreset(_bossBarContainer, LayoutContainer.LayoutPreset.CenterTop);
            LayoutContainer.SetGrowHorizontal(_bossBarContainer, LayoutContainer.GrowDirection.Both);

            _bossBarContainer.Visible = false;
        }
    }

    private void OnScreenUnload()
    {
        if (_encounterBar is { Disposed: false } && _encounterParent is { Disposed: false })
        {
            _encounterBar.Orphan();
            _encounterParent.AddChild(_encounterBar);
        }
        _encounterBar = null;
        _encounterParent = null;
        if (_bossBarContainer != null)
            _bossBarContainer.Visible = false;

        _bossBarContainer = null;
    }

    private BoxContainer? GetBossBarContainer()
    {
        return UIManager.ActiveScreen switch
        {
            DefaultGameScreen game => game.BossHealthBarContainer,
            SeparatedChatGameScreen separated => separated.BossHealthBarContainer,
            _ => null
        };
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        UpdateScale();

        if (_encounterBar != null)
            _encounterBar.Visible = false;

        if (_bossBarContainer == null)
            return;

        if (!_config.GetCVar(BossHudCVars.Enabled))
        {
            _bossBarContainer.Visible = false;
            return;
        }

        if (_config.GetCVar(BossHudCVars.CustomPosition))
           BossHudLayout.ApplyPosition(_bossBarContainer, _config);

        if (_player.LocalEntity is not { } localPlayer ||
            !EntityManager.TryGetComponent<TransformComponent>(localPlayer, out var playerXform) ||
            playerXform.MapID == MapId.Nullspace)
        {
            _bossBarContainer.Visible = false;
            return;
        }

        var hasFighting = EntityManager.TryGetComponent<BossFighterComponent>(localPlayer, out var fightingComp);
        if (hasFighting && fightingComp!.UseEncounterHud)
        {
            _bossBarContainer.Visible = false;
            UpdateEncounter(fightingComp, playerXform.MapID, args);
            return;
        }

        SyncBossBars(args.DeltaSeconds);
        UpdateBarData(args.DeltaSeconds);
        UpdateScale();
    }

    private void UpdateScale()
    {
        if (_bossBarContainer == null)
            return;

        var screenWidth = _bossBarContainer.Parent?.Size.X ?? 1920f;
        var scale = BossHudLayout.Scale(_config, screenWidth);

        foreach (var bar in _bars)
        {
            bar.Value.SetDisplayScale(scale);
        }
    }

    private void SyncBossBars(float deltaTime)
    {
        if (_bossBarContainer == null)
            return;

        RemoveBossBars();
        AddBossBars(deltaTime);

        _bossBarContainer.Visible = _bars.Count > 0;
    }

    private void AddBossBars(float deltaTime)
    {
        if (_bossBarContainer == null)
            return;

        if (_player.LocalEntity is not { } localPlayerUid)
            return;

        var transformSystem = EntityManager.System<TransformSystem>();

        var query = EntityManager.EntityQueryEnumerator<BossHealthBarComponent, TransformComponent>();

        while (query.MoveNext(out var bossUid, out var barComp, out var bossXform))
        {
            if (_bars.ContainsKey(bossUid) ||
                !EntityManager.TryGetComponent<TransformComponent>(localPlayerUid, out var playerTransformComponent) ||
                Vector2.DistanceSquared(transformSystem.GetWorldPosition(bossUid), transformSystem.GetWorldPosition(localPlayerUid)) > barComp.ShowRange * barComp.ShowRange ||
                bossXform.MapID != playerTransformComponent.MapID)
                continue;
            else
            {
                var bossHealthBarUI = new BossHealthBarUI();

                var name = EntityManager.GetComponent<MetaDataComponent>(bossUid).EntityName;
                var ratio = barComp.CurrentHp / barComp.MaxHp;
                bossHealthBarUI.SetData(ratio, deltaTime, name, barComp.Color);

                _bars.Add(bossUid, bossHealthBarUI);
                _bossBarContainer.AddChild(bossHealthBarUI);
            }
        }
    }

    private void RemoveBossBars()
    {
        var transformSystem = EntityManager.System<TransformSystem>();

        if (_bossBarContainer == null)
            return;

        if (_player.LocalEntity is not { } localPlayerUid)
            return;

        foreach (var bar in _bars.ToArray())
        {
            if (!EntityManager.TryGetComponent<TransformComponent>(bar.Key, out var bossTransformComponent) ||
                !EntityManager.TryGetComponent<TransformComponent>(localPlayerUid, out var playerTransformComponent) ||
                !EntityManager.EntityExists(bar.Key) ||
                !EntityManager.TryGetComponent<BossHealthBarComponent>(bar.Key, out var barComp) ||
                Vector2.DistanceSquared(transformSystem.GetWorldPosition(bar.Key), transformSystem.GetWorldPosition(localPlayerUid)) > barComp.ShowRange * barComp.ShowRange ||
                bossTransformComponent.MapID != playerTransformComponent.MapID)
            {
                _bars.Remove(bar.Key);
                bar.Value.Orphan();
            }
        }
    }

    private void UpdateBarData(float deltaTime)
    {
        foreach (var bar in _bars)
        {
            if (!EntityManager.TryGetComponent<BossHealthBarComponent>(bar.Key, out var barComp))
                continue;

            var name = EntityManager.GetComponent<MetaDataComponent>(bar.Key).EntityName;
            var ratio = barComp.CurrentHp / barComp.MaxHp;
            bar.Value.SetData(ratio, deltaTime, name, barComp.Color);
        }
    }

    private void UpdateEncounter(BossFighterComponent fighting, MapId map, FrameEventArgs args)
    {
        if (_encounterBar == null || _encounterParent == null || fighting.Bosses.Count == 0 || fighting.Bosses[0] is not { } owner ||
            !EntityManager.TryGetEntity(owner, out var resolved) || resolved is not { } boss ||
            !EntityManager.TryGetComponent<BossHealthBarComponent>(boss, out var health) ||
            !health.Active || health.MaxHp <= 0 ||
            !EntityManager.TryGetComponent<TransformComponent>(boss, out var xform) || xform.MapID != map)
            return;
        _encounterBar.SetDisplayScale(BossHudLayout.Scale(_config, _encounterParent.Size.X));
        if (_config.GetCVar(BossHudCVars.CustomPosition))
        {
            if (_encounterBar.Parent != _encounterParent)
            {
                _encounterBar.Orphan();
                _encounterParent.AddChild(_encounterBar);
            }
            _encounterBar.Margin = new Thickness(0);
            BossHudLayout.ApplyPosition(_encounterBar, _config);
        }
        else
        {
            var hotbar = UIManager.GetActiveUIWidgetOrNull<HotbarGui>();
            if (hotbar == null || hotbar.FindControl<HotbarVitalsControl>("VitalsControl").Parent is not BoxContainer parent)
                return;
            if (_encounterBar.Parent != parent)
            {
                _encounterBar.Orphan();
                parent.AddChild(_encounterBar);
                _encounterBar.SetPositionInParent(0);
            }
            _encounterBar.Margin = new Thickness(0, 0, 0, 8);
        }
        _encounterBar.Visible = true;
        _encounterBar.SetData(health.CurrentHp / health.MaxHp, args.DeltaSeconds,
            EntityManager.GetComponent<MetaDataComponent>(boss).EntityName, health.Color);
        var casting = EntityManager.TryGetComponent<BossCastBarComponent>(boss, out var cast) &&
            cast.Casting && cast.Visible && cast.EndTime > cast.StartTime;
        var progress = 0f;
        if (casting)
        {
            var metadata = EntityManager.GetComponent<MetaDataComponent>(boss);
            var now = metadata.EntityPaused
                ? _timing.CurTime - EntityManager.System<MetaDataSystem>().GetPauseTime(boss, metadata) : _timing.CurTime;
            progress = (float)((now - cast!.StartTime).TotalSeconds / (cast.EndTime - cast.StartTime).TotalSeconds);
        }
        _encounterBar.SetCast(casting, progress, casting ? cast!.GetLocalizedCastName() : string.Empty);
    }
}
