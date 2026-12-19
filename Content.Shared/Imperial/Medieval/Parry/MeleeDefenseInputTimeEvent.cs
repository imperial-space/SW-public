using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Imperial.Medieval.Parry;

/// <summary>Lets the server validate the simulation tick reported by a defensive input.</summary>
[ByRefEvent]
public record struct MeleeDefenseInputTimeEvent(ICommonSession Session, GameTick InputTick, TimeSpan Time, bool HistoricalRelease = false);
