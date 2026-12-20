using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Imperial.Medieval.Cooking;

public sealed class MedievalSoundFadeSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private const float MinGain = 0.01f;

    // returns null like SharedAudioSystem.Stop
    public EntityUid? FadeOut(EntityUid? stream, float seconds)
    {
        if (stream == null || !TryComp<AudioComponent>(stream, out var audio))
            return null;

        if (seconds <= 0f)
            return _audio.Stop(stream);

        var fade = EnsureComp<MedievalSoundFadeComponent>(stream.Value);
        fade.StartVolume = audio.Params.Volume;
        fade.Start = _timing.CurTime;
        fade.End = fade.Start + TimeSpan.FromSeconds(seconds);
        return null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MedievalSoundFadeComponent, AudioComponent>();
        while (query.MoveNext(out var uid, out var fade, out var audio))
        {
            if (now >= fade.End)
            {
                _audio.Stop(uid, audio);
                continue;
            }

            var left = (float) ((fade.End - now) / (fade.End - fade.Start));
            var gain = MathF.Max(MinGain, left);
            _audio.SetVolume(uid, fade.StartVolume + 20f * MathF.Log10(gain), audio);
        }
    }
}
