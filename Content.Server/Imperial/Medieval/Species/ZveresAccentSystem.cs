using System.Text.RegularExpressions;
using Content.Server.Speech.Components;
using Content.Shared.Speech;
using Robust.Shared.Random;

namespace Content.Server.Speech.EntitySystems;

public sealed partial class ZveresAccentSystem : EntitySystem
{
    [GeneratedRegex("Р+")]
    private static partial Regex UpperEr();

    [GeneratedRegex("р+")]
    private static partial Regex LowerEr();

    [Dependency] private readonly IRobustRandom _random = default!;
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZveresAccentComponent, AccentGetEvent>(OnAccent);
    }

    private void OnAccent(EntityUid uid, ZveresAccentComponent component, AccentGetEvent args)
    {
        var message = args.Message;
        message = UpperEr().Replace(
            message,
            _random.Pick(new List<string>() { "Рр", "Ррр" })
        );
        message = LowerEr().Replace(
            message,
            _random.Pick(new List<string>() { "рр", "ррр" })
        );
        args.Message = message;
    }
}
