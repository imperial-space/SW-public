using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Imperial.Medieval.AreaMarker;
using Content.Client.Imperial.Medieval.UserInterface;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chat;
using Content.Shared.Imperial.ICCVar;
using Content.Shared.Imperial.Medieval.AreaMarker;
using Content.Shared.Imperial.Medieval.Language;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Imperial.Medieval;

[TestFixture]
public sealed class MedievalFontTest : GameTest
{
    [Test]
    public async Task AreaTitleUsesVinqueAtConfiguredSize()
    {
        await CheckAreaTitle();
        await Pair.Disconnect();
        await Pair.Connect();
        await CheckAreaTitle();
    }

    private async Task CheckAreaTitle()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var loc = client.ResolveDependency<ILocalizationManager>();
            var area = loc.GetString("area-map1-port-nearby");
            var message = loc.GetString("wrapped-area-marker-message", ("area", area), ("fontSize", 24));
            var parent = new BoxContainer();
            var view = new AreaMarkerView();
            parent.AddChild(view);
            try
            {
                var ev = new AreaMarkerAnnounceEvent(message);
                client.EntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
                var title = view.Children.OfType<RichTextLabel>().Single();
                Assert.That(title.Nodes, Is.Not.Empty, "The area marker did not reach the HUD.");
                var expected = new RichTextLabel { Text = $"[font=\"Vinque\" size=24] - {area} - [/font]" };
                // Compare the intrinsic text width, independently of the HUD's fixed 450px slot.
                title.SetWidth = float.NaN;
                var bounds = new Vector2(1000, 200);
                title.Measure(bounds);
                expected.Measure(bounds);
                Assert.That(expected.DesiredSize.X, Is.Positive);
                Assert.That(title.DesiredSize.X, Is.EqualTo(expected.DesiredSize.X));
                var tag = title.Nodes.Single(n => n.Name == "font" && !n.Closing);
                Assert.That(tag.Value.StringValue, Is.EqualTo("Vinque"));
                Assert.That(tag.Attributes["size"].LongValue, Is.EqualTo(24));
            }
            finally
            {
                parent.RemoveChild(view);
            }
        });
    }

    [Test]
    public async Task LanguageMessagesRespectFontSettings()
    {
        const string text = "Привет Hello";
        var server = Pair.Server;
        var messages = new List<(string Font, int Size, string Markup)>();
        await server.WaitAssertion(() =>
        {
            var loc = server.ResolveDependency<ILocalizationManager>();
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            foreach (var language in prototypes.EnumeratePrototypes<LanguagePrototype>())
            {
                var speech = language.LanguageType;
                if (speech.Font is not { } font || !font.StartsWith("Spellward") || speech.FontSize is not { } size)
                    continue;

                var markup = loc.GetString("chat-manager-entity-lang-say-wrap-message",
                    ("entityName", "Elf"), ("verb", "says"), ("message", text),
                    ("fontType", font), ("fontSize", size), ("defaultFont", "NotoSansDisplayItalic"), ("defaultSize", 11));
                messages.Add((font, size, markup));
            }
            Assert.That(messages, Is.Not.Empty);
        });

        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var tags = client.ResolveDependency<MarkupTagManager>();
            var prototypes = client.ResolveDependency<IPrototypeManager>();
            var cfg = client.ResolveDependency<IConfigurationManager>();
            var original = cfg.GetCVar(ICCVars.EnableLanguageFonts);
            try
            {
                foreach (var enabled in new[] { true, false })
                {
                    cfg.SetCVar(ICCVars.EnableLanguageFonts, enabled);
                    foreach (var (font, size, markup) in messages)
                    {
                        var message = FormattedMessage.FromMarkupOrThrow(markup);
                        var node = message.Single(n => n.Name == "tfont" && !n.Closing);
                        Assert.That(node.Value.StringValue, Is.EqualTo(font));
                        Assert.That(node.Attributes["size"].LongValue, Is.EqualTo(size));
                        Assert.That(node.Attributes["defaultFont"].StringValue, Is.EqualTo("NotoSansDisplayItalic"));
                        Assert.That(prototypes.HasIndex<FontPrototype>(font), Is.True, font);
                        var allowed = MedievalRichText.GetMessageTags(message);
                        Assert.That(tags.TryGetMarkupTagHandler("tfont", allowed, out _), Is.True);
                        var chat = new ChatMessage(ChatChannel.Local, text, markup, NetEntity.Invalid, null);
                        var content = SharedChatSystem.GetStringInsideTag(chat, "BubbleContent");
                        var bubble = new RichTextLabel();
                        bubble.SetMessageWithFonts(FormattedMessage.FromMarkupOrThrow(content));
                        var expectedFont = enabled ? font : "NotoSansDisplayItalic";
                        var expectedSize = enabled ? size : 11;
                        var expected = new RichTextLabel { Text = $"[font=\"{expectedFont}\" size={expectedSize}]{text}[/font]" };
                        var bounds = new Vector2(1000, 200);
                        bubble.Measure(bounds);
                        expected.Measure(bounds);
                        Assert.That(expected.DesiredSize.X, Is.Positive);
                        Assert.That(bubble.DesiredSize.X, Is.EqualTo(expected.DesiredSize.X), expectedFont);
                    }
                }
            }
            finally
            {
                cfg.SetCVar(ICCVars.EnableLanguageFonts, original);
            }
        });
    }

    [Test]
    public async Task ChatRejectsInvalidFontSizes()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var tags = client.ResolveDependency<MarkupTagManager>();
            foreach (var markup in new[] { "[font size=0]x[/font]", "[tfont size=12 defaultSize=99999]x[/tfont]" })
            {
                var allowed = MedievalRichText.GetMessageTags(FormattedMessage.FromMarkupOrThrow(markup));
                Assert.That(tags.TryGetMarkupTagHandler("font", allowed, out _), Is.False);
                Assert.That(tags.TryGetMarkupTagHandler("tfont", allowed, out _), Is.False);
                Assert.That(tags.TryGetMarkupTagHandler("color", allowed, out _), Is.True);
            }
        });
    }
}
