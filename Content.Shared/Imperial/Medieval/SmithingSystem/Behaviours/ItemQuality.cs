using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.SmithingSystem.Behaviours;

[Serializable] [NetSerializable]
public enum ItemQuality : byte
{
    Terrible = 0,
    Poor = 1,
    Good = 2,
    Superior = 3,
    Excellent = 4,
    Masterpiece = 5,
}
