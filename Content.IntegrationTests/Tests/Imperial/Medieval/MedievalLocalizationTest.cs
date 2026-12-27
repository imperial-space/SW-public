#nullable enable

using System.Collections.Generic;
using System.Text.RegularExpressions;
using Content.Server.Imperial.Medieval.LastBells;
using Robust.Shared.ContentPack;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalLocalizationTest
{
    private static readonly Regex Definition = new(@"^(-?[a-zA-Z][\w-]*|\s+\.[a-zA-Z][\w-]*)\s*=");
    private static readonly Regex Variable = new(@"\$[a-zA-Z][\w-]*");

    [Test]
    public async Task CampaignsGatesBarrierAndMinesHaveMatchingTranslations()
    {
        await using var pair = await PoolManager.GetServerClient();
        var resources = pair.Server.ResolveDependency<IResourceManager>();
        string[] files =
        [
            "faction-menu.ftl",
            "Goals/goals.ftl",
            "Goals/campaigns.ftl",
            "Goals/round-routes.ftl",
            "Goals/apocalypse-campaigns.ftl",
            "Goals/collegium-campaigns.ftl",
            "Goals/village-campaigns.ftl",
            "CollegiumGate/gates.ftl",
            "HamMaggotson/Barrier/ui.ftl",
            "deep-mine.ftl",
            "last-bells.ftl",
            "road-crises.ftl",
            "tavern.ftl",
            "personal-stories.ftl",
            "story-memories.ftl",
            "artifact-legends.ftl",
            "rescue-projects.ftl",
            "nine-gods.ftl",
            "memorials.ftl",
        ];

        var russian = ReadKeys("ru-RU");
        var english = ReadKeys("en-US");
        Assert.That(english.Keys, Is.EquivalentTo(russian.Keys));
        // These keys are composed from the enum at runtime. Both locales can miss the same new disaster.
        foreach (var kind in Enum.GetValues<Disaster>())
        {
            Assert.That(russian.ContainsKey($"last-bells-{kind.ToString().ToLowerInvariant()}-omen"), Is.True, kind.ToString());
            foreach (var prefix in new[] { "nine-signature-", "nine-remedy-", "nine-method-" })
                Assert.That(russian.ContainsKey(prefix + kind), Is.True, prefix + kind);
        }
        foreach (var (key, variables) in russian)
            Assert.That(english[key], Is.EquivalentTo(variables), key);

        await pair.CleanReturnAsync();

        // Read each locale directly so that fallback translations cannot hide missing entries.
        Dictionary<string, HashSet<string>> ReadKeys(string culture)
        {
            var keys = new Dictionary<string, HashSet<string>>();
            foreach (var file in files)
            {
                var path = $"/Locale/{culture}/Imperial/Medieval/{file}";
                string? message = null;
                HashSet<string>? args = null;
                foreach (var line in resources.ContentFileReadAllText(path).Split('\n'))
                {
                    if (line.TrimStart().StartsWith('#'))
                        continue;

                    var match = Definition.Match(line);
                    if (match.Success)
                    {
                        var id = match.Groups[1].Value.TrimStart();
                        if (!id.StartsWith('.'))
                            message = id;
                        var key = id.StartsWith('.') ? message + id : id;
                        args = new HashSet<string>();
                        Assert.That(keys.TryAdd(key, args), Is.True, $"{path} {key}");
                    }

                    if (args != null)
                        foreach (Match variable in Variable.Matches(line))
                            args.Add(variable.Value);
                }
            }

            return keys;
        }
    }
}
