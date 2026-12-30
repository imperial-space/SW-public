using System.Numerics;
using Content.Shared.Imperial.Medieval.IfritGuardian;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.IfritGuardian;

public sealed class IfritGuardianMinigameClientSystem : EntitySystem
{
    private const string SpikeHitSound = "/Audio/Effects/gen_hit.ogg";
    private const string SpikeSpawnSound = "/Audio/Imperial/Medieval/Effects/spike-spawn.ogg";
    private const string CountdownTickSound = "/Audio/Imperial/Medieval/single_tick1.ogg";
    private const string CountdownGoSound = "/Audio/Imperial/Medieval/soft_bell_ding.ogg";
    private const string WinSound = "/Audio/Imperial/Medieval/soft_bell_ding.ogg";
    private const string LoseSound = "/Audio/Imperial/Medieval/Effects/boss_fail.ogg";
    private const string MusicSound = "/Audio/Imperial/Medieval/MiniBosses/Ifrit/ifrit_battle.ogg";

    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IResourceCache _resources = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly IClientNetManager _net = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private IfritPossessionMinigameOverlay _overlay = default!;
    private Control _inputBlocker = default!;
    private bool _hadState;
    private int _lastLocalLives;
    private int _lastOpponentLives;
    private EntityUid? _musicStream;
    private int _lastCountdownSecond;
    private int _lastOutcome;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new IfritPossessionMinigameOverlay(_input, _timing, _resources, SendInput,
            () => _net.ServerChannel?.Ping ?? 0f);
        _overlays.AddOverlay(_overlay);

        _inputBlocker = new Control
        {
            MouseFilter = Control.MouseFilterMode.Ignore,
            Visible = false,
        };
        _ui.PopupRoot.AddChild(_inputBlocker);
        LayoutContainer.SetAnchorPreset(_inputBlocker, LayoutContainer.LayoutPreset.Wide);

        SubscribeNetworkEvent<IfritPossessionStateEvent>(OnState);
        SubscribeNetworkEvent<IfritPossessionSoundEvent>(OnSoundEvent);
    }

    public override void Shutdown()
    {
        StopMusic();
        _overlays.RemoveOverlay(_overlay);
        _ui.PopupRoot.RemoveChild(_inputBlocker);
        base.Shutdown();
    }

    private void OnState(IfritPossessionStateEvent args)
    {
        if (args.Active)
        {
            if (!_hadState)
            {
                StartMusic();
                _lastCountdownSecond = (int)MathF.Ceiling(args.Countdown);
                _lastOutcome = args.Outcome;
            }

            if (_hadState && (args.LocalLives < _lastLocalLives || args.OpponentLives < _lastOpponentLives))
            {
                var localLost = args.LocalLives < _lastLocalLives;
                var volume = localLost ? 1f : -3f;
                PlayLocal(SpikeHitSound, volume, 0.08f);
            }

            UpdateCountdown(args);
            UpdateOutcome(args);

            _lastLocalLives = args.LocalLives;
            _lastOpponentLives = args.OpponentLives;
            _hadState = true;
        }
        else
        {
            _hadState = false;
            _lastOutcome = IfritPossessionOutcome.Ongoing;
            StopMusic();
        }

        _inputBlocker.Visible = args.Active;
        _inputBlocker.MouseFilter = args.Active ? Control.MouseFilterMode.Stop : Control.MouseFilterMode.Ignore;
        _overlay.SetState(args);
    }

    private void OnSoundEvent(IfritPossessionSoundEvent args)
    {
        if (args.Cue == IfritPossessionSoundCue.SpikeSpawn)
            PlayLocal(SpikeSpawnSound, -4f, 0.12f);
    }

    private void UpdateCountdown(IfritPossessionStateEvent state)
    {
        if (state.Outcome != IfritPossessionOutcome.Ongoing)
        {
            _lastCountdownSecond = 0;
            return;
        }

        if (state.Countdown <= 0f)
        {
            if (_lastCountdownSecond > 0)
                PlayLocal(CountdownGoSound, -1f, 0.02f);

            _lastCountdownSecond = 0;
            return;
        }

        var seconds = (int)MathF.Ceiling(state.Countdown);
        if (seconds == _lastCountdownSecond)
            return;

        _lastCountdownSecond = seconds;
        if (seconds > 0)
            PlayLocal(CountdownTickSound, -3f, 0.03f);
    }

    private void UpdateOutcome(IfritPossessionStateEvent state)
    {
        if (_lastOutcome == IfritPossessionOutcome.Ongoing && state.Outcome != IfritPossessionOutcome.Ongoing)
        {
            StopMusic();

            if (state.Outcome != IfritPossessionOutcome.Cancelled)
            {
                var localWon = state.Outcome == IfritPossessionOutcome.HostWon
                    ? state.LocalIsHost
                    : !state.LocalIsHost;
                PlayLocal(localWon ? WinSound : LoseSound, localWon ? -1f : -2f);
            }
        }

        _lastOutcome = state.Outcome;
    }

    private void StartMusic()
    {
        if (_musicStream != null)
            return;

        var stream = _audio.PlayGlobal(new SoundPathSpecifier(MusicSound), Filter.Local(), false,
            AudioParams.Default.WithLoop(true).WithVolume(-8f));
        if (stream != null)
            _musicStream = stream.Value.Entity;
    }

    private void StopMusic()
    {
        if (_musicStream is not { } stream)
            return;

        _audio.Stop(stream);
        _musicStream = null;
    }

    private void PlayLocal(string path, float volume, float variation = 0f)
    {
        var parameters = AudioParams.Default.WithVolume(volume);
        if (variation > 0f)
            parameters = parameters.WithVariation(variation);

        _audio.PlayGlobal(new SoundPathSpecifier(path), Filter.Local(), false, parameters);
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
