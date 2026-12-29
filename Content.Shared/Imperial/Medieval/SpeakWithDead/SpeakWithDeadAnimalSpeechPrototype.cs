using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.SpeakWithDead;

/// <summary>
/// Звуки, которые издаёт труп животного в ответ на вопросы.
/// ID прототипа совпадает с ID сущности животного (или его родителя).
/// </summary>
[Prototype]
public sealed partial class SpeakWithDeadAnimalSpeechPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = string.Empty;

    [DataField(required: true)]
    public List<string> Phrases = new();

    [DataField]
    public List<string> AngryPhrases = new();
}
