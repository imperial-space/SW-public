using Content.Client.ADT.UserInterface.RichText;
using Content.Client.RichText;
using Content.Client.UserInterface.RichText;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;

namespace Content.Client.Imperial.Medieval.UserInterface;

internal static class MedievalRichText
{
    private const int MaxMessageFontSize = 64;

    // Match RichTextEntry's internal defaults. MonoTag also accepts sizes outside our font validation.
    private static readonly Type[] DefaultTags = Array.FindAll(UserFormattableTags.BaseAllowedTags, tag => tag != typeof(MonoTag));
    public static readonly Type[] FontTags = [.. DefaultTags, typeof(FontTag)];
    private static readonly Type[] MessageTags = [.. FontTags, typeof(ToggleableFontTag)];

    // Chat and examine text can include player input. Keep the engine's other tag restrictions
    // and reject oversized font requests before a font is allocated.
    public static Type[] GetMessageTags(FormattedMessage message)
    {
        foreach (var node in message)
        {
            if (node.Name is not ("font" or "tfont") || node.Closing)
                continue;

            if ((node.Attributes.TryGetValue("size", out var size) && size.LongValue is < 1 or > MaxMessageFontSize) ||
                (node.Attributes.TryGetValue("defaultSize", out var fallback) && fallback.LongValue is < 1 or > MaxMessageFontSize))
                return DefaultTags;
        }

        return MessageTags;
    }

    public static void AddMessageWithFonts(this OutputPanel panel, FormattedMessage message)
    {
        panel.AddMessage(message, GetMessageTags(message));
    }

    public static void SetMessageWithFonts(this OutputPanel panel, Index index, FormattedMessage message)
    {
        panel.SetMessage(index, message, GetMessageTags(message));
    }

    public static void SetMessageWithFonts(this RichTextLabel label, FormattedMessage message)
    {
        label.SetMessage(message, GetMessageTags(message));
    }
}
