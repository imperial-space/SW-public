using Robust.Shared.Configuration;

namespace Content.Shared.Imperial.Medieval.Plague;

[CVarDefs]
public static class MedievalPlagueCVars
{
    public static readonly CVarDef<float> VisualIntensity =
        CVarDef.Create("medieval.plague_visual_intensity", 0.35f, CVar.CLIENTONLY | CVar.ARCHIVE);
}
