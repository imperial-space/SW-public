using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Imperial.Medieval.IfritGuardian;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.Imperial.Medieval.IfritGuardian;

/// <summary>
/// Draws the screen-space box for the ifrit possession minigame and sends the local player's cursor position.
/// </summary>
public sealed class IfritPossessionMinigameOverlay : Overlay
{
    private static readonly Color HostColor = Color.FromHex("#4fb8ff");
    private static readonly Color IfritColor = Color.FromHex("#ff5a36");
    private static readonly Color BoxBorderColor = Color.FromHex("#f2a23a");
    private static readonly Color BoxBackgroundColor = new(0.055f, 0.045f, 0.06f, 0.96f);
    private static readonly Color SpikeOutlineColor = Color.FromHex("#4a1008");
    private static readonly Color SpikeColor = Color.FromHex("#ff8c42");
    private static readonly Color SpikeTipColor = Color.FromHex("#ffe4ad");

    private const float DragHeaderHeight = 34f;
    private const float DragBorderWidth = 10f;
    private const float LocalPredictionCorrectionRate = 22f;
    private const float LocalPredictionMaxError = 0.45f;
    private const float LocalPredictionDeadZone = 0.012f;
    private const float PredictionHistoryDuration = 1.5f;

    private readonly struct PredictionSample
    {
        public readonly TimeSpan Time;
        public readonly Vector2 Position;

        public PredictionSample(TimeSpan time, Vector2 position)
        {
            Time = time;
            Position = position;
        }
    }

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    private readonly IInputManager _input;
    private readonly IGameTiming _timing;
    private readonly Font _titleFont;
    private readonly Font _font;
    private readonly Action<Vector2> _sendInput;
    private readonly Func<float> _getPingMs;

    private IfritPossessionStateEvent? _state;
    private TimeSpan _nextInputTime;
    private Vector2 _renderLocalPos;
    private Vector2 _renderOpponentPos;
    private readonly List<Vector2> _renderSpikePositions = new();
    private bool _renderInitialized;
    private TimeSpan _lastRenderTime;
    private Vector2 _lastSentInput = new(-1f, -1f);
    private bool _mouseValid;
    private Vector2 _localMouse;
    private Vector2 _boxOffset;
    private bool _dragging;
    private bool _mouseWasDown;
    private bool _suppressInputUntilInside;
    private Vector2 _lastDragMouse;
    private TimeSpan _lastStateReceiveTime;

    // Local cursor prediction state. The local cursor is simulated on the client from the mouse target
    // and softly reconciled against latency-aligned server snapshots.
    private Vector2 _predictedLocalTarget;
    private Vector2 _localCorrectionError;
    private TimeSpan _lastPredictionTime;
    private readonly List<PredictionSample> _predictionHistory = new();

    public IfritPossessionMinigameOverlay(IInputManager input, IGameTiming timing, IResourceCache resources,
        Action<Vector2> sendInput, Func<float> getPingMs)
    {
        _input = input;
        _timing = timing;
        _sendInput = sendInput;
        _getPingMs = getPingMs;

        var regular = resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Regular.ttf");
        var bold = resources.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf");
        _font = new VectorFont(regular, 14);
        _titleFont = new VectorFont(bold, 20);
        ZIndex = 1000;
    }

    public void SetState(IfritPossessionStateEvent state)
    {
        if (!state.Active)
        {
            _state = null;
            _renderInitialized = false;
            _renderSpikePositions.Clear();
            _predictionHistory.Clear();
            _localCorrectionError = Vector2.Zero;
            _lastSentInput = new Vector2(-1f, -1f);
            _dragging = false;
            _mouseWasDown = false;
            _suppressInputUntilInside = false;
            return;
        }

        var now = _timing.RealTime;
        _state = state;

        if (!_renderInitialized)
        {
            _renderLocalPos = new Vector2(state.LocalX, state.LocalY);
            _renderOpponentPos = new Vector2(state.OpponentX, state.OpponentY);
            _predictedLocalTarget = _renderLocalPos;
            _localCorrectionError = Vector2.Zero;
            _lastPredictionTime = now;
            _predictionHistory.Clear();
            RecordPredictionSample(now, _renderLocalPos);
            _lastRenderTime = now;
            _lastStateReceiveTime = now;
            _renderInitialized = true;
            ReconcileRenderSpikes(state, reset: true);
        }
        else
        {
            _lastStateReceiveTime = now;
            ReconcileRenderSpikes(state, reset: false);
            AdvanceLocalPrediction(state, now);
            if (state.Outcome == IfritPossessionOutcome.Ongoing)
                ReconcileLocalPrediction(state, now);
        }
    }

    private void ReconcileLocalPrediction(IfritPossessionStateEvent state, TimeSpan now)
    {
        var serverLocal = new Vector2(state.LocalX, state.LocalY);
        var pingSeconds = Math.Clamp(_getPingMs() / 1000f, 0f, 0.5f);
        // A server snapshot reflects the cursor as it was roughly one round-trip ago:
        // half for our input to reach the server and half for the snapshot to come back.
        var sampleTime = now - TimeSpan.FromSeconds(pingSeconds);
        var predictedAtSnapshot = SamplePredictionHistory(sampleTime, serverLocal);
        var error = serverLocal - predictedAtSnapshot;

        if (error.LengthSquared() < LocalPredictionDeadZone * LocalPredictionDeadZone)
            return;

        if (error.LengthSquared() > LocalPredictionMaxError * LocalPredictionMaxError)
            error = Vector2.Normalize(error) * LocalPredictionMaxError;

        // Blend with the previous correction rather than snapping every snapshot.
        _localCorrectionError = Vector2.Lerp(_localCorrectionError, error, 0.5f);
    }

    private Vector2 SamplePredictionHistory(TimeSpan time, Vector2 fallback)
    {
        if (_predictionHistory.Count == 0)
            return fallback;

        if (time <= _predictionHistory[0].Time)
            return _predictionHistory[0].Position;

        var last = _predictionHistory[^1];
        if (time >= last.Time)
            return last.Position;

        for (var i = _predictionHistory.Count - 1; i > 0; i--)
        {
            var newer = _predictionHistory[i];
            var older = _predictionHistory[i - 1];
            if (time < older.Time)
                continue;

            var span = (float)(newer.Time - older.Time).TotalSeconds;
            var t = span > 0.00001f
                ? (float)(time - older.Time).TotalSeconds / span
                : 1f;
            return Vector2.Lerp(older.Position, newer.Position, Math.Clamp(t, 0f, 1f));
        }

        return _predictionHistory[0].Position;
    }

    private void RecordPredictionSample(TimeSpan now, Vector2 position)
    {
        _predictionHistory.Add(new PredictionSample(now, position));

        var cutoff = now - TimeSpan.FromSeconds(PredictionHistoryDuration);
        var remove = 0;
        while (remove + 1 < _predictionHistory.Count && _predictionHistory[remove].Time < cutoff)
            remove++;

        if (remove > 0)
            _predictionHistory.RemoveRange(0, remove);
    }

    private void AdvanceLocalPrediction(IfritPossessionStateEvent state, TimeSpan now)
    {
        var dt = Math.Clamp((float)(now - _lastPredictionTime).TotalSeconds, 0f, 0.1f);
        _lastPredictionTime = now;

        if (state.Outcome != IfritPossessionOutcome.Ongoing)
        {
            _localCorrectionError = Vector2.Zero;
            var alignFactor = 1f - MathF.Exp(-25f * dt);
            _renderLocalPos = Vector2.Lerp(_renderLocalPos, new Vector2(state.LocalX, state.LocalY), alignFactor);
            return;
        }

        if (_localCorrectionError.LengthSquared() > 0.0000001f)
        {
            var correctionFactor = 1f - MathF.Exp(-LocalPredictionCorrectionRate * dt);
            var correctionStep = _localCorrectionError * correctionFactor;
            _renderLocalPos += correctionStep;
            _localCorrectionError -= correctionStep;
        }

        var moveSpeed = MathF.Max(0.1f, state.CursorMoveSpeed);
        _renderLocalPos = MoveToward(Vector2.Clamp(_renderLocalPos, Vector2.Zero, Vector2.One),
            _predictedLocalTarget, moveSpeed * dt);
        RecordPredictionSample(now, _renderLocalPos);
    }

    private static Vector2 MoveToward(Vector2 current, Vector2 target, float maxDelta)
    {
        var delta = target - current;
        var distance = delta.Length();
        if (distance <= maxDelta || distance <= 0.000001f)
            return Vector2.Clamp(target, Vector2.Zero, Vector2.One);

        return Vector2.Clamp(current + delta / distance * maxDelta, Vector2.Zero, Vector2.One);
    }

    private float GetSpikeExtrapolationSeconds()
    {
        var pingSeconds = Math.Clamp(_getPingMs() / 1000f, 0f, 0.5f);
        // A snapshot describes the server state half a round-trip ago, so extrapolate spikes
        // by that one-way latency to align their rendered hitbox with server collision.
        return Math.Clamp(pingSeconds * 0.5f, 0f, 0.25f);
    }

    private void ReconcileRenderSpikes(IfritPossessionStateEvent state, bool reset)
    {
        var spikeCount = state.Spikes.Length / 4;
        var previous = reset || _renderSpikePositions.Count == 0
            ? System.Array.Empty<Vector2>()
            : _renderSpikePositions.ToArray();
        var used = new bool[previous.Length];
        var next = new List<Vector2>(spikeCount);
        var extrapolation = GetSpikeExtrapolationSeconds();

        for (var i = 0; i < spikeCount; i++)
        {
            var target = new Vector2(state.Spikes[i * 4], state.Spikes[i * 4 + 1]) +
                         new Vector2(state.Spikes[i * 4 + 2], state.Spikes[i * 4 + 3]) * extrapolation;
            var best = -1;
            var bestDistanceSquared = 0.2f * 0.2f;

            for (var j = 0; j < previous.Length; j++)
            {
                if (used[j])
                    continue;

                var distanceSquared = (previous[j] - target).LengthSquared();
                if (distanceSquared >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distanceSquared;
                best = j;
            }

            if (best >= 0)
            {
                used[best] = true;
                next.Add(previous[best]);
            }
            else
            {
                next.Add(target);
            }
        }

        _renderSpikePositions.Clear();
        _renderSpikePositions.AddRange(next);
    }

    private void SmoothRenderSpikes(IfritPossessionStateEvent state, float factor, float dt)
    {
        var spikeCount = state.Spikes.Length / 4;
        if (_renderSpikePositions.Count != spikeCount)
        {
            ReconcileRenderSpikes(state, reset: false);
            return;
        }

        var snapshotAge = Math.Clamp((float)(_timing.RealTime - _lastStateReceiveTime).TotalSeconds, 0f, 0.25f);
        var extrapolation = GetSpikeExtrapolationSeconds() + snapshotAge;
        var correction = Math.Clamp(factor * 0.5f, 0f, 1f);

        for (var i = 0; i < spikeCount; i++)
        {
            var velocity = new Vector2(state.Spikes[i * 4 + 2], state.Spikes[i * 4 + 3]);
            var target = new Vector2(state.Spikes[i * 4], state.Spikes[i * 4 + 1]) + velocity * extrapolation;
            var predicted = _renderSpikePositions[i] + velocity * dt;
            _renderSpikePositions[i] = Vector2.Lerp(predicted, target, correction);
        }
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_state is not { Active: true } state)
            return;

        var viewportSize = new Vector2(args.Viewport.Size.X, args.Viewport.Size.Y);
        if (viewportSize.X <= 0f || viewportSize.Y <= 0f)
            return;

        var boxSize = Math.Clamp(MathF.Min(viewportSize.X, viewportSize.Y) * 0.58f, 220f, 520f);
        var defaultOrigin = (viewportSize - new Vector2(boxSize, boxSize)) * 0.5f;
        var minOrigin = new Vector2(8f, DragHeaderHeight);
        var maxOrigin = new Vector2(
            MathF.Max(minOrigin.X, viewportSize.X - boxSize - 8f),
            MathF.Max(minOrigin.Y, viewportSize.Y - boxSize - 8f));
        var boxOrigin = Vector2.Clamp(defaultOrigin + _boxOffset, minOrigin, maxOrigin);
        _boxOffset = boxOrigin - defaultOrigin;

        var handle = args.ScreenHandle;
        handle.SetTransform(Matrix3x2.Identity);

        _mouseValid = _input.MouseScreenPosition.IsValid;
        if (_mouseValid)
            _localMouse = _input.MouseScreenPosition.Position;

        var mouseDown = _input.IsKeyDown(Keyboard.Key.MouseLeft);
        if (mouseDown && !_mouseWasDown && _mouseValid && IsDragHandle(_localMouse, boxOrigin, boxSize))
        {
            _dragging = true;
            _lastDragMouse = _localMouse;
        }

        if (_dragging)
        {
            if (!mouseDown)
            {
                _dragging = false;
                _suppressInputUntilInside = true;
            }
            else if (_mouseValid)
            {
                boxOrigin = Vector2.Clamp(boxOrigin + (_localMouse - _lastDragMouse), minOrigin, maxOrigin);
                _boxOffset = boxOrigin - defaultOrigin;
                _lastDragMouse = _localMouse;
            }
        }

        _mouseWasDown = mouseDown;

        var mouseInsideBox = _mouseValid &&
                             _localMouse.X >= boxOrigin.X &&
                             _localMouse.X <= boxOrigin.X + boxSize &&
                             _localMouse.Y >= boxOrigin.Y &&
                             _localMouse.Y <= boxOrigin.Y + boxSize;
        if (mouseInsideBox)
            _suppressInputUntilInside = false;

        var localMouseNorm = _mouseValid
            ? Vector2.Clamp((_localMouse - boxOrigin) / boxSize, Vector2.Zero, Vector2.One)
            : new Vector2(state.LocalX, state.LocalY);

        if (state.Outcome == IfritPossessionOutcome.Ongoing &&
            _mouseValid &&
            !_dragging &&
            !_suppressInputUntilInside)
        {
            var now = _timing.RealTime;
            if (now >= _nextInputTime || (localMouseNorm - _lastSentInput).LengthSquared() > 0.00004f)
            {
                _sendInput(localMouseNorm);
                _predictedLocalTarget = localMouseNorm;
                _nextInputTime = now + TimeSpan.FromSeconds(0.016f);
                _lastSentInput = localMouseNorm;
            }
        }

        // Dim the world behind the minigame box.
        handle.DrawRect(new UIBox2(0f, 0f, viewportSize.X, viewportSize.Y), new Color(0f, 0f, 0f, 0.28f));

        // Border and background.
        handle.DrawRect(new UIBox2(
            boxOrigin.X - 4f,
            boxOrigin.Y - 4f,
            boxOrigin.X + boxSize + 4f,
            boxOrigin.Y + boxSize + 4f), BoxBorderColor);
        handle.DrawRect(new UIBox2(
            boxOrigin.X,
            boxOrigin.Y,
            boxOrigin.X + boxSize,
            boxOrigin.Y + boxSize), BoxBackgroundColor);

        var targetOpponent = new Vector2(state.OpponentX, state.OpponentY);
        var renderNow = _timing.RealTime;
        if (!_renderInitialized)
        {
            _renderLocalPos = new Vector2(state.LocalX, state.LocalY);
            _predictedLocalTarget = _renderLocalPos;
            _localCorrectionError = Vector2.Zero;
            _renderOpponentPos = targetOpponent;
            _lastPredictionTime = renderNow;
            _predictionHistory.Clear();
            RecordPredictionSample(renderNow, _renderLocalPos);
            _lastRenderTime = renderNow;
            _renderInitialized = true;
            ReconcileRenderSpikes(state, reset: true);
        }
        else
        {
            var dt = Math.Clamp((float)(renderNow - _lastRenderTime).TotalSeconds, 0f, 0.1f);
            _lastRenderTime = renderNow;
            var factor = 1f - MathF.Exp(-25f * dt);
            _renderOpponentPos = Vector2.Lerp(_renderOpponentPos, targetOpponent, factor);
            SmoothRenderSpikes(state, factor, dt);
        }

        AdvanceLocalPrediction(state, renderNow);

        var localPos = Vector2.Clamp(_renderLocalPos, Vector2.Zero, Vector2.One);
        var opponentPos = Vector2.Clamp(_renderOpponentPos, Vector2.Zero, Vector2.One);

        DrawSpikes(handle, state, boxOrigin, boxSize);

        var localColor = state.LocalIsHost ? HostColor : IfritColor;
        var opponentColor = state.LocalIsHost ? IfritColor : HostColor;

        DrawCursor(handle, boxOrigin + opponentPos * boxSize, boxSize, opponentColor, false);
        DrawCursor(handle, boxOrigin + localPos * boxSize, boxSize, localColor, true);

        DrawHud(handle, state, boxOrigin, boxSize, viewportSize);

        if (state.Outcome == IfritPossessionOutcome.Ongoing && state.Countdown > 0f)
            DrawCountdown(handle, state, boxOrigin, boxSize);

        if (state.Outcome != IfritPossessionOutcome.Ongoing)
            DrawOutcome(handle, state, boxOrigin, boxSize);
    }

    private static bool IsDragHandle(Vector2 mouse, Vector2 boxOrigin, float boxSize)
    {
        var expandedMin = boxOrigin - new Vector2(DragBorderWidth);
        var expandedMax = boxOrigin + new Vector2(boxSize + DragBorderWidth);
        if (mouse.X < expandedMin.X || mouse.X > expandedMax.X)
            return false;

        // Title strip above the playfield.
        if (mouse.Y >= boxOrigin.Y - DragHeaderHeight && mouse.Y <= boxOrigin.Y)
            return true;

        // Frame around the playfield: a click inside the box is for cursor control, not dragging.
        if (mouse.Y < expandedMin.Y || mouse.Y > expandedMax.Y)
            return false;

        var insidePlayfield = mouse.X >= boxOrigin.X &&
                              mouse.X <= boxOrigin.X + boxSize &&
                              mouse.Y >= boxOrigin.Y &&
                              mouse.Y <= boxOrigin.Y + boxSize;
        return !insidePlayfield;
    }

    private void DrawSpikes(DrawingHandleScreen handle, IfritPossessionStateEvent state, Vector2 boxOrigin,
        float boxSize)
    {
        var spikes = state.Spikes;
        // Keep the drawn spike inside the collision radius used by the server.
        var outlineHalfLength = boxSize * IfritPossessionMinigame.SpikeRadius;
        var halfLength = outlineHalfLength - 1.5f;
        var halfWidth = halfLength * 0.4f;
        var outlineHalfWidth = halfWidth + 1.5f;

        for (var i = 0; i + 3 < spikes.Length; i += 4)
        {
            var spikeIndex = i / 4;
            var normalizedPos = spikeIndex < _renderSpikePositions.Count
                ? _renderSpikePositions[spikeIndex]
                : new Vector2(spikes[i], spikes[i + 1]);
            var pos = boxOrigin + normalizedPos * boxSize;
            var direction = new Vector2(spikes[i + 2], spikes[i + 3]);
            var angle = direction.LengthSquared() > 0.000001f ? MathF.Atan2(direction.Y, direction.X) : 0f;

            handle.SetTransform(Matrix3x2.CreateRotation(angle) * Matrix3x2.CreateTranslation(pos));
            handle.DrawRect(new UIBox2(-outlineHalfLength, -outlineHalfWidth, outlineHalfLength, outlineHalfWidth),
                SpikeOutlineColor);
            handle.DrawRect(new UIBox2(-halfLength, -halfWidth, halfLength, halfWidth), SpikeColor);
            handle.DrawRect(new UIBox2(halfLength * 0.35f, -halfWidth * 0.45f, halfLength * 0.95f, halfWidth * 0.45f),
                SpikeTipColor);
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private static void DrawCursor(DrawingHandleScreen handle, Vector2 center, float boxSize, Color color, bool local)
    {
        var radius = boxSize * IfritPossessionMinigame.PlayerRadius;
        var border = local ? Color.White : Color.Black.WithAlpha(0.65f);
        var fill = color.WithAlpha(local ? 1f : 0.8f);

        // Draw the cursor as a circle so its visual silhouette matches the server collision circle.
        handle.SetTransform(Matrix3x2.Identity);
        handle.DrawCircle(center, radius, border);
        handle.DrawCircle(center, MathF.Max(0f, radius - 2.5f), fill);
        if (local)
            handle.DrawCircle(center, radius * 0.3f, Color.White);
    }

    private void DrawHud(DrawingHandleScreen handle, IfritPossessionStateEvent state, Vector2 boxOrigin, float boxSize,
        Vector2 viewportSize)
    {
        var title = Loc.GetString("ifrit-possession-title");
        var titleDim = handle.GetDimensions(_titleFont, title, 1f);
        var titlePos = new Vector2(
            boxOrigin.X + (boxSize - titleDim.X) * 0.5f,
            MathF.Max(4f, boxOrigin.Y - titleDim.Y - 10f));
        DrawTextWithShadow(handle, _titleFont, titlePos, title, BoxBorderColor);

        var hostLabel = Loc.GetString(state.LocalIsHost
            ? "ifrit-possession-host-label-you"
            : "ifrit-possession-host-label");
        var ifritLabel = Loc.GetString(state.LocalIsHost
            ? "ifrit-possession-ifrit-label"
            : "ifrit-possession-ifrit-label-you");

        var hostLabelPos = new Vector2(boxOrigin.X + 12f, boxOrigin.Y + 10f);
        DrawTextWithShadow(handle, _font, hostLabelPos, hostLabel, HostColor);
        var hostDim = handle.GetDimensions(_font, hostLabel, 1f);
        DrawLives(handle, new Vector2(hostLabelPos.X + hostDim.X + 10f, hostLabelPos.Y + 4f),
            state.LocalIsHost ? state.LocalLives : state.OpponentLives,
            state.LocalIsHost ? state.LocalMaxLives : state.OpponentMaxLives, HostColor);

        var ifritDim = handle.GetDimensions(_font, ifritLabel, 1f);
        var pipsWidth = (state.LocalIsHost ? state.OpponentMaxLives : state.LocalMaxLives) * 18f;
        var ifritLabelPos = new Vector2(boxOrigin.X + boxSize - 12f - ifritDim.X - pipsWidth - 10f,
            boxOrigin.Y + 10f);
        DrawTextWithShadow(handle, _font, ifritLabelPos, ifritLabel, IfritColor);
        DrawLives(handle, new Vector2(ifritLabelPos.X + ifritDim.X + 10f, ifritLabelPos.Y + 4f),
            state.LocalIsHost ? state.OpponentLives : state.LocalLives,
            state.LocalIsHost ? state.OpponentMaxLives : state.LocalMaxLives, IfritColor);

        DrawDifficulty(handle, state, boxOrigin, boxSize);

        if (state.Advantage != IfritPossessionAdvantage.None)
        {
            var advantageText = Loc.GetString(state.Advantage == IfritPossessionAdvantage.Host
                ? "ifrit-possession-advantage-host"
                : "ifrit-possession-advantage-ifrit");
            var advantageDim = handle.GetDimensions(_font, advantageText, 1f);
            var y = boxOrigin.Y + boxSize + 10f;
            if (y + advantageDim.Y > viewportSize.Y - 4f)
                y = boxOrigin.Y + boxSize - advantageDim.Y - 10f;
            var advantagePos = new Vector2(boxOrigin.X + (boxSize - advantageDim.X) * 0.5f, y);
            DrawTextWithShadow(handle, _font, advantagePos, advantageText,
                state.Advantage == IfritPossessionAdvantage.Host ? HostColor : IfritColor);
        }
    }

    private void DrawDifficulty(DrawingHandleScreen handle, IfritPossessionStateEvent state, Vector2 boxOrigin,
        float boxSize)
    {
        var difficulty = Math.Clamp(state.Difficulty, 0f, 1f);
        var percent = (int)MathF.Round(difficulty * 100f);
        var text = Loc.GetString("ifrit-possession-difficulty", ("percent", percent));
        var textDim = handle.GetDimensions(_font, text, 1f);
        var color = Color.InterpolateBetween(BoxBorderColor, Color.FromHex("#ff3b1f"), difficulty);

        var textPos = new Vector2(
            boxOrigin.X + (boxSize - textDim.X) * 0.5f,
            boxOrigin.Y + boxSize - textDim.Y - 18f);
        DrawTextWithShadow(handle, _font, textPos, text, color);

        var barWidth = MathF.Min(boxSize * 0.5f, 220f);
        var barHeight = 5f;
        var barX = boxOrigin.X + (boxSize - barWidth) * 0.5f;
        var barY = boxOrigin.Y + boxSize - 10f;
        handle.DrawRect(new UIBox2(barX, barY, barX + barWidth, barY + barHeight), new Color(0f, 0f, 0f, 0.55f));
        if (difficulty > 0f)
        {
            handle.DrawRect(new UIBox2(barX, barY, barX + barWidth * difficulty, barY + barHeight), color);
        }
    }

    private static void DrawLives(DrawingHandleScreen handle, Vector2 origin, int lives, int maxLives, Color color)
    {
        for (var i = 0; i < maxLives; i++)
        {
            var x = origin.X + i * 18f;
            handle.DrawRect(new UIBox2(x, origin.Y, x + 12f, origin.Y + 12f), Color.Black.WithAlpha(0.7f));
            if (i < lives)
                handle.DrawRect(new UIBox2(x + 2f, origin.Y + 2f, x + 10f, origin.Y + 10f), color);
            else
                handle.DrawRect(new UIBox2(x + 2f, origin.Y + 2f, x + 10f, origin.Y + 10f),
                    color.WithAlpha(0.25f), false);
        }
    }

    private void DrawCountdown(DrawingHandleScreen handle, IfritPossessionStateEvent state, Vector2 boxOrigin,
        float boxSize)
    {
        handle.DrawRect(new UIBox2(boxOrigin.X, boxOrigin.Y, boxOrigin.X + boxSize, boxOrigin.Y + boxSize),
            new Color(0f, 0f, 0f, 0.32f));

        var seconds = (int)MathF.Ceiling(state.Countdown);
        var text = Loc.GetString("ifrit-possession-countdown", ("seconds", seconds));
        var dim = handle.GetDimensions(_titleFont, text, 1f);
        var pos = new Vector2(
            boxOrigin.X + (boxSize - dim.X) * 0.5f,
            boxOrigin.Y + (boxSize - dim.Y) * 0.5f);
        DrawTextWithShadow(handle, _titleFont, pos, text, Color.White);
    }

    private void DrawOutcome(DrawingHandleScreen handle, IfritPossessionStateEvent state, Vector2 boxOrigin,
        float boxSize)
    {
        handle.DrawRect(new UIBox2(boxOrigin.X, boxOrigin.Y, boxOrigin.X + boxSize, boxOrigin.Y + boxSize),
            new Color(0f, 0f, 0f, 0.62f));

        var text = state.Outcome switch
        {
            IfritPossessionOutcome.HostWon => Loc.GetString("ifrit-possession-outcome-host-won"),
            IfritPossessionOutcome.IfritWon => Loc.GetString("ifrit-possession-outcome-ifrit-won"),
            _ => Loc.GetString("ifrit-possession-outcome-cancelled"),
        };

        var dim = handle.GetDimensions(_titleFont, text, 1f);
        var pos = new Vector2(
            boxOrigin.X + (boxSize - dim.X) * 0.5f,
            boxOrigin.Y + (boxSize - dim.Y) * 0.5f);
        DrawTextWithShadow(handle, _titleFont, pos, text, Color.White);
    }

    private static void DrawTextWithShadow(DrawingHandleScreen handle, Font font, Vector2 position, string text,
        Color color)
    {
        handle.DrawString(font, position + new Vector2(1f, 1f), text, 1f, Color.Black.WithAlpha(0.85f));
        handle.DrawString(font, position, text, 1f, color);
    }
}
