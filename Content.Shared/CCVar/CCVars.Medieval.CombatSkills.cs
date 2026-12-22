using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<bool> AllowSimultaneousSkillSequences =
        CVarDef.Create("combat.skills.allow_simultaneous_sequences", false, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);
}
