using Content.Shared.Chemistry.Reagent;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Cooking;

[RegisterComponent]
public sealed partial class MedievalChurnComponent : Component
{
    [DataField]
    public string Solution = "churn";

    [DataField(required: true)]
    public ProtoId<ReagentPrototype> Reagent;

    [DataField]
    public FixedPoint2 PerResult = 15;

    [DataField(required: true)]
    public EntProtoId Result;

    // seconds to churn, by number of results
    [DataField]
    public List<float> ChurnTimes = new() { 7f, 15f };

    [DataField]
    public SoundSpecifier? ChurnSound;

    [DataField]
    public float SoundFadeTime = 0.5f;

    [ViewVariables]
    public bool Churning;

    [ViewVariables]
    public int Portions;

    public EntityUid? ChurnStream;

    public DoAfterId? ChurnDoAfter;
}

[Serializable, NetSerializable]
public enum MedievalChurnVisuals : byte
{
    Working
}

[Serializable, NetSerializable]
public sealed partial class MedievalChurnDoAfterEvent : SimpleDoAfterEvent;
