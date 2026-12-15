using System;
using Content.Shared.EntityEffects;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.Lycantropy;

[RegisterComponent, NetworkedComponent]
public sealed partial class LycantropyCureImmuneComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyCrossProtectionComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyInfectionProtectionComponent : Component
{
}

[RegisterComponent, NetworkedComponent]
public sealed partial class LycantropySingleSipBottleComponent : Component
{
}

[RegisterComponent]
public sealed partial class LycantropyCureBufferComponent : Component
{
    public FixedPoint2 Amount = FixedPoint2.Zero;
    public TimeSpan FirstMetabolizeTime = TimeSpan.Zero;
    public TimeSpan LastMetabolizeTime = TimeSpan.Zero;
    public bool InsufficientPopupShown;
}

[RegisterComponent]
public sealed partial class LycantropyCureTreatmentComponent : Component
{
    public int TargetStage;
    public int RemainingStageOccurrences = 2;
    public int TotalStagesInCycle = 10;
    public int StagesElapsed;
    public int DosesCompleted = 1;
    public FixedPoint2 DoseBuffer = FixedPoint2.Zero;
    public TimeSpan StartTime;
    public TimeSpan ExpectedEndTime;
    public TimeSpan NextEarlyDosePopup = TimeSpan.Zero;
    public bool MidpointNotified;
    public bool FinalWindowNotified;
    public bool ProtectionDisabledByCrit;
    public bool UsesTimerFallback;
}

public sealed class LycantropyCureMetabolizeEvent : EntityEventArgs
{
    public readonly FixedPoint2 Amount;

    public LycantropyCureMetabolizeEvent(FixedPoint2 amount)
    {
        Amount = amount;
    }
}

public sealed partial class ApplyLycantropyCure : EntityEffect
{
    protected override string? ReagentEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("reagent-effect-guidebook-lycantropy-cure");

    public override void Effect(EntityEffectBaseArgs args)
    {
        if (args is not EntityEffectReagentArgs reagentArgs || reagentArgs.Quantity <= FixedPoint2.Zero)
            return;

        args.EntityManager.EventBus.RaiseLocalEvent(
            args.TargetEntity,
            new LycantropyCureMetabolizeEvent(reagentArgs.Quantity));
    }
}
