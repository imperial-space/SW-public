using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.Barrier;

[Serializable, NetSerializable]
public enum MagicBarrierUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class MagicBarrierUiState(float stability, float maxStability, float drain, int growths, int rifts)
    : BoundUserInterfaceState
{
    public float Stability = stability;
    public float MaxStability = maxStability;
    public float Drain = drain;
    public int Growths = growths;
    public int Rifts = rifts;
}
