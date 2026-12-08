namespace Content.Server.Imperial.Medieval.Cooking;

// put on a playing audio entity to fade it out and stop it
[RegisterComponent]
public sealed partial class MedievalSoundFadeComponent : Component
{
    public float StartVolume;

    public TimeSpan Start;

    public TimeSpan End;
}
