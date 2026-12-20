using System.Numerics;
using Content.Shared.Imperial.Medieval.IfritGuardian;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.IfritGuardian;

public sealed class IfritGuardianMinigameClientSystem : EntitySystem
{
    private const string SpikeHitSound = "/Audio/Imperial/Medieval/Effects/spike-spawn.ogg";

    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private IfritPossessionMinigameOverlay _overlay = default!;
    private Control _inputBlocker = default!;
    private bool _hadState;
    private int _lastLocalLives;
    private int _lastOpponentLives;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new IfritPossessionMinigameOverlay(_input, _timing, _resources, SendInput);
        _overlays.AddOverlay(_overlay);

        _inputBlocker = new Control
        {
            MouseFilter = Control.MouseFilterMode.Ignore,
            Visible = false,
        };
        _ui.PopupRoot.AddChild(_inputBlocker);
        LayoutContainer.SetAnchorPreset(_inputBlocker, LayoutContainer.LayoutPreset.Wide);

        SubscribeNetworkEvent<IfritPossessionStateEvent>(OnState);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_overlay);
        _ui.PopupRoot.RemoveChild(_inputBlocker);
        base.Shutdown();
    }

    private void OnState(IfritPossessionStateEvent args)
    {
        if (args.Active)
        {
            if (_hadState && (args.LocalLives < _lastLocalLives || args.OpponentLives < _lastOpponentLives))
            {
                var localLost = args.LocalLives < _lastLocalLives;
                var volume = localLost ? 1f : -3f;
                _audio.PlayGlobal(new SoundPathSpecifier(SpikeHitSound), Filter.Local(), false,
                    AudioParams.Default.WithVolume(volume).WithVariation(0.08f));
            }

            _lastLocalLives = args.LocalLives;
            _lastOpponentLives = args.OpponentLives;
            _hadState = true;
        }
        else
        {
            _hadState = false;
        }

        _inputBlocker.Visible = args.Active;
        _inputBlocker.MouseFilter = args.Active ? Control.MouseFilterMode.Stop : Control.MouseFilterMode.Ignore;
        _overlay.SetState(args);
    }

    private void SendInput(Vector2 position)
    {
        RaiseNetworkEvent(new IfritPossessionInputEvent
        {
            X = position.X,
            Y = position.Y,
        });
    }
}
