using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>Experimental, authoritative movement lead. Off by default.</summary>
    public static readonly CVarDef<bool> MedievalServerMovementPrediction =
        CVarDef.Create("medieval.server_movement_prediction", true, CVar.SERVER);

    /// <summary>Maximum lead time, in seconds; additionally bounded by half RTT and 0.25 tiles.</summary>
    public static readonly CVarDef<float> MedievalServerMovementPredictionTime =
        CVarDef.Create("medieval.server_movement_prediction_time", 0.0666667f, CVar.SERVER);

    /// <summary>Estimated distance to leave behind the owner, in tiles (half RTT heuristic).</summary>
    public static readonly CVarDef<float> MedievalServerMovementPredictionSafetyMargin =
        CVarDef.Create("medieval.server_movement_prediction_safety_margin", 0.01f, CVar.SERVER);

    /// <summary>Cap the moving lead by estimated stopping travel. Disable to restore the original lead strength.
    /// Stopping-distance-based retirement and collision checks remain active either way.</summary>
    public static readonly CVarDef<bool> MedievalServerMovementPredictionLimitByStoppingDistance =
        CVarDef.Create("medieval.server_movement_prediction_limit_by_stopping_distance", true, CVar.SERVER);

    /// <summary>Maximum residual backward lead retirement speed, in tiles per second.</summary>
    public static readonly CVarDef<float> MedievalServerMovementPredictionFallbackSpeed =
        CVarDef.Create("medieval.server_movement_prediction_fallback_speed", 1f, CVar.SERVER);

    /// <summary>Log authoritative position, owner snapshot baseline, and applied lead.</summary>
    public static readonly CVarDef<bool> MedievalServerMovementPredictionDebug =
        CVarDef.Create("medieval.server_movement_prediction_debug", false, CVar.SERVER);
}
