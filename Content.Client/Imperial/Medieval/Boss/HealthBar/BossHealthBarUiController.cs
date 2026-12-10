using System.Numerics;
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

namespace Content.Client.Imperial.Medieval.Boss.HealthBar;

[UsedImplicitly]
public sealed partial class BossHealthBarUiController : UIController
{
    [Dependency] private readonly IPlayerManager _player = default!;

    private BossHealthBarUI? _bossBar;

    public override void Initialize()
    {
        base.Initialize();
        var gameplayStateLoad = UIManager.GetUIController<GameplayStateLoadController>();
        gameplayStateLoad.OnScreenLoad += OnScreenLoad;
        gameplayStateLoad.OnScreenUnload += OnScreenUnload;
    }

    private void OnScreenLoad()
    {
        _bossBar = GetBossBar();

        if (_bossBar != null)
        {
            LayoutContainer.SetAnchorPreset(_bossBar, LayoutContainer.LayoutPreset.CenterTop);
            LayoutContainer.SetGrowHorizontal(_bossBar, LayoutContainer.GrowDirection.Both);
            LayoutContainer.SetMarginLeft(_bossBar, -250f);
            LayoutContainer.SetMarginRight(_bossBar, 250f);
            LayoutContainer.SetMarginTop(_bossBar, 24f);

            _bossBar.Visible = false;
        }
    }

    private void OnScreenUnload()
    {
        if (_bossBar != null)
            _bossBar.Visible = false;

        _bossBar = null;
    }

    private BossHealthBarUI? GetBossBar()
    {
        if (UIManager.ActiveScreen is DefaultGameScreen game)
            return game.BossHealthBar;

        if (UIManager.ActiveScreen is SeparatedChatGameScreen separated)
            return separated.BossHealthBar;

        return null;
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_bossBar == null)
            return;

        if (_player.LocalEntity is not { } localPlayer ||
            !EntityManager.TryGetComponent<TransformComponent>(localPlayer, out var playerXform) ||
            playerXform.MapID == MapId.Nullspace)
        {
            _bossBar.Visible = false;
            return;
        }

        var playerMapId = playerXform.MapID;
        var totalCurrentHp = 0f;
        var totalMaxHp = 0f;
        var count = 0;
        EntityUid? singleBoss = null;

        Color? barColor = null;

        if (!EntityManager.TryGetComponent<FightingBossComponent>(localPlayer, out var fightingComp))
        {
            var xformSys = EntityManager.System<SharedTransformSystem>();
            var playerPos = xformSys.GetWorldPosition(playerXform);
            var bestDistSq = float.MaxValue;

            var query = EntityManager.EntityQueryEnumerator<BossHealthBarComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var bar, out var bossXform))
            {
                if (bossXform.MapID != playerMapId || !bar.Active || bar.MaxHp <= 0f || bar.ShowRange <= 0f)
                    continue;

                var distSq = Vector2.DistanceSquared(playerPos, xformSys.GetWorldPosition(bossXform));
                if (distSq > bar.ShowRange * bar.ShowRange || distSq >= bestDistSq)
                    continue;

                bestDistSq = distSq;
                totalCurrentHp = bar.CurrentHp;
                totalMaxHp = bar.MaxHp;
                count = 1;
                singleBoss = uid;
                barColor = bar.Color;
            }
        }
        else if (fightingComp.Boss != null)
        {
            if (EntityManager.TryGetEntity(fightingComp.Boss.Value, out var bossUid) &&
                EntityManager.TryGetComponent<BossHealthBarComponent>(bossUid, out var bar) &&
                EntityManager.TryGetComponent<TransformComponent>(bossUid, out var bossXform) &&
                bossXform.MapID == playerMapId &&
                bar.Active)
            {
                if (bar.MaxHp > 0)
                {
                    totalCurrentHp = bar.CurrentHp;
                    totalMaxHp = bar.MaxHp;
                    count = 1;
                    singleBoss = bossUid;
                    barColor = bar.Color;
                }
            }
        }
        else
        {
            var query = EntityManager.EntityQueryEnumerator<BossHealthBarComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var bar, out var bossXform))
            {
                if (bossXform.MapID != playerMapId || !bar.Active || bar.MaxHp <= 0)
                    continue;

                totalCurrentHp += bar.CurrentHp;
                totalMaxHp += bar.MaxHp;
                count++;

                if (count == 1)
                {
                    singleBoss = uid;
                    barColor = bar.Color;
                }
                else
                {
                    singleBoss = null;
                }
            }
        }

        if (count == 0 || totalMaxHp <= 0f)
        {
            _bossBar.Visible = false;
            return;
        }

        _bossBar.Visible = true;
        var ratio = Math.Clamp(totalCurrentHp / totalMaxHp, 0f, 1f);

        string? bossName = null;
        if (singleBoss.HasValue &&
            EntityManager.TryGetComponent<MetaDataComponent>(singleBoss.Value, out var meta))
        {
            bossName = meta.EntityName;
        }

        _bossBar.SetData(ratio, args.DeltaSeconds, bossName, barColor);
    }
}
