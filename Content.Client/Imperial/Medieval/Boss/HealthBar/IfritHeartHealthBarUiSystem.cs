using System.Collections.Generic;
using System.Numerics;
using Content.Client.UserInterface.Screens;
using Content.Server.Imperial.Medieval.Boss;
using Content.Shared.Imperial.Medieval.Boss;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.Boss.HealthBar;

/// <summary>
/// Draws the labyrinth heart health bar using its own component, without touching the generic
/// boss health bar controller or component.
/// </summary>
public sealed class IfritHeartHealthBarUiSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private LayoutContainer? _root;
    private BoxContainer? _container;
    private readonly Dictionary<EntityUid, BossHealthBarUI> _bars = new();

    public override void Initialize()
    {
        base.Initialize();

        _root = new LayoutContainer
        {
            MouseFilter = Control.MouseFilterMode.Ignore,
            InheritChildMeasure = false,
        };
        LayoutContainer.SetAnchorPreset(_root, LayoutContainer.LayoutPreset.Wide);

        _container = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 6,
            MouseFilter = Control.MouseFilterMode.Ignore,
            Visible = false,
        };
        _root.AddChild(_container);
        ApplyDefaultLayout();
    }

    public override void Shutdown()
    {
        _bars.Clear();
        _root?.Orphan();
        _root = null;
        _container = null;
        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_container == null || _root == null)
            return;

        if (_root.Parent == null)
            _ui.WindowRoot.AddChild(_root);

        if (!_config.GetCVar(BossHudCVars.Enabled) ||
            _ui.ActiveScreen is not (DefaultGameScreen or SeparatedChatGameScreen))
        {
            _container.Visible = false;
            return;
        }

        if (_config.GetCVar(BossHudCVars.CustomPosition))
            BossHudLayout.ApplyPosition(_container, _config);
        else
            ApplyDefaultLayout();

        if (_player.LocalEntity is not { } localPlayer ||
            !TryComp<TransformComponent>(localPlayer, out var playerXform) ||
            playerXform.MapID == MapId.Nullspace)
        {
            _container.Visible = false;
            return;
        }

        if (TryComp<BossFighterComponent>(localPlayer, out var fighting) && fighting.UseEncounterHud)
        {
            _container.Visible = false;
            return;
        }

        SyncBars(localPlayer, playerXform.MapID, frameTime);

        var scale = BossHudLayout.Scale(_config, _container.Parent?.Size.X ?? 1920f);
        foreach (var bar in _bars)
            bar.Value.SetDisplayScale(scale);
    }

    private void ApplyDefaultLayout()
    {
        if (_container == null)
            return;

        LayoutContainer.SetAnchorPreset(_container, LayoutContainer.LayoutPreset.CenterTop);
        LayoutContainer.SetGrowHorizontal(_container, LayoutContainer.GrowDirection.Both);
        LayoutContainer.SetGrowVertical(_container, LayoutContainer.GrowDirection.End);
        LayoutContainer.SetMarginLeft(_container, 0f);
        LayoutContainer.SetMarginTop(_container, 24f);
        LayoutContainer.SetMarginRight(_container, 0f);
        LayoutContainer.SetMarginBottom(_container, 0f);
    }

    private void SyncBars(EntityUid localPlayer, MapId playerMap, float deltaTime)
    {
        if (_container == null)
            return;

        var transformSystem = EntityManager.System<TransformSystem>();
        var playerPosition = transformSystem.GetWorldPosition(localPlayer);

        foreach (var bar in new List<KeyValuePair<EntityUid, BossHealthBarUI>>(_bars))
        {
            var heartUid = bar.Key;
            if (!EntityManager.TryGetComponent<TransformComponent>(heartUid, out var heartXform) ||
                !EntityManager.TryGetComponent<IfritHeartHealthBarComponent>(heartUid, out var barComp))
            {
                _bars.Remove(heartUid);
                bar.Value.Orphan();
                continue;
            }

            if (!barComp.Active ||
                !barComp.Visible ||
                barComp.MaxHp <= 0f ||
                barComp.CurrentHp <= 0f ||
                heartXform.MapID != playerMap ||
                Vector2.DistanceSquared(transformSystem.GetWorldPosition(heartUid), playerPosition) >
                barComp.ShowRange * barComp.ShowRange)
            {
                _bars.Remove(heartUid);
                bar.Value.Orphan();
            }
        }

        var query = EntityManager.EntityQueryEnumerator<IfritHeartHealthBarComponent, TransformComponent>();
        while (query.MoveNext(out var heartUid, out var barComp, out var heartXform))
        {
            if (!barComp.Active ||
                !barComp.Visible ||
                barComp.MaxHp <= 0f ||
                barComp.CurrentHp <= 0f ||
                heartXform.MapID != playerMap ||
                Vector2.DistanceSquared(transformSystem.GetWorldPosition(heartUid), playerPosition) >
                barComp.ShowRange * barComp.ShowRange)
            {
                continue;
            }

            var ratio = Math.Clamp(barComp.CurrentHp / barComp.MaxHp, 0f, 1f);
            var name = EntityManager.GetComponent<MetaDataComponent>(heartUid).EntityName;

            if (!_bars.TryGetValue(heartUid, out var bar))
            {
                bar = new BossHealthBarUI();
                bar.SetData(ratio, deltaTime, name, barComp.Color);
                _bars.Add(heartUid, bar);
                _container.AddChild(bar);
            }
            else
            {
                bar.SetData(ratio, deltaTime, name, barComp.Color);
            }
        }

        _container.Visible = _bars.Count > 0;
        if (!_container.Visible)
        {
            foreach (var bar in _bars)
                bar.Value.Orphan();
            _bars.Clear();
        }
    }
}
