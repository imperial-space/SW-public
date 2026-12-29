using System.Linq;
using Content.Shared.Body;
using Content.Shared.Imperial.Medieval.Language;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Humanoid;

public sealed partial class HumanoidProfileSystem
{
    [Dependency] private readonly SharedLanguageSystem _language = default!;

    /// <summary>Capture the current organ markings for portraits and wanted posters.</summary>
    public HumanoidCharacterAppearance CaptureAppearance(EntityUid uid)
    {
        if (!EntityManager.System<SharedVisualBodySystem>().TryGatherMarkingsData(
                uid, null, out var profiles, out _, out var markings))
            return new HumanoidCharacterAppearance();

        var head = profiles.GetValueOrDefault("Head", profiles.Values.FirstOrDefault());
        return new HumanoidCharacterAppearance(head.EyeColor, head.SkinColor, markings);
    }

    public void SetLanguages(EntityUid uid, List<ProtoId<LanguagePrototype>> languages)
    {
        var languageSpeaker = EnsureComp<LanguageSpeakerComponent>(uid);
        languageSpeaker.Languages.Clear();

        languages.ForEach(x => languageSpeaker.Languages.Add(x.ToString(), LanguageKnowledge.Speak));
        _language.SelectDefaultLanguage(uid);
        _language.UpdateUi(uid);
    }

    /// <summary>Change species for a disguise or a conversion without replacing the rest of the profile.</summary>
    public void SetSpecies(Entity<HumanoidProfileComponent> ent, ProtoId<SpeciesPrototype> species)
    {
        ent.Comp.Species = species;
        Dirty(ent);
    }
}
