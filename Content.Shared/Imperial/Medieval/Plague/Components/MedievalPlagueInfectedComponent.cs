using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.Plague;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MedievalPlagueInfectedComponent : Component
{
    [DataField]
    public float Burden = 6f;
    [DataField]
    public float MaximumBurden = 100f;
    [DataField]
    public TimeSpan IncubationRemaining = TimeSpan.FromMinutes(3);
    [DataField]
    public TimeSpan ActiveDiseaseTime;
    [DataField, AutoNetworkedField]
    public bool Incubation = true;
    public TimeSpan LastUpdate;
    public TimeSpan NextUpdate;
    public TimeSpan NextCollideSpread;
}
